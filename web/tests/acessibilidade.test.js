import { test } from 'node:test';
import assert from 'node:assert/strict';
import { criarDom, HTML } from './ambiente.js';

const dom = criarDom();
const doc = dom.window.document;
const a11y = await import('../js/acessibilidade.js');

test('documento em pt-BR com título e viewport', () => {
  assert.equal(doc.documentElement.lang, 'pt-BR');
  assert.ok(doc.title.length > 0);
  assert.ok(doc.querySelector('meta[name="viewport"]'));
});

test('link para pular o menu é o primeiro elemento focável e aponta para o main', () => {
  const primeiro = doc.body.querySelector('a, button, input, select, textarea');
  assert.equal(primeiro.className, 'pular-menu');
  assert.equal(primeiro.getAttribute('href'), '#conteudo');
  const main = doc.getElementById('conteudo');
  assert.equal(main.tagName, 'MAIN');
  assert.equal(main.getAttribute('tabindex'), '-1');
});

test('todo campo de formulário tem rótulo associado', () => {
  for (const campo of doc.querySelectorAll('input, select, textarea')) {
    const rotulo = campo.id && doc.querySelector(`label[for="${campo.id}"]`);
    assert.ok(rotulo || campo.closest('label') || campo.getAttribute('aria-label'), `campo sem rótulo: ${campo.outerHTML}`);
  }
});

test('regiões aria-live para anúncios e alertas', () => {
  assert.equal(doc.getElementById('anuncio').getAttribute('aria-live'), 'polite');
  const alerta = doc.getElementById('alerta');
  assert.equal(alerta.getAttribute('role'), 'alert');
  assert.equal(alerta.getAttribute('aria-live'), 'assertive');
  assert.equal(doc.getElementById('login-erro').getAttribute('role'), 'alert');
});

test('navegação principal identificada e botões com nome acessível', () => {
  assert.equal(doc.querySelector('nav').getAttribute('aria-label'), 'Menu principal');
  for (const b of doc.querySelectorAll('button')) {
    assert.ok((b.textContent.trim() || b.getAttribute('aria-label')), `botão sem nome: ${b.outerHTML}`);
  }
});

test('HTML sem scripts inline nem atributos de evento (compatível com a CSP)', () => {
  assert.ok(!/\son[a-z]+\s*=/i.test(HTML));
  for (const s of doc.querySelectorAll('script')) assert.ok(s.getAttribute('src'), 'script inline encontrado');
  assert.ok(!/style\s*=/.test(HTML), 'atributo style inline encontrado');
});

test('alto contraste alterna, atualiza aria-pressed e persiste', () => {
  dom.window.localStorage.clear();
  a11y.aplicarPreferencias(doc);
  const botao = doc.getElementById('btn-contraste');
  assert.equal(doc.documentElement.dataset.contraste, 'normal');
  assert.equal(botao.getAttribute('aria-pressed'), 'false');

  assert.equal(a11y.alternarContraste(doc), true);
  assert.equal(doc.documentElement.dataset.contraste, 'alto');
  assert.equal(botao.getAttribute('aria-pressed'), 'true');
  assert.equal(dom.window.localStorage.getItem('pref_contraste'), 'alto');

  doc.documentElement.dataset.contraste = 'normal';
  a11y.aplicarPreferencias(doc); // relê a preferência salva
  assert.equal(doc.documentElement.dataset.contraste, 'alto');
  a11y.alternarContraste(doc);
});

test('ajuste de fonte respeita os limites e desabilita os botões nos extremos', () => {
  dom.window.localStorage.clear();
  a11y.aplicarPreferencias(doc);
  assert.equal(a11y.ajustarFonte(+1, doc), 112.5);
  for (let i = 0; i < 10; i++) a11y.ajustarFonte(+1, doc);
  assert.equal(doc.documentElement.dataset.fonte, String(a11y.NIVEIS_FONTE.length - 1));
  assert.equal(doc.getElementById('btn-fonte-maior').disabled, true);

  for (let i = 0; i < 10; i++) a11y.ajustarFonte(-1, doc);
  assert.equal(doc.documentElement.dataset.fonte, '0');
  assert.equal(doc.getElementById('btn-fonte-menor').disabled, true);

  assert.equal(a11y.ajustarFonte(0, doc), 100);
  assert.equal(dom.window.localStorage.getItem('pref_fonte'), '1');
});

test('preferência de fonte inválida no armazenamento volta ao padrão', () => {
  dom.window.localStorage.setItem('pref_fonte', '99');
  a11y.aplicarPreferencias(doc);
  assert.equal(doc.documentElement.dataset.fonte, '1');
});

test('CSS define alto contraste, foco visível e alvo de toque mínimo', async () => {
  const { readFileSync } = await import('node:fs');
  const css = readFileSync(new URL('../css/estilo.css', import.meta.url), 'utf8');
  assert.match(css, /html\[data-contraste="alto"\]/);
  assert.match(css, /:focus-visible/);
  assert.match(css, /\.pular-menu:focus/);
  assert.match(css, /min-height:\s*2\.75rem/);
  assert.match(css, /prefers-reduced-motion/);
});
