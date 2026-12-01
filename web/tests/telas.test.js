import { test } from 'node:test';
import assert from 'node:assert/strict';
import { criarDom, criarFetch, aguardar, PAYLOAD_XSS } from './ambiente.js';

const dom = criarDom();
const doc = dom.window.document;
const { criarApi } = await import('../js/api.js');
const telas = await import('../js/telas.js');
const { iniciar, interpretarHash } = await import('../js/app.js');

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

const semXss = (raiz) => {
  assert.equal(raiz.querySelectorAll('img, script, iframe').length, 0, 'elemento injetado encontrado');
  for (const el of raiz.querySelectorAll('*')) {
    for (const attr of el.attributes) assert.ok(!/^on/i.test(attr.name), `atributo de evento injetado: ${attr.name}`);
  }
  assert.equal(globalThis.__xss, undefined);
};

const osExemplo = (status, extra = {}) => ({
  id: 7, status, km_entrada: 1000, descricao_problema: PAYLOAD_XSS, diagnostico: PAYLOAD_XSS,
  valor_servicos: 100, valor_pecas: 50, desconto: 0, valor_total: 150, valor_pago: 0, saldo: 150,
  previsao_entrega: null, aberta_em: '2026-11-26T12:00:00Z',
  cliente: { id: 1, nome: PAYLOAD_XSS, telefone: '11987654321', documento: '52998224725' },
  veiculo: { id: 1, placa: 'BRA2E19', marca: PAYLOAD_XSS, modelo: 'Gol', ano: 2019, km: 1000 },
  mecanico: { id: 3, nome: PAYLOAD_XSS },
  servicos: [{ id: 1, descricao: PAYLOAD_XSS, quantidade: 1, valor_unitario: 100, subtotal: 100 }],
  pecas: [{ id: 1, peca_id: 2, codigo: 'X-1', nome: PAYLOAD_XSS, quantidade: 2, valor_unitario: 25, subtotal: 50 }],
  pagamentos: [],
  ...extra,
});

test('interpretarHash separa rota, segmentos e parâmetros', () => {
  const r = interpretarHash('#/os/12?status=aberta');
  assert.equal(r.rota, 'os');
  assert.deepEqual(r.segmentos, ['os', '12']);
  assert.equal(r.params.get('status'), 'aberta');
  assert.equal(interpretarHash('').rota, 'painel');
});

test('lista de clientes com dados maliciosos não executa nem injeta HTML', async () => {
  const fetchFn = criarFetch([['GET', /^\/api\/clientes/, () => [200, {
    total: 1,
    itens: [{ id: 1, nome: PAYLOAD_XSS, documento: '52998224725', telefone: '11987654321', email: PAYLOAD_XSS, qtd_veiculos: 2 }],
  }]]]);
  const ctx = contexto(fetchFn);
  await telas.telaClientes(ctx, new URLSearchParams('busca=' + encodeURIComponent(PAYLOAD_XSS)));

  semXss(ctx.tela);
  assert.ok(ctx.tela.textContent.includes(PAYLOAD_XSS), 'o texto malicioso aparece apenas como texto');
  assert.equal(ctx.tela.querySelector('#busca').value, PAYLOAD_XSS);
  assert.ok(ctx.tela.textContent.includes('529.982.247-25'));
});

test('detalhe da OS escapa todos os campos', async () => {
  const fetchFn = criarFetch([
    ['GET', /^\/api\/os\/7$/, () => [200, osExemplo('em_andamento')]],
    ['GET', /^\/api\/pecas/, () => [200, { total: 1, itens: [{ id: 2, codigo: 'X-1', nome: PAYLOAD_XSS, estoque: 5 }] }]],
    ['GET', /^\/api\/usuarios/, () => [200, [{ id: 3, nome: PAYLOAD_XSS }]]],
  ]);
  const ctx = contexto(fetchFn);
  await telas.telaDetalheOs(ctx, '7');
  semXss(ctx.tela);
  assert.equal(ctx.tela.querySelector('#d-diag').value, PAYLOAD_XSS);
});

