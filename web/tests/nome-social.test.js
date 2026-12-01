// Nome social: é o nome exibido em todo o painel; o nome civil só aparece no cadastro.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { criarDom, criarFetch, aguardar, PAYLOAD_XSS } from './ambiente.js';

const dom = criarDom();
const doc = dom.window.document;
const { criarApi } = await import('../js/api.js');
const telas = await import('../js/telas.js');
const { nomeExibicao } = await import('../js/util.js');

function contexto(fetchFn, perfil = 'admin') {
  const tela = doc.getElementById('tela');
  tela.hidden = false;
  const avisos = [];
  return {
    api: criarApi({ fetchFn, armazenamento: dom.window.localStorage }),
    tela,
    usuario: { id: 1, nome: 'Usuário', perfil },
    anunciar: () => {},
    avisar: (m, erro) => avisos.push({ m, erro }),
    navegar: () => {},
    titulo: () => {},
    avisos,
  };
}

const enviar = (form) => form.dispatchEvent(new dom.window.Event('submit', { cancelable: true }));

const CLIENTE_SOCIAL = {
  id: 1, nome: 'Roberto Carlos Souza', nome_social: 'Roberta Souza', nome_exibicao: 'Roberta Souza',
  tipo_pessoa: 'F', documento: '52998224725', telefone: '11987654321', email: 'roberta@exemplo.com', qtd_veiculos: 1,
};
const CLIENTE_CIVIL = {
  id: 2, nome: 'Ana Lima', nome_social: null, nome_exibicao: 'Ana Lima',
  tipo_pessoa: 'F', documento: '11144477735', telefone: null, email: null, qtd_veiculos: 0,
};

test('nomeExibicao: prefere nome_exibicao, depois nome_social, depois nome', () => {
  assert.equal(nomeExibicao({ nome: 'Civil', nome_social: 'Social', nome_exibicao: 'Social' }), 'Social');
  assert.equal(nomeExibicao({ nome: 'Civil', nome_social: 'Social' }), 'Social');
  assert.equal(nomeExibicao({ nome: 'Civil', nome_social: null }), 'Civil');
  assert.equal(nomeExibicao({ nome: 'Civil', nome_social: '' }), 'Civil');
  assert.equal(nomeExibicao(null), '');
});

test('clientes: a lista mostra só o nome social; o nome civil não aparece fora do cadastro', async () => {
  const fetchFn = criarFetch([['GET', /^\/api\/clientes\?/, () => [200, { total: 2, itens: [CLIENTE_SOCIAL, CLIENTE_CIVIL] }]]]);
  const ctx = contexto(fetchFn);
  await telas.telaClientes(ctx, new URLSearchParams());
  const tabela = ctx.tela.querySelector('table').textContent;
  assert.match(tabela, /Roberta Souza/);
  assert.match(tabela, /Ana Lima/);
  assert.doesNotMatch(tabela, /Roberto Carlos/, 'nome civil não aparece na lista');
});

test('clientes: formulário tem "Nome civil" e "Nome social (opcional)" e envia nome_social', async () => {
  const fetchFn = criarFetch([
    ['GET', /^\/api\/clientes\/1$/, () => [200, { ...CLIENTE_SOCIAL, veiculos: [] }]],
    ['GET', /^\/api\/clientes\?/, () => [200, { total: 1, itens: [CLIENTE_SOCIAL] }]],
    ['POST', /^\/api\/clientes$/, () => [201, { id: 9 }]],
    ['PUT', /^\/api\/clientes\/1$/, () => [204, null]],
  ]);
  const ctx = contexto(fetchFn);
  await telas.telaClientes(ctx, new URLSearchParams());
  const t = ctx.tela;
  assert.equal(t.querySelector('label[for="c-nome"]').textContent, 'Nome civil *');
  assert.equal(t.querySelector('label[for="c-nome-social"]').textContent, 'Nome social (opcional)');
  assert.equal(t.querySelector('#c-nome-social').required, false);
  assert.equal(t.querySelector('#c-nome-social').maxLength, 120);

  // Novo cliente sem nome social: vai null (o banco guarda NULL e exibe o nome civil)
  t.querySelector('#btn-novo').click();
  const form = t.querySelector('#form-cliente');
  form.querySelector('#c-nome').value = 'Ana Lima';
  form.querySelector('#c-doc').value = '111.444.777-35';
  enviar(form);
  await aguardar(() => fetchFn.chamadas.some((c) => c.metodo === 'POST'));
  const post = fetchFn.chamadas.find((c) => c.metodo === 'POST').corpo;
  assert.equal(post.nome, 'Ana Lima');
  assert.equal(post.nome_social, null);

  // Edição: o cadastro mostra os dois nomes e envia o nome social alterado
  await aguardar(() => ctx.avisos.some((a) => a.m === 'Cliente salvo.'));
  await new Promise((r) => setTimeout(r, 20)); // a tela é redesenhada depois do aviso
  ctx.tela.querySelector('button[data-acao="editar"]').click();
  await aguardar(() => ctx.tela.querySelector('#c-nome').value !== '');
  const f2 = ctx.tela.querySelector('#form-cliente');
  assert.equal(f2.querySelector('#c-nome').value, 'Roberto Carlos Souza', 'nome civil aparece no cadastro');
  assert.equal(f2.querySelector('#c-nome-social').value, 'Roberta Souza');
  f2.querySelector('#c-nome-social').value = '  Roberta S.  ';
  enviar(f2);
  await aguardar(() => fetchFn.chamadas.some((c) => c.metodo === 'PUT'));
  assert.equal(fetchFn.chamadas.find((c) => c.metodo === 'PUT').corpo.nome_social, 'Roberta S.');
});

