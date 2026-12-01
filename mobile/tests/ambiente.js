// Ambiente de teste do app do mecânico.
import { JSDOM } from 'jsdom';
import { readFileSync } from 'node:fs';

export const HTML = readFileSync(new URL('../index.html', import.meta.url), 'utf8');

export function criarDom() {
  const dom = new JSDOM(HTML, { url: 'http://localhost/mecanico/', pretendToBeVisual: true });
  dom.window.__OFICINA_TESTE__ = true;
  let conectado = true;
  Object.defineProperty(dom.window.navigator, 'onLine', { configurable: true, get: () => conectado });
  dom.definirConexao = (v) => {
    conectado = v;
    dom.window.dispatchEvent(new dom.window.Event(v ? 'online' : 'offline'));
  };
  for (const [nome, valor] of Object.entries({ window: dom.window, document: dom.window.document, localStorage: dom.window.localStorage })) {
    Object.defineProperty(globalThis, nome, { value: valor, configurable: true, writable: true });
  }
  return dom;
}

export function resposta(status, corpo) {
  return new Response(corpo === null ? null : JSON.stringify(corpo), {
    status, headers: corpo === null ? {} : { 'content-type': 'application/json' },
  });
}

/** fetch falso com rotas [metodo, regex, tratar(req) => [status, corpo]]; "offline()" simula falta de rede. */
export function criarFetch(rotas) {
  const chamadas = [];
  let semRede = false;
  const fn = async (url, opcoes = {}) => {
    if (semRede) throw new TypeError('Failed to fetch');
    const req = {
      caminho: String(url), metodo: opcoes.method ?? 'GET', headers: opcoes.headers ?? {},
      corpo: opcoes.body ? JSON.parse(opcoes.body) : undefined,
    };
    chamadas.push(req);
    for (const [m, padrao, tratar] of rotas) {
      if (m === req.metodo && padrao.test(req.caminho)) {
        const [status, corpo] = tratar(req);
        return resposta(status, corpo);
      }
    }
    return resposta(404, { title: 'Rota falsa ausente', detail: `${req.metodo} ${req.caminho}` });
  };
  fn.chamadas = chamadas;
  fn.semRede = (v) => { semRede = v; };
  return fn;
}

/** Armazenamento em memória com a mesma interface de criarArmazenamento(). */
export function memoria() {
  const m = new Map();
  return {
    lerJson: (k, p) => (m.has(k) ? JSON.parse(m.get(k)) : p),
    gravarJson: (k, v) => { m.set(k, JSON.stringify(v)); return true; },
    ler: (k) => m.get(k) ?? null,
    gravar: (k, v) => { m.set(k, v); return true; },
    remover: (k) => { m.delete(k); },
    chaves: () => [...m.keys()],
    mapa: m,
  };
}

export const esperar = (ms = 0) => new Promise((r) => setTimeout(r, ms));
export async function aguardar(condicao, limiteMs = 2000) {
  const inicio = Date.now();
  while (!condicao()) {
    if (Date.now() - inicio > limiteMs) throw new Error('Tempo esgotado aguardando condição');
    await esperar(10);
  }
}

export const PAYLOAD_XSS = '<img src=x onerror="globalThis.__xss=1"><script>globalThis.__xss=2</script>';