test('mecânico só vê os status permitidos e não vê ações de balcão', async () => {
  const fetchFn = criarFetch([
    ['GET', /^\/api\/os\/7$/, () => [200, osExemplo('em_andamento')]],
    ['GET', /^\/api\/pecas/, () => [200, { total: 0, itens: [] }]],
  ]);
  const ctx = contexto(fetchFn, 'mecanico');
  await telas.telaDetalheOs(ctx, '7');

  const status = [...ctx.tela.querySelectorAll('button[data-status]')].map((b) => b.dataset.status);
  assert.deepEqual(status, ['aguardando_peca', 'concluida']); // "cancelada" é só do balcão
  assert.equal(ctx.tela.querySelector('#form-servico'), null);
  assert.equal(ctx.tela.querySelector('[data-acao="remover-peca"]'), null);
  assert.ok(ctx.tela.querySelector('#form-peca-os'), 'mecânico pode lançar peças');
  assert.ok(!fetchFn.chamadas.some((c) => c.caminho.startsWith('/api/usuarios')), 'não consulta usuários');
});

test('mecânico salvando diagnóstico envia apenas o diagnóstico', async () => {
  const fetchFn = criarFetch([
    ['GET', /^\/api\/os\/7$/, () => [200, osExemplo('em_andamento', { diagnostico: '' })]],
    ['GET', /^\/api\/pecas/, () => [200, { total: 0, itens: [] }]],
    ['PATCH', /^\/api\/os\/7$/, () => [200, osExemplo('em_andamento')]],
  ]);
  const ctx = contexto(fetchFn, 'mecanico');
  await telas.telaDetalheOs(ctx, '7');
  const form = ctx.tela.querySelector('#form-diagnostico');
  form.querySelector('#d-diag').value = 'Bobina de ignição com defeito';
  form.dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
  await aguardar(() => fetchFn.chamadas.some((c) => c.metodo === 'PATCH'));
  const patch = fetchFn.chamadas.find((c) => c.metodo === 'PATCH');
  assert.deepEqual(patch.corpo, { diagnostico: 'Bobina de ignição com defeito' });
});

test('OS entregue não oferece transições nem edição', async () => {
  const fetchFn = criarFetch([['GET', /^\/api\/os\/7$/, () => [200, osExemplo('entregue', { saldo: 0, valor_pago: 150 })]]]);
  const ctx = contexto(fetchFn, 'admin');
  await telas.telaDetalheOs(ctx, '7');
  assert.equal(ctx.tela.querySelectorAll('button[data-status]').length, 0);
  assert.equal(ctx.tela.querySelector('#form-peca-os'), null);
  assert.equal(ctx.tela.querySelector('#d-diag').disabled, true);
});

test('erro de validação do servidor marca o campo no formulário', async () => {
  const fetchFn = criarFetch([
    ['GET', /^\/api\/clientes/, () => [200, { total: 0, itens: [] }]],
    ['POST', /^\/api\/clientes$/, () => [400, { title: 'Dados inválidos', detail: 'Corrija os campos destacados.', errors: { documento: ['CPF inválido.'] } }]],
  ]);
  const ctx = contexto(fetchFn);
  await telas.telaClientes(ctx, new URLSearchParams());
  ctx.tela.querySelector('#btn-novo').click();
  const form = ctx.tela.querySelector('#form-cliente');
  form.querySelector('#c-nome').value = 'Fulano de Tal';
  form.querySelector('#c-doc').value = '123';
  form.dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
  await aguardar(() => form.querySelector('#c-doc').getAttribute('aria-invalid') === 'true');
  assert.equal(form.querySelector('#erro-c-doc').textContent, 'CPF inválido.');
  assert.deepEqual(ctx.avisos.at(-1), { m: 'Corrija os campos destacados.', erro: true });
});