test('erro de validação do nome social aparece junto do campo', async () => {
  const fetchFn = criarFetch([
    ['GET', /^\/api\/clientes\?/, () => [200, { total: 0, itens: [] }]],
    ['POST', /^\/api\/clientes$/, () => [400, { detail: 'Corrija os campos destacados.', errors: { nome_social: ['O nome social deve ter entre 2 e 120 caracteres.'] } }]],
  ]);
  const ctx = contexto(fetchFn);
  await telas.telaClientes(ctx, new URLSearchParams());
  ctx.tela.querySelector('#btn-novo').click();
  const form = ctx.tela.querySelector('#form-cliente');
  form.querySelector('#c-nome').value = 'Ana Lima';
  form.querySelector('#c-doc').value = '11144477735';
  form.querySelector('#c-nome-social').value = 'A';
  enviar(form);
  await aguardar(() => form.querySelector('#c-nome-social').getAttribute('aria-invalid') === 'true');
  assert.match(form.querySelector('#erro-c-nome-social').textContent, /entre 2 e 120/);
});

test('selects de cliente e de mecânico usam o nome social (veículos, nova OS, detalhe e ponto)', async () => {
  const mecanicos = [{ id: 3, nome: 'Carlos Mendes', nome_social: 'Carla Mendes', nome_exibicao: 'Carla Mendes', perfil: 'mecanico' }];
  const fetchFn = criarFetch([
    ['GET', /^\/api\/veiculos/, () => [200, { total: 0, itens: [] }]],
    ['GET', /^\/api\/clientes\?/, () => [200, { total: 1, itens: [CLIENTE_SOCIAL] }]],
    ['GET', /^\/api\/usuarios/, () => [200, mecanicos]],
    ['GET', /^\/api\/os\/7$/, () => [200, {
      id: 7, status: 'aberta', km_entrada: 1, descricao_problema: 'x', diagnostico: '', valor_servicos: 0, valor_pecas: 0,
      desconto: 0, valor_total: 0, valor_pago: 0, saldo: 0, previsao_entrega: null, aberta_em: '2026-11-26T12:00:00Z',
      cliente: { id: 1, nome: 'Roberta Souza', telefone: null }, veiculo: { id: 1, placa: 'BRA2E19', marca: 'VW', modelo: 'Gol' },
      mecanico: { id: 3, nome: 'Carla Mendes' }, servicos: [], pecas: [], pagamentos: [],
    }]],
    ['GET', /^\/api\/pecas/, () => [200, { total: 0, itens: [] }]],
    ['GET', /^\/api\/ponto\/relatorio/, () => [200, { jornada: {}, resumo: [], dias: [] }]],
  ]);
  const ctx = contexto(fetchFn);
  const textoOpcoes = (sel) => [...ctx.tela.querySelector(sel).options].map((o) => o.textContent).join('|');

  await telas.telaVeiculos(ctx, new URLSearchParams());
  assert.match(textoOpcoes('#v-cliente'), /Roberta Souza/);
  assert.doesNotMatch(textoOpcoes('#v-cliente'), /Roberto/);

  await telas.telaNovaOs(ctx);
  assert.match(textoOpcoes('#os-cliente'), /Roberta Souza/);
  assert.match(textoOpcoes('#os-mecanico'), /Carla Mendes/);
  assert.doesNotMatch(textoOpcoes('#os-mecanico'), /Carlos/);

  await telas.telaDetalheOs(ctx, '7');
  assert.match(textoOpcoes('#d-mec'), /Carla Mendes/);
  assert.match(ctx.tela.textContent, /Roberta Souza/);

  await telas.telaControlePonto(ctx, new URLSearchParams('de=2026-11-01&ate=2026-11-28'));
  assert.match(textoOpcoes('#cp-usuario'), /Carla Mendes/);
  assert.match(textoOpcoes('#aj-usuario'), /Carla Mendes/);
});

