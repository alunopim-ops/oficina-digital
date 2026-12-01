// Nome social no app: saudação, ponto e cliente usam o nome de exibição vindo da API.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { criarDom, criarFetch, aguardar, PAYLOAD_XSS } from './ambiente.js';

const dom = criarDom();
const doc = dom.window.document;
const { iniciarApp } = await import('../js/app.js');

// O login devolve em "nome" o nome de exibição (fn_credenciais_usuario: coalesce(nome_social, nome)).
const carla = { id: 3, nome: 'Carla Mendes', email: 'carla@oficina.local', perfil: 'mecanico' };
const JORNADA = { entrada: '08:00', saida_almoco: '11:30', volta_almoco: '12:30', saida: '17:00', tolerancia_minutos: 5 };

function entrar() {
  doc.getElementById('m-email').value = 'carla@oficina.local';
  doc.getElementById('m-senha').value = 'senhaforte123';
  doc.getElementById('form-login').dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
}

test('lista: saudação neutra com o nome social e cliente pelo nome de exibição', async () => {
  dom.window.localStorage.clear();
  dom.window.location.hash = '';
  const fetchFn = criarFetch([
    ['POST', /^\/api\/auth\/login$/, () => [200, { token: 'mtok', usuario: carla }]],
    ['GET', /^\/api\/os\?/, () => [200, { total: 1, itens: [
      { id: 1, status: 'em_andamento', placa: 'BRA2E19', marca: 'VW', modelo: 'Gol', cliente_nome: 'Roberta Souza', descricao_problema: 'Revisão' },
    ] }]],
  ]);
  const app = iniciarApp({ doc, janela: dom.window, fetchFn });
  try {
    entrar();
    await aguardar(() => doc.getElementById('saudacao'));
    assert.equal(doc.getElementById('saudacao').textContent, 'Boas-vindas, Carla Mendes!');
    assert.match(doc.getElementById('tela').textContent, /Roberta Souza/);
  } finally {
    app.parar();
    doc.getElementById('btn-sair').click();
  }
});

test('saudação escapa o nome (sem injeção de HTML)', async () => {
  dom.window.localStorage.clear();
  dom.window.location.hash = '';
  const fetchFn = criarFetch([
    ['POST', /^\/api\/auth\/login$/, () => [200, { token: 'mtok', usuario: { ...carla, nome: PAYLOAD_XSS } }]],
    ['GET', /^\/api\/os\?/, () => [200, { total: 0, itens: [] }]],
  ]);
  const app = iniciarApp({ doc, janela: dom.window, fetchFn });
  try {
    entrar();
    await aguardar(() => doc.getElementById('saudacao'));
    assert.equal(doc.getElementById('tela').querySelectorAll('img, script').length, 0);
    assert.equal(globalThis.__xss, undefined);
  } finally {
    app.parar();
    doc.getElementById('btn-sair').click();
  }
});

test('bater ponto mostra e registra com o nome social', async () => {
  dom.window.localStorage.clear();
  dom.window.location.hash = '';
  const depois = {
    data: '2026-11-28', agora: '08:01', jornada: JORNADA, proxima: 'saida_almoco',
    marcacoes: [{ tipo: 'entrada', hora: '08:01', previsto: '08:00', diferenca_min: 1, situacao: 'no_horario', origem: 'app' }],
  };
  const fetchFn = criarFetch([
    ['POST', /^\/api\/auth\/login$/, () => [200, { token: 'mtok', usuario: carla }]],
    ['GET', /^\/api\/os\?/, () => [200, { total: 0, itens: [] }]],
    ['GET', /^\/api\/ponto\/hoje$/, () => [200, { data: '2026-11-28', agora: '08:01', jornada: JORNADA, proxima: 'entrada', marcacoes: [] }]],
    ['POST', /^\/api\/ponto$/, () => [200, depois]],
  ]);
  const app = iniciarApp({ doc, janela: dom.window, fetchFn });
  try {
    entrar();
    await aguardar(() => doc.getElementById('saudacao'));
    dom.window.location.hash = '#/ponto';
    await aguardar(() => doc.getElementById('ponto-nome'));
    assert.equal(doc.getElementById('ponto-nome').textContent, 'Carla Mendes');
    doc.getElementById('m-pin').value = '4821';
    doc.getElementById('form-ponto').dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
    await aguardar(() => /registrada/.test(doc.getElementById('alerta').textContent));
    assert.equal(doc.getElementById('alerta').textContent, 'Entrada de Carla Mendes registrada às 08:01.');
  } finally {
    app.parar();
    dom.window.location.hash = '';
    doc.getElementById('btn-sair').click();
  }
});