test('painel de faturamento monta os totais por forma de pagamento', async () => {
  const fetchFn = criarFetch([
    ['GET', /^\/api\/relatorios\/faturamento\/mensal/, () => [200, [{ mes: '2026-11-01', qtd_os: 3, ticket_medio: 200, total: 600 }]]],
    ['GET', /^\/api\/relatorios\/faturamento\?/, () => [200, {
      total: 600, qtd_pagamentos: 4, por_forma: { dinheiro: 100, pix: 500, debito: 0, credito: 0, boleto: 0 },
      dias: [{ dia: '2026-11-26', qtd_os: 3, qtd_pagamentos: 4, total: 600 }],
    }]],
    ['GET', /^\/api\/relatorios\/estoque-critico/, () => [200, [{ codigo: 'VELA', nome: 'Vela', estoque: 3, estoque_minimo: 8, sugestao_compra: 13, custo_reposicao: 273 }]]],
  ]);
  const ctx = contexto(fetchFn);
  await telas.telaFaturamento(ctx, new URLSearchParams('de=2026-11-01&ate=2026-11-26'));
  const texto = ctx.tela.textContent;
  assert.match(texto, /Pix/);
  assert.match(texto, /R\$\s?500,00/);
  assert.match(texto, /11\/2026/);
  assert.match(texto, /Vela/);
  assert.ok(fetchFn.chamadas.some((c) => c.caminho === '/api/relatorios/faturamento?de=2026-11-01&ate=2026-11-26'));
});

test('painel mostra quantas OS estão sem mecânico, com link para a lista filtrada', async () => {
  const fetchFn = criarFetch([
    ['GET', /^\/api\/painel$/, () => [200, { os_por_status: [], faturamento_hoje: 0, faturamento_mes: 0, a_receber: 0, alertas_estoque: 0, os_atrasadas: 0, os_sem_mecanico: 2 }]],
    ['GET', /^\/api\/pecas\/alertas$/, () => [200, []]],
  ]);
  const ctx = contexto(fetchFn);
  await telas.telaPainel(ctx);
  const link = ctx.tela.querySelector('a.indicador-link');
  assert.ok(link, 'indicador é um link');
  assert.equal(link.getAttribute('href'), '#/os?sem_mecanico=true');
  assert.match(link.textContent, /2\s*OS sem mecânico/);
});

test('lista de OS destaca as que estão sem mecânico e filtra por elas', async () => {
  const base = { cliente_nome: 'Cliente', placa: 'ABC1234', modelo: 'Uno', aberta_em: '2026-11-28T12:00:00Z', valor_total: 0, saldo: 0 };
  const fetchFn = criarFetch([['GET', /^\/api\/os/, () => [200, { total: 3, itens: [
    { ...base, id: 3, status: 'aberta', mecanico_id: null, mecanico_nome: null },
    { ...base, id: 2, status: 'entregue', mecanico_id: null, mecanico_nome: null },
    { ...base, id: 1, status: 'em_andamento', mecanico_id: 7, mecanico_nome: 'Mecânico Demonstração' },
  ] }]]]);
  const ctx = contexto(fetchFn);
  const navegacoes = [];
  ctx.navegar = (h) => navegacoes.push(h);
  await telas.telaOrdens(ctx, new URLSearchParams('sem_mecanico=true'));

  assert.ok(fetchFn.chamadas[0].caminho.includes('sem_mecanico=true'), 'filtro enviado para a API');
  const linhas = [...ctx.tela.querySelectorAll('tbody tr')];
  assert.equal(linhas[0].querySelector('.selo-sem-mecanico')?.textContent, 'Sem mecânico', 'OS aberta sem mecânico é destacada');
  assert.equal(linhas[1].querySelector('.selo-sem-mecanico'), null, 'OS entregue sem mecânico não é destacada');
  assert.ok(linhas[2].textContent.includes('Mecânico Demonstração'));

  const caixa = ctx.tela.querySelector('#f-sem-mecanico');
  assert.equal(caixa.checked, true, 'caixa marcada quando o filtro está ativo');
  assert.ok(ctx.tela.querySelector('label[for="f-sem-mecanico"]'), 'caixa com rótulo');
  caixa.checked = false;
  ctx.tela.querySelector('#form-filtro').dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
  assert.equal(navegacoes.at(-1), '#/os', 'desmarcar remove o filtro');
  caixa.checked = true;
  ctx.tela.querySelector('#form-filtro').dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
  assert.equal(navegacoes.at(-1), '#/os?sem_mecanico=true');
});

