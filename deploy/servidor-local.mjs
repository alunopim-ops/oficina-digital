// =============================================================================
// Servidor local (piloto / desenvolvimento sem Docker): faz o papel do nginx.
//   /            painel web (web/)
//   /mecanico/   app do mecânico (mobile/)
//   /api, /health → repassados para a API (API_URL, padrão http://127.0.0.1:5090)
// Aplica os mesmos cabeçalhos de segurança do deploy/nginx.conf.
// Em produção use o nginx (deploy/nginx.conf) com HTTPS.
// Uso: node deploy/servidor-local.mjs   (PORTA_HTTP e API_URL opcionais)
// =============================================================================
import http from 'node:http';
import { createReadStream, statSync } from 'node:fs';
import { networkInterfaces } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const PORTA = Number(process.env.PORTA_HTTP ?? 8080);
const API = new URL(process.env.API_URL ?? 'http://127.0.0.1:5090');
const RAIZ = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const PAINEL = path.join(RAIZ, 'web');
const MECANICO = path.join(RAIZ, 'mobile');

const TIPOS = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.webmanifest': 'application/manifest+json',
  '.json': 'application/json; charset=utf-8',
};

const SEGURANCA = {
  'X-Content-Type-Options': 'nosniff',
  'X-Frame-Options': 'DENY',
  'Referrer-Policy': 'no-referrer',
  'Permissions-Policy': 'camera=(), microphone=(), geolocation=(), payment=()',
  'Cross-Origin-Opener-Policy': 'same-origin',
  'Content-Security-Policy': "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; manifest-src 'self'; worker-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'",
};

// Mesmo bloqueio do nginx: testes, dependências, package.json, arquivos ocultos e /metrics
// (as métricas da API ficam só na rede interna; não são repassadas nem servidas).
const BLOQUEADO = /(^|\/)(tests|node_modules)(\/|$)|(^|\/)package(-lock)?\.json$|\/\.|^\/metrics(\/|$)/;

function responder(res, status, texto) {
  res.writeHead(status, { ...SEGURANCA, 'Content-Type': 'text/plain; charset=utf-8' });
  res.end(texto);
}

function repassarParaApi(req, res) {
  const destino = http.request({
    hostname: API.hostname,
    port: API.port,
    path: req.url,
    method: req.method,
    headers: {
      ...req.headers,
      host: API.host,
      // A borda sobrescreve (não acumula) o X-Forwarded-For: o cliente não falsifica o IP.
      'x-forwarded-for': req.socket.remoteAddress ?? '',
      'x-forwarded-proto': 'http',
    },
  }, (resposta) => {
    res.writeHead(resposta.statusCode ?? 502, resposta.headers);
    resposta.pipe(res);
  });
  destino.on('error', () => {
    if (!res.headersSent) responder(res, 502, 'API indisponível. Verifique se ela está rodando.');
    else res.destroy();
  });
  req.pipe(destino);
}

function arquivoEstatico(req, res, caminho) {
  const mecanico = caminho === '/mecanico' || caminho.startsWith('/mecanico/');
  if (caminho === '/mecanico') {
    res.writeHead(301, { ...SEGURANCA, Location: '/mecanico/' });
    res.end();
    return;
  }
  const base = mecanico ? MECANICO : PAINEL;
  const relativo = mecanico ? caminho.slice('/mecanico'.length) : caminho;
  let arquivo = path.normalize(path.join(base, relativo));
  if (arquivo !== base && !arquivo.startsWith(base + path.sep)) { responder(res, 404, 'Não encontrado.'); return; }

  let info = null;
  try { info = statSync(arquivo); } catch { /* inexistente */ }
  if (info?.isDirectory()) {
    arquivo = path.join(arquivo, 'index.html');
    try { info = statSync(arquivo); } catch { info = null; }
  }
  if (!info) {
    // Rotas da aplicação (sem extensão) caem no index.html; arquivo ausente é 404.
    if (path.extname(relativo)) { responder(res, 404, 'Não encontrado.'); return; }
    arquivo = path.join(base, 'index.html');
  }

  const nome = path.basename(arquivo);
  const semCache = nome === 'index.html' || nome === 'sw.js';
  res.writeHead(200, {
    ...SEGURANCA,
    'Content-Type': TIPOS[path.extname(arquivo)] ?? 'application/octet-stream',
    'Cache-Control': semCache ? 'no-cache' : 'max-age=3600',
  });
  if (req.method === 'HEAD') { res.end(); return; }
  createReadStream(arquivo).pipe(res);
}

const servidor = http.createServer((req, res) => {
  let caminho;
  try {
    caminho = decodeURIComponent(new URL(req.url ?? '/', 'http://local').pathname);
  } catch {
    responder(res, 400, 'Endereço inválido.');
    return;
  }
  if (caminho.startsWith('/api/') || caminho === '/health' || caminho === '/health/ready') {
    repassarParaApi(req, res);
    return;
  }
  if (req.method !== 'GET' && req.method !== 'HEAD') { responder(res, 405, 'Método não permitido.'); return; }
  if (BLOQUEADO.test(caminho)) { responder(res, 404, 'Não encontrado.'); return; }
  arquivoEstatico(req, res, caminho);
});

servidor.listen(PORTA, '0.0.0.0', () => {
  const ips = Object.values(networkInterfaces()).flat()
    .filter((i) => i && i.family === 'IPv4' && !i.internal).map((i) => i.address);
  console.log(`Oficina Digital (servidor local) — API em ${API.origin}`);
  console.log(`  Painel neste computador:  http://localhost:${PORTA}/`);
  console.log(`  App do mecânico:          http://localhost:${PORTA}/mecanico/`);
  for (const ip of ips) console.log(`  Pelo celular (mesma rede): http://${ip}:${PORTA}/mecanico/`);
  console.log('Ctrl+C para parar.');
});
