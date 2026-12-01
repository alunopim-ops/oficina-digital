import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, existsSync } from 'node:fs';
import vm from 'node:vm';

const raiz = new URL('../', import.meta.url);
const ler = (rel) => readFileSync(new URL(rel, raiz));

test('manifesto válido para instalação (escopo /mecanico/, standalone, ícones 192 e 512)', () => {
  const m = JSON.parse(ler('manifest.webmanifest'));
  assert.equal(m.lang, 'pt-BR');
  assert.equal(m.start_url, '/mecanico/');
  assert.equal(m.scope, '/mecanico/');
  assert.equal(m.display, 'standalone');
  assert.ok(m.name && m.short_name && m.theme_color && m.background_color);
  const tamanhos = m.icons.map((i) => i.sizes);
  assert.ok(tamanhos.includes('192x192') && tamanhos.includes('512x512'));
  assert.ok(m.icons.some((i) => i.purpose === 'maskable'));
  for (const i of m.icons) assert.ok(existsSync(new URL(i.src, raiz)), `ícone ausente: ${i.src}`);
});

test('ícones PNG têm assinatura e dimensões corretas', () => {
  for (const t of [192, 512]) {
    const png = ler(`icones/icone-${t}.png`);
    assert.deepEqual([...png.subarray(0, 8)], [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);
    assert.equal(png.toString('ascii', 12, 16), 'IHDR');
    assert.equal(png.readUInt32BE(16), t);
    assert.equal(png.readUInt32BE(20), t);
  }
});

test('index.html liga manifesto, ícone e tem link para pular o conteúdo', () => {
  const html = ler('index.html').toString();
  assert.match(html, /<link rel="manifest" href="manifest.webmanifest">/);
  assert.match(html, /lang="pt-BR"/);
  assert.match(html, /class="pular" href="#tela"/);
  assert.ok(!/\son[a-z]+\s*=/i.test(html), 'sem atributos de evento inline');
});

/** Executa o sw.js num contexto isolado com self/caches/fetch falsos. */
function carregarSw({ fetchFn } = {}) {
  const ouvintes = {};
  const caches = new Map();
  const cachesApi = {
    open: async (nome) => {
      if (!caches.has(nome)) caches.set(nome, new Map());
      const c = caches.get(nome);
      return { addAll: async (urls) => { for (const u of urls) c.set(u, `conteudo:${u}`); } };
    },
    keys: async () => [...caches.keys()],
    delete: async (nome) => caches.delete(nome),
    match: async (req) => {
      const chave = typeof req === 'string' ? req : req.chave;
      for (const c of caches.values()) if (c.has(chave)) return c.get(chave);
      return undefined;
    },
  };
  const self = {
    location: { origin: 'http://localhost' },
    addEventListener: (tipo, fn) => { ouvintes[tipo] = fn; },
    skipWaiting: async () => {},
    clients: { claim: async () => {} },
  };
  vm.runInNewContext(ler('sw.js').toString(), {
    self, caches: cachesApi, fetch: fetchFn ?? (async () => 'rede'), URL, Promise, console,
  });
  return { ouvintes, caches };
}

function eventoFetch(url, { method = 'GET', mode = 'cors', chave } = {}) {
  const ev = { request: { url, method, mode, chave }, respondido: null };
  ev.respondWith = (p) => { ev.respondido = p; };
  return ev;
}

test('service worker pré-carrega todo o shell e os arquivos existem', async () => {
  const { ouvintes, caches } = carregarSw();
  let espera;
  ouvintes.install({ waitUntil: (p) => { espera = p; } });
  await espera;
  const [nome, conteudo] = [...caches.entries()][0];
  assert.match(nome, /^mecanico-v/);
  for (const url of conteudo.keys()) {
    const arquivo = url === './' ? 'index.html' : url.replace('./', '');
    assert.ok(existsSync(new URL(arquivo, raiz)), `arquivo do shell ausente: ${arquivo}`);
  }
  assert.ok(conteudo.has('./js/fila.js') && conteudo.has('./index.html'));
});

test('service worker não intercepta a API, o health check nem requisições POST', () => {
  const { ouvintes } = carregarSw();
  for (const ev of [
    eventoFetch('http://localhost/api/os'),
    eventoFetch('http://localhost/api/sync', { method: 'POST' }),
    eventoFetch('http://localhost/health'),
    eventoFetch('https://outro.exemplo/x.js'),
  ]) {
    ouvintes.fetch(ev);
    assert.equal(ev.respondido, null, `não deveria responder: ${ev.request.url}`);
  }
});

test('navegação sem rede cai no index.html em cache', async () => {
  const { ouvintes } = carregarSw({ fetchFn: async () => { throw new TypeError('offline'); } });
  let espera;
  ouvintes.install({ waitUntil: (p) => { espera = p; } });
  await espera;
  const ev = eventoFetch('http://localhost/mecanico/', { mode: 'navigate' });
  ouvintes.fetch(ev);
  assert.equal(await ev.respondido, 'conteudo:./index.html');
});

test('arquivos do shell vêm do cache primeiro', async () => {
  let usouRede = false;
  const { ouvintes } = carregarSw({ fetchFn: async () => { usouRede = true; return 'rede'; } });
  let espera;
  ouvintes.install({ waitUntil: (p) => { espera = p; } });
  await espera;
  const ev = eventoFetch('http://localhost/mecanico/js/app.js', { chave: './js/app.js' });
  ouvintes.fetch(ev);
  assert.equal(await ev.respondido, 'conteudo:./js/app.js');
  assert.equal(usouRede, false);
});

test('ativação remove caches de versões antigas', async () => {
  const { ouvintes, caches } = carregarSw();
  caches.set('mecanico-v0.9.0', new Map());
  let espera;
  ouvintes.install({ waitUntil: (p) => { espera = p; } });
  await espera;
  ouvintes.activate({ waitUntil: (p) => { espera = p; } });
  await espera;
  assert.deepEqual([...caches.keys()].filter((k) => k.includes('0.9.0')), []);
});