test('mecânico não vê o filtro "sem mecânico"', async () => {
  const fetchFn = criarFetch([['GET', /^\/api\/os/, () => [200, { total: 0, itens: [] }]]]);
  const ctx = contexto(fetchFn, 'mecanico');
  await telas.telaOrdens(ctx, new URLSearchParams());
  assert.equal(ctx.tela.querySelector('#f-sem-mecanico'), null);
});

test('detalhe de OS sem mecânico avisa o balcão e leva o foco ao campo', async () => {
  const semMec = osExemplo('aberta', { mecanico: null });
  const fetchFn = criarFetch([
    ['GET', /^\/api\/os\/7$/, () => [200, semMec]],
    ['GET', /^\/api\/pecas/, () => [200, { total: 0, itens: [] }]],
    ['GET', /^\/api\/usuarios/, () => [200, [{ id: 3, nome: 'Mecânico Demonstração' }]]],
  ]);
  const ctx = contexto(fetchFn, 'atendente');
  await telas.telaDetalheOs(ctx, '7');
  const aviso = ctx.tela.querySelector('#aviso-sem-mecanico');
  assert.ok(aviso && /não aparece no app/.test(aviso.textContent));
  ctx.tela.querySelector('#btn-atribuir').click();
  assert.equal(doc.activeElement.id, 'd-mec', 'foco no campo "Mecânico responsável"');

  const comMec = criarFetch([
    ['GET', /^\/api\/os\/7$/, () => [200, osExemplo('aberta')]],
    ['GET', /^\/api\/pecas/, () => [200, { total: 0, itens: [] }]],
    ['GET', /^\/api\/usuarios/, () => [200, []]],
  ]);
  const ctx2 = contexto(comMec, 'atendente');
  await telas.telaDetalheOs(ctx2, '7');
  assert.equal(ctx2.tela.querySelector('#aviso-sem-mecanico'), null, 'sem aviso quando há mecânico');
});

test('abrir OS sem mecânico avisa que ela não aparece no app', async () => {
  const fetchFn = criarFetch([
    ['GET', /^\/api\/clientes/, () => [200, { total: 1, itens: [{ id: 1, nome: 'Cliente' }] }]],
    ['GET', /^\/api\/usuarios/, () => [200, [{ id: 3, nome: 'Mecânico Demonstração' }]]],
    ['GET', /^\/api\/veiculos/, () => [200, { total: 1, itens: [{ id: 5, placa: 'ABC1234', marca: 'Fiat', modelo: 'Uno', km: 1000 }] }]],
    ['POST', /^\/api\/os$/, () => [201, { id: 9, status: 'aberta' }]],
  ]);
  const ctx = contexto(fetchFn, 'atendente');
  await telas.telaNovaOs(ctx);
  const form = ctx.tela.querySelector('#form-os');
  assert.equal(form.querySelector('#os-mecanico').getAttribute('aria-describedby'), 'os-mecanico-dica');
  const cliente = form.querySelector('#os-cliente');
  cliente.value = '1';
  cliente.dispatchEvent(new dom.window.Event('change'));
  await aguardar(() => !form.querySelector('#os-veiculo').disabled);
  form.querySelector('#os-veiculo').value = '5';
  form.querySelector('#os-km').value = '1200';
  form.querySelector('#os-desc').value = 'Barulho no freio';
  form.dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
  await aguardar(() => ctx.avisos.length > 0);
  assert.match(ctx.avisos.at(-1).m, /OS 9 aberta sem mecânico/);
});

const JORNADA = { entrada: '08:00', saida_almoco: '11:30', volta_almoco: '13:30', saida: '17:00', tolerancia_minutos: 5 };