test('equipe: lista pelo nome social, cadastro mostra o civil e envia nome_social', async () => {
  const fetchFn = criarFetch([
    ['GET', /^\/api\/usuarios/, () => [200, [
      { id: 3, nome: 'Carlos Mendes', nome_social: 'Carla Mendes', nome_exibicao: 'Carla Mendes', email: 'carla@oficina.local', perfil: 'mecanico', ativo: true, tem_pin: true, pin_bloqueado_ate: null },
      { id: 5, nome: PAYLOAD_XSS, nome_social: PAYLOAD_XSS, nome_exibicao: PAYLOAD_XSS, email: 'x@oficina.local', perfil: 'atendente', ativo: true, tem_pin: false, pin_bloqueado_ate: null },
    ]]],
    ['POST', /^\/api\/usuarios$/, () => [201, { id: 9 }]],
    ['PUT', /^\/api\/usuarios\/3$/, () => [204, null]],
  ]);
  const ctx = contexto(fetchFn);
  await telas.telaFuncionarios(ctx);
  assert.equal(ctx.tela.querySelector('#titulo-tela').textContent, 'Equipe');
  assert.equal(ctx.tela.querySelectorAll('script, img').length, 0, 'nome social é escapado');
  const tabela = ctx.tela.querySelector('table').textContent;
  assert.match(tabela, /Carla Mendes/);
  assert.doesNotMatch(tabela, /Carlos Mendes/, 'nome civil fora da lista');

  // Edição: o formulário mostra os dois nomes; o título usa o nome social
  ctx.tela.querySelector('button[data-acao="editar"][data-id="3"]').click();
  const form = ctx.tela.querySelector('#form-funcionario');
  assert.equal(form.querySelector('#fu-nome').value, 'Carlos Mendes');
  assert.equal(form.querySelector('#fu-nome-social').value, 'Carla Mendes');
  assert.equal(ctx.tela.querySelector('#titulo-form-funcionario').textContent, 'Editar: Carla Mendes');
  enviar(form);
  await aguardar(() => fetchFn.chamadas.some((c) => c.metodo === 'PUT'));
  assert.equal(fetchFn.chamadas.find((c) => c.metodo === 'PUT').corpo.nome_social, 'Carla Mendes');

  // Cadastro novo com nome social: o aviso usa o nome social
  await aguardar(() => ctx.tela.querySelector('#btn-novo'));
  ctx.tela.querySelector('#btn-novo').click();
  const f2 = ctx.tela.querySelector('#form-funcionario');
  f2.querySelector('#fu-nome').value = 'Paulo Reis';
  f2.querySelector('#fu-nome-social').value = 'Paula Reis';
  f2.querySelector('#fu-email').value = 'paula@oficina.local';
  f2.querySelector('#fu-senha').value = 'senhaforte2026';
  enviar(f2);
  await aguardar(() => fetchFn.chamadas.some((c) => c.metodo === 'POST'));
  const post = fetchFn.chamadas.find((c) => c.metodo === 'POST').corpo;
  assert.equal(post.nome, 'Paulo Reis');
  assert.equal(post.nome_social, 'Paula Reis');
  await aguardar(() => ctx.avisos.some((a) => /Cadastro de/.test(a.m)));
  assert.equal(ctx.avisos.at(-1).m, 'Cadastro de Paula Reis criado.');
});

test('menu usa linguagem neutra ("Equipe")', () => {
  assert.equal(doc.querySelector('a[data-rota="funcionarios"]').textContent, 'Equipe');
});
