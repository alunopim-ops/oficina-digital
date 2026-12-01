import { test } from 'node:test';
import assert from 'node:assert/strict';
import { criarDom, PAYLOAD_XSS } from './ambiente.js';

criarDom();
const util = await import('../js/util.js');

test('esc escapa todos os caracteres perigosos', () => {
  assert.equal(util.esc('<a href="x" onclick=\'y\'>`=&</a>'),
    '&lt;a href&#61;&quot;x&quot; onclick&#61;&#39;y&#39;&gt;&#96;&#61;&amp;&lt;/a&gt;');
  assert.equal(util.esc(null), '');
  assert.equal(util.esc(undefined), '');
  assert.equal(util.esc(0), '0');
});

test('esc impede injeção de HTML quando o resultado vai para innerHTML', () => {
  const div = document.createElement('div');
  div.innerHTML = `<p title="${util.esc(PAYLOAD_XSS)}">${util.esc(PAYLOAD_XSS)}</p>`;
  assert.equal(div.querySelectorAll('img, script').length, 0);
  assert.equal(div.querySelector('p').getAttribute('title'), PAYLOAD_XSS);
  assert.equal(div.querySelector('p').textContent, PAYLOAD_XSS);
});

test('formatação de moeda, número e datas em pt-BR', () => {
  assert.match(util.moeda(1234.5), /R\$\s?1\.234,50/);
  assert.equal(util.moeda('abc'), '—');
  assert.equal(util.numero(1234567), '1.234.567');
  assert.equal(util.data('2026-11-26'), '26/11/2026');
  assert.equal(util.data(null), '—');
  assert.equal(util.dataHora('2026-11-26T17:30:00Z'), '26/11/2026, 14:30');
  assert.equal(util.hojeIso(new Date('2026-11-27T02:00:00Z')), '2026-11-26'); // 23h em Brasília
});

test('formata CPF, CNPJ (inclusive alfanumérico) e telefone', () => {
  assert.equal(util.formatarDocumento('52998224725'), '529.982.247-25');
  assert.equal(util.formatarDocumento('11222333000181'), '11.222.333/0001-81');
  assert.equal(util.formatarDocumento('12ABC34501DE35'), '12.ABC.345/01DE-35');
  assert.equal(util.formatarTelefone('11987654321'), '(11) 98765-4321');
  assert.equal(util.formatarTelefone('1133224455'), '(11) 3322-4455');
});

test('máquina de estados do front espelha a do banco', () => {
  assert.deepEqual(util.TRANSICOES.aberta, ['em_andamento', 'cancelada']);
  assert.deepEqual(util.TRANSICOES.entregue, []);
  assert.deepEqual(util.TRANSICOES.cancelada, []);
  assert.ok(Object.isFrozen(util.TRANSICOES));
});

test('seloStatus escapa o status', () => {
  const html = util.seloStatus('<b>x</b>');
  assert.ok(!html.includes('<b>'));
});

test('lerFormulario converte tipos e trata vazios como null', () => {
  const form = document.createElement('form');
  form.innerHTML = `
    <input name="nome" value="  Ana  ">
    <input name="qtd" data-tipo="inteiro" value="3">
    <input name="valor" data-tipo="decimal" type="number" value="10.5">
    <input name="vazio" value="">
    <input name="ativo" type="checkbox" checked>
    <input name="desligado" value="x" disabled>`;
  assert.deepEqual(util.lerFormulario(form), { nome: 'Ana', qtd: 3, valor: 10.5, vazio: null, ativo: true });
});

test('mostrarErros marca campos com aria-invalid, aria-describedby e foca o primeiro', () => {
  const form = document.createElement('form');
  form.innerHTML = '<input id="f-nome" name="nome"><input id="f-email" name="email">';
  document.body.append(form);
  util.mostrarErros(form, { nome: ['Obrigatório.'], email: ['Inválido.'], inexistente: ['x'] });

  const nome = form.querySelector('#f-nome');
  assert.equal(nome.getAttribute('aria-invalid'), 'true');
  assert.equal(nome.getAttribute('aria-describedby'), 'erro-f-nome');
  assert.equal(form.querySelector('#erro-f-nome').textContent, 'Obrigatório.');
  assert.equal(document.activeElement, nome);

  util.mostrarErros(form, null);
  assert.equal(form.querySelectorAll('[aria-invalid]').length, 0);
  assert.equal(form.querySelectorAll('.erro-campo').length, 0);
  form.remove();
});

test('mensagens de erro do servidor entram como texto, não como HTML', () => {
  const form = document.createElement('form');
  form.innerHTML = '<input id="f-x" name="x">';
  util.mostrarErros(form, { x: [PAYLOAD_XSS] });
  assert.equal(form.querySelectorAll('img, script').length, 0);
});

test('armazenamento não quebra quando o localStorage lança exceção', () => {
  const original = globalThis.localStorage;
  Object.defineProperty(globalThis, 'localStorage', {
    configurable: true,
    get() { throw new Error('bloqueado'); },
  });
  try {
    assert.equal(util.armazenamento.ler('x', 'padrao'), 'padrao');
    assert.equal(util.armazenamento.gravar('x', '1'), false);
    util.armazenamento.remover('x');
  } finally {
    Object.defineProperty(globalThis, 'localStorage', { value: original, configurable: true, writable: true });
  }
});