test('meu ponto: mostra a próxima marcação e registra com origem "painel"', async () => {
  const depois = {
    data: '2026-11-28', agora: '08:17', jornada: JORNADA, proxima: 'saida_almoco',
    marcacoes: [{ tipo: 'entrada', hora: '08:17', previsto: '08:00', diferenca_min: 17, situacao: 'atrasado', origem: 'painel' }],
  };
  const fetchFn = criarFetch([
    ['GET', /^\/api\/ponto\/hoje$/, () => [200, { data: '2026-11-28', agora: '08:16', jornada: JORNADA, proxima: 'entrada', marcacoes: [] }]],
    ['POST', /^\/api\/ponto$/, () => [200, depois]],
  ]);
  const ctx = contexto(fetchFn, 'atendente');
  await telas.telaMeuPonto(ctx);
  const botao = ctx.tela.querySelector('#btn-ponto');
  assert.equal(botao.textContent, 'Registrar entrada');
  assert.match(ctx.tela.textContent, /Jornada: 08:00–11:30 e 13:30–17:00/);
  assert.ok(ctx.tela.querySelector('label[for="mp-pin"]'), 'campo de PIN com rótulo');
  botao.click();
  assert.equal(ctx.tela.querySelector('#mp-pin').getAttribute('aria-invalid'), 'true', 'sem PIN não envia');
  assert.ok(!fetchFn.chamadas.some((c) => c.metodo === 'POST'));
  ctx.tela.querySelector('#mp-pin').value = '1234';
  ctx.tela.querySelector('#btn-ponto').click();
  await aguardar(() => ctx.avisos.length > 0);
  assert.deepEqual(fetchFn.chamadas.find((c) => c.metodo === 'POST').corpo, { tipo: 'entrada', origem: 'painel', pin: '1234' });
  assert.equal(ctx.avisos.at(-1).m, 'Entrada de Usuário registrada às 08:17 — 17 min de atraso.');
  assert.equal(ctx.tela.querySelector('#ponto-nome').textContent, 'Usuário', 'tela mostra de quem é o ponto');
  assert.equal(ctx.tela.querySelector('#btn-ponto').textContent, 'Registrar saída para almoço');
  assert.match(ctx.tela.querySelector('tbody').textContent, /08:17.*17 min de atraso/s);
});

test('meu ponto: saída pede confirmação e erro do servidor é mostrado', async () => {
  const fetchFn = criarFetch([
    ['GET', /^\/api\/ponto\/hoje$/, () => [200, { data: '2026-11-28', agora: '17:02', jornada: JORNADA, proxima: 'saida', marcacoes: [] }]],
    ['POST', /^\/api\/ponto$/, () => [400, { detail: 'A marcação "Saída" de hoje já foi registrada às 17:01.' }]],
  ]);
  const ctx = contexto(fetchFn, 'admin');
  await telas.telaMeuPonto(ctx);
  globalThis.confirm = () => false;
  ctx.tela.querySelector('#mp-pin').value = '1234';
  ctx.tela.querySelector('#btn-ponto').click();
  await new Promise((r) => setTimeout(r, 20));
  assert.ok(!fetchFn.chamadas.some((c) => c.metodo === 'POST'), 'sem confirmação não registra a saída');
  globalThis.confirm = () => true;
  ctx.tela.querySelector('#mp-pin').value = '1234';
  ctx.tela.querySelector('#btn-ponto').click();
  await aguardar(() => ctx.avisos.length > 0);
  assert.deepEqual(ctx.avisos.at(-1), { m: 'A marcação "Saída" de hoje já foi registrada às 17:01.', erro: true });
  delete globalThis.confirm;
});

