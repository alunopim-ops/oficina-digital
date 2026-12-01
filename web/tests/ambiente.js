// Ambiente jsdom compartilhado pelos testes do painel.
import { JSDOM } from 'jsdom';
import { readFileSync } from 'node:fs';

export const HTML = readFileSync(new URL('../index.html', import.meta.url), 'utf8');

/** Cria um DOM a partir do index.html real e expõe window/document/localStorage como globais. */
export function criarDom(url = 'http://localhost/') {
  const dom = new JSDOM(HTML, { url, pretendToBeVisual: true });
  dom.window.__OFICINA_TESTE__ = true;
  for (const [nome, valor] of Object.entries({
    window: dom.window,
    document: dom.window.document,
    localStorage: dom.window.localStorage,
    HTMLElement: dom.window.HTMLElement,
  })) {
    Object.defineProperty(globalThis, nome, { value: valor, configurable: true, writable: true });
  }
  return dom;
}

/** Resposta HTTP falsa no formato da Fetch API. */
export function resposta(status, corpo) {
  if (status === 204) return new Response(null, { status });
  return new Response(JSON.stringify(corpo), { status, headers: { 'content-type': 'application/json' } });
}

/**
 * fetch falso: rotas é uma lista de [metodo, regex do caminho, (req) => [status, corpo]].
 * Guarda as chamadas feitas em fetchFalso.chamadas.
 */
export function criarFetch(rotas) {
  const chamadas = [];
  const fn = async (url, opcoes = {}) => {
    const caminho = String(url).replace(/^https?:\/\/[^/]+/, '');
    const metodo = opcoes.method ?? 'GET';
    const req = { caminho, metodo, headers: opcoes.headers ?? {}, corpo: opcoes.body ? JSON.parse(opcoes.body) : undefined };
    chamadas.push(req);
    for (const [m, padrao, tratar] of rotas) {
      if (m === metodo && padrao.test(caminho)) {
        const [status, corpo] = tratar(req);
        return resposta(status, corpo);
      }
    }
    return resposta(404, { title: 'Não encontrado', detail: `Rota falsa ausente: ${metodo} ${caminho}` });
  };
  fn.chamadas = chamadas;
  return fn;
}

export const esperar = (ms = 0) => new Promise((r) => setTimeout(r, ms));

/** Espera até a condição ser verdadeira (ou estoura o tempo). */
export async function aguardar(condicao, limiteMs = 2000) {
  const inicio = Date.now();
  while (!condicao()) {
    if (Date.now() - inicio > limiteMs) throw new Error('Tempo esgotado aguardando condição');
    await esperar(10);
  }
}

export const PAYLOAD_XSS = '<img src=x onerror="globalThis.__xss=1">"\'><script>globalThis.__xss=2</script>';
