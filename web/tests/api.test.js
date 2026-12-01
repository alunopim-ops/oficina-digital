import { test } from 'node:test';
import assert from 'node:assert/strict';
import { criarDom, criarFetch } from './ambiente.js';

const dom = criarDom();
const { criarApi, ErroApi, CHAVE_TOKEN } = await import('../js/api.js');

const usuario = { id: 1, nome: 'Administrador', email: 'admin@oficina.local', perfil: 'admin' };

test('o painel guarda o token na chave "token" (separada do app do mecânico)', async () => {
  dom.window.localStorage.clear();
  const fetchFn = criarFetch([['POST', /^\/api\/auth\/login$/, () => [200, { token: 'abc', usuario }]]]);
  const api = criarApi({ fetchFn, armazenamento: dom.window.localStorage });

  await api.login('admin@oficina.local', 'senhaforte123');

  assert.equal(CHAVE_TOKEN, 'token');
  assert.equal(dom.window.localStorage.getItem('token'), 'abc');
  assert.equal(dom.window.localStorage.getItem('mtoken'), null);
  assert.deepEqual(api.usuario(), usuario);
  assert.deepEqual(fetchFn.chamadas[0].corpo, { email: 'admin@oficina.local', senha: 'senhaforte123' });
});

test('envia o token no cabeçalho Authorization', async () => {
  dom.window.localStorage.setItem('token', 'tok-123');
  const fetchFn = criarFetch([['GET', /^\/api\/painel$/, () => [200, {}]]]);
  const api = criarApi({ fetchFn, armazenamento: dom.window.localStorage });
  await api.get('/api/painel');
  assert.equal(fetchFn.chamadas[0].headers.Authorization, 'Bearer tok-123');
});

test('401 limpa a sessão e avisa a aplicação', async () => {
  dom.window.localStorage.setItem('token', 'expirado');
  dom.window.localStorage.setItem('token_usuario', JSON.stringify(usuario));
  let avisado = false;
  const fetchFn = criarFetch([['GET', /^\/api\/os/, () => [401, { title: 'Não autenticado' }]]]);
  const api = criarApi({ fetchFn, armazenamento: dom.window.localStorage, aoNaoAutorizado: () => { avisado = true; } });

  await assert.rejects(api.get('/api/os'), (e) => e instanceof ErroApi && e.status === 401);
  assert.equal(avisado, true);
  assert.equal(dom.window.localStorage.getItem('token'), null);
  assert.equal(api.usuario(), null);
});

test('login com senha errada não dispara o fluxo de sessão expirada', async () => {
  let avisado = false;
  const fetchFn = criarFetch([['POST', /^\/api\/auth\/login$/, () => [401, { detail: 'E-mail ou senha inválidos.' }]]]);
  const api = criarApi({ fetchFn, armazenamento: dom.window.localStorage, aoNaoAutorizado: () => { avisado = true; } });
  await assert.rejects(api.login('a@b.com', 'x'), /E-mail ou senha inválidos/);
  assert.equal(avisado, false);
});

test('erros de validação trazem os campos (ProblemDetails.errors)', async () => {
  const fetchFn = criarFetch([['POST', /^\/api\/clientes$/, () => [400, {
    title: 'Dados inválidos', detail: 'Corrija os campos destacados.', errors: { documento: ['CPF inválido.'] },
  }]]]);
  const api = criarApi({ fetchFn, armazenamento: dom.window.localStorage });
  await assert.rejects(api.post('/api/clientes', {}), (e) => {
    assert.equal(e.status, 400);
    assert.deepEqual(e.campos, { documento: ['CPF inválido.'] });
    assert.equal(e.message, 'Corrija os campos destacados.');
    return true;
  });
});

test('falha de rede vira ErroApi com semConexao', async () => {
  const api = criarApi({ fetchFn: async () => { throw new TypeError('Failed to fetch'); }, armazenamento: dom.window.localStorage });
  await assert.rejects(api.get('/api/painel'), (e) => e.semConexao === true && e.status === 0);
});

test('204 devolve null', async () => {
  const fetchFn = criarFetch([['PUT', /^\/api\/clientes\/1$/, () => [204, null]]]);
  const api = criarApi({ fetchFn, armazenamento: dom.window.localStorage });
  assert.equal(await api.put('/api/clientes/1', { nome: 'x' }), null);
});

test('qs ignora vazios e codifica valores', () => {
  const api = criarApi({ fetchFn: async () => null, armazenamento: dom.window.localStorage });
  assert.equal(api.qs({ busca: 'São & Cia', pagina: 1, vazio: '', nulo: null }), '?busca=S%C3%A3o+%26+Cia&pagina=1');
  assert.equal(api.qs({}), '');
});

test('funciona sem localStorage (sessão em memória)', async () => {
  const quebrado = { getItem() { throw new Error('x'); }, setItem() { throw new Error('x'); }, removeItem() { throw new Error('x'); } };
  const fetchFn = criarFetch([
    ['POST', /^\/api\/auth\/login$/, () => [200, { token: 'mem', usuario }]],
    ['GET', /^\/api\/painel$/, (req) => [200, { auth: req.headers.Authorization }]],
  ]);
  const api = criarApi({ fetchFn, armazenamento: quebrado });
  await api.login('a@b.com', 'x');
  assert.deepEqual(await api.get('/api/painel'), { auth: 'Bearer mem' });
});