test('meu ponto: PIN incorreto e PIN bloqueado aparecem junto do campo', async () => {
  let resposta = [400, { title: 'PIN de ponto', detail: 'PIN incorreto. Restam 2 tentativa(s) antes do bloqueio.', errors: { pin: ['PIN incorreto. Restam 2 tentativa(s) antes do bloqueio.'] } }];
  const fetchFn = criarFetch([
    ['GET', /^\/api\/ponto\/hoje$/, () => [200, { data: '2026-11-28', agora: '08:01', jornada: JORNADA, proxima: 'entrada', marcacoes: [] }]],
    ['POST', /^\/api\/ponto$/, () => resposta],
  ]);
  const ctx = contexto(fetchFn, 'atendente');
  await telas.telaMeuPonto(ctx);
  ctx.tela.querySelector('#mp-pin').value = '4321';
  ctx.tela.querySelector('#btn-ponto').click();
  await aguardar(() => ctx.tela.querySelector('#erro-mp-pin'));
  assert.equal(ctx.tela.querySelector('#erro-mp-pin').textContent, 'PIN incorreto. Restam 2 tentativa(s) antes do bloqueio.');
  assert.equal(ctx.tela.querySelector('#mp-pin').value, '', 'PIN digitado é apagado');

  resposta = [429, { title: 'PIN bloqueado', detail: 'PIN bloqueado por excesso de tentativas até 08:16. Para liberar antes, peça ao administrador um PIN novo.' }];
  ctx.tela.querySelector('#mp-pin').value = '4321';
  ctx.tela.querySelector('#btn-ponto').click();
  await aguardar(() => /bloqueado/.test(ctx.tela.querySelector('#erro-mp-pin')?.textContent ?? ''));
  assert.equal(ctx.avisos.at(-1).erro, true);
});

test('funcionários: lista com situação do PIN, cadastro com PIN e edição sem trocar a senha', async () => {
  const fetchFn = criarFetch([
    ['GET', /^\/api\/usuarios/, () => [200, [
      { id: 1, nome: 'Administrador', email: 'admin@oficina.local', perfil: 'admin', ativo: true, tem_pin: true, pin_bloqueado_ate: null },
      { id: 3, nome: PAYLOAD_XSS, email: 'mecanico@oficina.local', perfil: 'mecanico', ativo: true, tem_pin: true, pin_bloqueado_ate: '2026-11-28T11:16:00Z' },
      { id: 4, nome: 'José Inativo', email: 'jose@oficina.local', perfil: 'mecanico', ativo: false, tem_pin: false, pin_bloqueado_ate: null },
    ]]],
    ['POST', /^\/api\/usuarios$/, () => [201, { id: 9 }]],
    ['PUT', /^\/api\/usuarios\/3$/, () => [204, null]],
  ]);
  const ctx = contexto(fetchFn, 'admin');
  await telas.telaFuncionarios(ctx);
  semXss(ctx.tela);
  const linhas = [...ctx.tela.querySelectorAll('tbody tr')];
  assert.match(linhas[0].textContent, /Cadastrado/);
  assert.match(linhas[1].textContent, /Bloqueado até 08:16/);
  assert.match(linhas[2].textContent, /Inativo.*Sem PIN/s);

  // Cadastro
  ctx.tela.querySelector('#btn-novo').click();
  const form = ctx.tela.querySelector('#form-funcionario');
  assert.equal(ctx.tela.querySelector('#fu-pin').type, 'password');
  form.querySelector('#fu-nome').value = 'João da Silva';
  form.querySelector('#fu-email').value = 'joao@oficina.local';
  form.querySelector('#fu-perfil').value = 'mecanico';
  form.querySelector('#fu-senha').value = 'senhaforte2026';
  form.querySelector('#fu-pin').value = '4821';
  form.dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
  await aguardar(() => fetchFn.chamadas.some((c) => c.metodo === 'POST'));
  assert.deepEqual(fetchFn.chamadas.find((c) => c.metodo === 'POST').corpo,
    { nome: 'João da Silva', nome_social: null, email: 'joao@oficina.local', perfil: 'mecanico', senha: 'senhaforte2026', pin: '4821', ativo: true });
  await aguardar(() => ctx.avisos.length > 0);
  assert.equal(ctx.avisos.at(-1).m, 'Cadastro de João da Silva criado.');

  // Edição: senha e PIN em branco mantêm os atuais (vão como null)
  ctx.tela.querySelector('button[data-acao="editar"][data-id="3"]').click();
  const f2 = ctx.tela.querySelector('#form-funcionario');
  assert.equal(f2.querySelector('#fu-email').value, 'mecanico@oficina.local');
  assert.equal(ctx.tela.querySelector('#fu-senha-obrig').hidden, true, 'senha opcional na edição');
  f2.querySelector('#fu-pin').value = '7392';
  f2.dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
  await aguardar(() => fetchFn.chamadas.some((c) => c.metodo === 'PUT'));
  const put = fetchFn.chamadas.find((c) => c.metodo === 'PUT').corpo;
  assert.equal(put.senha, null, 'senha em branco não é alterada');
  assert.equal(put.pin, '7392', 'PIN novo (também desbloqueia)');
  assert.equal(put.ativo, true);
});

test('controle de ponto: destaca atrasos, escapa nomes e envia ajuste e jornada', async () => {
  const rel = {
    de: '2026-11-01', ate: '2026-11-28', jornada: JORNADA,
    resumo: [{ usuario_id: 3, nome: PAYLOAD_XSS, perfil: 'mecanico', dias: 2, dias_com_atraso: 1, minutos_atraso: 17, dias_saida_antecipada: 1, minutos_trabalhados: 778, dias_incompletos: 0 }],
    dias: [
      { usuario_id: 3, nome: PAYLOAD_XSS, data: '2026-11-27', entrada: '08:17', saida_almoco: '11:30', volta_almoco: '13:34', saida: '16:50',
        atraso_entrada_min: 17, atraso_volta_almoco_min: 0, saida_antecipada_min: 10, atrasado: true, minutos_trabalhados: 389, completo: true, tipos_ajustados: ['entrada'] },
      { usuario_id: 3, nome: PAYLOAD_XSS, data: '2026-11-26', entrada: '07:58', saida_almoco: '11:31', volta_almoco: '13:29', saida: '17:03',
        atraso_entrada_min: 0, atraso_volta_almoco_min: 0, saida_antecipada_min: 0, atrasado: false, minutos_trabalhados: 389, completo: true, tipos_ajustados: [] },
    ],
  };
  const fetchFn = criarFetch([
    ['GET', /^\/api\/ponto\/relatorio/, () => [200, rel]],
    ['GET', /^\/api\/usuarios/, () => [200, [{ id: 3, nome: 'Mecânico Demonstração' }]]],
    ['POST', /^\/api\/ponto\/ajustes$/, () => [201, { id: 50 }]],
    ['PUT', /^\/api\/ponto\/jornada$/, () => [200, JORNADA]],
  ]);
  const ctx = contexto(fetchFn, 'admin');
  await telas.telaControlePonto(ctx, new URLSearchParams('de=2026-11-01&ate=2026-11-28&somente_irregulares=true'));

  semXss(ctx.tela);
  assert.ok(fetchFn.chamadas[0].caminho.includes('somente_irregulares=true'));
  const [atrasado, normal] = ctx.tela.querySelectorAll('section:nth-of-type(2) tbody tr');
  assert.equal(atrasado.className, 'linha-atraso');
  assert.match(atrasado.textContent, /08:17\s*\+17 min de atraso\s*\(ajuste\)/);
  assert.match(atrasado.textContent, /16:50\s*−10 min antes do horário/);
  assert.match(atrasado.textContent, /Atraso na entrada \(17 min\); Saída antecipada \(10 min\)/);
  assert.match(atrasado.textContent, /6h29/);
  assert.match(normal.textContent, /Regular/);
  assert.match(ctx.tela.querySelector('section tbody').textContent, /0h17/, 'resumo com total de atraso');

  const ajuste = ctx.tela.querySelector('#form-ajuste');
  ajuste.querySelector('#aj-usuario').value = '3';
  ajuste.querySelector('#aj-data').value = '2026-11-27';
  ajuste.querySelector('#aj-tipo').value = 'volta_almoco';
  ajuste.querySelector('#aj-hora').value = '13:34';
  ajuste.querySelector('#aj-just').value = 'Esqueceu de bater na volta';
  ajuste.dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
  await aguardar(() => fetchFn.chamadas.some((c) => c.metodo === 'POST'));
  assert.deepEqual(fetchFn.chamadas.find((c) => c.metodo === 'POST').corpo,
    { usuario_id: 3, data: '2026-11-27', tipo: 'volta_almoco', hora: '13:34', justificativa: 'Esqueceu de bater na volta' });

  await aguardar(() => ctx.tela.querySelector('#form-jornada'));
  const jornada = ctx.tela.querySelector('#form-jornada');
  assert.equal(jornada.querySelector('#jo-volta-almoco').value, '13:30');
  jornada.querySelector('#jo-volta-almoco').value = '12:30';
  jornada.dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
  await aguardar(() => fetchFn.chamadas.some((c) => c.metodo === 'PUT'));
  assert.deepEqual(fetchFn.chamadas.find((c) => c.metodo === 'PUT').corpo,
    { entrada: '08:00', saida_almoco: '11:30', volta_almoco: '12:30', saida: '17:00', tolerancia_minutos: 5 });
});

test('aplicação: login, rota inicial e bloqueio de telas do balcão para o mecânico', async () => {
  dom.window.localStorage.clear();
  dom.window.location.hash = '';
  const fetchFn = criarFetch([
    ['POST', /^\/api\/auth\/login$/, () => [200, { token: 'tok', usuario: { id: 3, nome: 'Mecânico', email: 'mecanico@oficina.local', perfil: 'mecanico' } }]],
    ['GET', /^\/api\/painel$/, () => [200, { minhas_os: { em_andamento: 2 } }]],
  ]);
  iniciar({ doc, janela: dom.window, fetchFn });

  assert.equal(doc.getElementById('tela-login').hidden, false);
  doc.getElementById('login-email').value = 'mecanico@oficina.local';
  doc.getElementById('login-senha').value = 'senhaforte123';
  doc.getElementById('form-login').dispatchEvent(new dom.window.Event('submit', { cancelable: true }));

  await aguardar(() => doc.getElementById('titulo-tela')?.textContent === 'Meu painel');
  assert.equal(doc.getElementById('tela-login').hidden, true);
  assert.equal(doc.getElementById('sessao-usuario').textContent, 'Boas-vindas, Mecânico (mecanico)', 'saudação neutra');
  assert.equal(dom.window.localStorage.getItem('token'), 'tok');
  assert.equal(doc.activeElement, doc.getElementById('titulo-tela'), 'foco vai para o título da tela');
  assert.equal(doc.querySelector('li[data-perfis] a[data-rota="clientes"]').closest('li').hidden, true);

  dom.window.location.hash = '#/clientes';
  await aguardar(() => dom.window.location.hash === '#/painel');
  assert.ok(!fetchFn.chamadas.some((c) => c.caminho.startsWith('/api/clientes')), 'mecânico não chega a consultar clientes');

  assert.equal(doc.querySelector('a[data-rota="ponto"]').closest('li').hidden, false, 'todos veem "Meu ponto"');
  assert.equal(doc.querySelector('a[data-rota="controle-ponto"]').closest('li').hidden, true, 'só o admin vê "Controle de ponto"');
  assert.equal(doc.querySelector('a[data-rota="funcionarios"]').closest('li').hidden, true, 'só o admin vê "Equipe"');
  dom.window.location.hash = '#/controle-ponto';
  await aguardar(() => dom.window.location.hash === '#/painel');
  assert.ok(!fetchFn.chamadas.some((c) => c.caminho.startsWith('/api/ponto/relatorio')), 'não-admin não chega a consultar o relatório');

  doc.getElementById('btn-sair').click();
  assert.equal(dom.window.localStorage.getItem('token'), null);
  assert.equal(doc.getElementById('tela-login').hidden, false);
});
