import { test } from 'node:test';
import assert from 'node:assert/strict';
import { criarDom, criarFetch, aguardar, PAYLOAD_XSS } from './ambiente.js';

const dom = criarDom();
const doc = dom.window.document;
const { iniciarApp } = await import('../js/app.js');
const { criarApi, CHAVE_TOKEN } = await import('../js/api.js');
const { criarArmazenamento } = await import('../js/util.js');

const mecanico = { id: 3, nome: 'Mecânico', email: 'mecanico@oficina.local', perfil: 'mecanico' };

function osDetalhe(status = 'em_andamento') {
  return {
    id: 1, status, descricao_problema: PAYLOAD_XSS, diagnostico: null, aberta_em: '2026-11-26T12:00:00Z',
    cliente: { nome: PAYLOAD_XSS }, veiculo: { placa: 'BRA2E19', marca: 'VW', modelo: 'Gol' },
    pecas: [], servicos: [], pagamentos: [],
  };
}

function rotasPadrao(estado) {
  return [
    ['POST', /^\/api\/auth\/login$/, () => [200, { token: 'mtok', usuario: mecanico }]],
    ['GET', /^\/api\/os\?/, () => [200, { total: 1, itens: [{ id: 1, status: estado.status, placa: 'BRA2E19', marca: 'VW', modelo: 'Gol', cliente_nome: PAYLOAD_XSS, descricao_problema: PAYLOAD_XSS }] }]],
    ['GET', /^\/api\/os\/1$/, () => [200, osDetalhe(estado.status)]],
    ['GET', /^\/api\/pecas/, () => [200, { total: 1, itens: [{ id: 5, codigo: 'FILT', nome: 'Filtro', estoque: 10 }] }]],
    ['POST', /^\/api\/sync$/, (req) => {
      for (const op of req.corpo.operacoes) if (op.tipo === 'status') estado.status = op.status;
      return [200, { resultados: req.corpo.operacoes.map((o) => ({ id: o.id, sucesso: true, definitivo: true, duplicada: false })) }];
    }],
  ];
}

test('lista se atualiza sozinha, avisa a OS nova e não tira o foco do mecânico', async () => {
  dom.window.localStorage.clear();
  dom.window.location.hash = '';
  const item = (id, placa) => ({ id, status: 'em_andamento', placa, marca: 'VW', modelo: 'Gol', cliente_nome: 'Cliente', descricao_problema: 'Revisão' });
  const itens = [item(1, 'BRA2E19')];
  const fetchFn = criarFetch([
    ['POST', /^\/api\/auth\/login$/, () => [200, { token: 'mtok', usuario: mecanico }]],
    ['GET', /^\/api\/os\?/, () => [200, { total: itens.length, itens }]],
  ]);
  const app = iniciarApp({ doc, janela: dom.window, fetchFn, intervaloMs: 40 });
  try {
    doc.getElementById('m-email').value = 'mecanico@oficina.local';
    doc.getElementById('m-senha').value = 'senhaforte123';
    doc.getElementById('form-login').dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
    await aguardar(() => doc.getElementById('btn-atualizar'));
    const tela = doc.getElementById('tela');
    assert.equal(tela.querySelectorAll('.item-os').length, 1);
    assert.match(tela.textContent, /Atualizada às \d{2}:\d{2}/);

    // O mecânico está com o foco no botão "Atualizar" quando o balcão atribui uma OS nova.
    doc.getElementById('btn-atualizar').focus();
    itens.unshift(item(9, 'ABC1235'));
    await aguardar(() => tela.querySelectorAll('.item-os').length === 2);
    assert.equal(doc.activeElement?.id, 'btn-atualizar', 'a atualização automática mantém o foco');
    assert.match(doc.getElementById('alerta').textContent, /Nova OS atribuída a você: OS 9 \(ABC1235\)/);
    assert.equal(tela.querySelector('#os-link-9 .novo')?.textContent, 'Nova', 'OS nova marcada na lista');
    await aguardar(() => /Nova OS atribuída/.test(doc.getElementById('anuncio').textContent));

    // Nas atualizações seguintes ela deixa de ser "nova".
    await aguardar(() => !tela.querySelector('.novo'));

    // Botão "Atualizar" funciona e é anunciado.
    doc.getElementById('btn-atualizar').click();
    await aguardar(() => doc.getElementById('anuncio').textContent === 'Lista atualizada.');

    // Na tela de detalhe a atualização automática não redesenha a página.
    const chamadasAntes = fetchFn.chamadas.filter((c) => c.caminho.startsWith('/api/os?')).length;
    dom.window.location.hash = '#/os/9';
    await new Promise((r) => setTimeout(r, 200));
    const chamadasDepois = fetchFn.chamadas.filter((c) => c.caminho.startsWith('/api/os?')).length;
    assert.ok(chamadasDepois - chamadasAntes <= 1, 'sem recarregar a lista enquanto o detalhe está aberto');
  } finally {
    app.parar();
    dom.window.location.hash = '';
  }
});

test('bater ponto: aba, próxima marcação, horário do servidor, confirmação da saída e modo sem conexão', async () => {
  dom.window.localStorage.clear();
  dom.window.location.hash = '';
  const jornada = { entrada: '08:00', saida_almoco: '11:30', volta_almoco: '13:30', saida: '17:00', tolerancia_minutos: 5 };
  const marcacoes = [];
  const proximas = ['entrada', 'saida_almoco', 'volta_almoco', 'saida', null];
  const horas = { entrada: ['08:17', 17, 'atrasado'], saida_almoco: ['11:31', 1, 'no_horario'], volta_almoco: ['13:30', 0, 'no_horario'], saida: ['17:00', 0, 'no_horario'] };
  const hoje = () => ({ data: '2026-11-28', agora: '08:17', jornada, marcacoes: [...marcacoes], proxima: proximas[marcacoes.length] });
  const fetchFn = criarFetch([
    ['POST', /^\/api\/auth\/login$/, () => [200, { token: 'mtok', usuario: mecanico }]],
    ['GET', /^\/api\/os\?/, () => [200, { total: 0, itens: [] }]],
    ['GET', /^\/api\/ponto\/hoje$/, () => [200, hoje()]],
    ['POST', /^\/api\/ponto$/, (req) => {
      if (req.corpo.pin !== '1234') {
        const msg = 'PIN incorreto. Restam 4 tentativa(s) antes do bloqueio.';
        return [400, { title: 'PIN de ponto', detail: msg, errors: { pin: [msg] } }];
      }
      const [hora, diferenca_min, situacao] = horas[req.corpo.tipo];
      marcacoes.push({ tipo: req.corpo.tipo, hora, previsto: jornada[req.corpo.tipo], diferenca_min, situacao, origem: 'app' });
      return [200, hoje()];
    }],
  ]);
  const app = iniciarApp({ doc, janela: dom.window, fetchFn });
  try {
    doc.getElementById('m-email').value = 'mecanico@oficina.local';
    doc.getElementById('m-senha').value = 'senhaforte123';
    doc.getElementById('form-login').dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
    await aguardar(() => !doc.getElementById('abas').hidden);

    dom.window.location.hash = '#/ponto';
    await aguardar(() => doc.getElementById('btn-ponto'));
    assert.equal(doc.querySelector('a[data-aba="ponto"]').getAttribute('aria-current'), 'page');
    assert.equal(doc.getElementById('btn-ponto').textContent, 'Registrar entrada');
    assert.match(doc.getElementById('tela').textContent, /Jornada 08:00–11:30 e 13:30–17:00/);

    const baterComPin = (pin) => {
      doc.getElementById('m-pin').value = pin;
      doc.getElementById('btn-ponto').click();
    };
    assert.ok(doc.querySelector('label[for="m-pin"]'), 'campo de PIN com rótulo');
    assert.equal(doc.getElementById('m-pin').type, 'password', 'PIN não aparece na tela');

    // PIN em formato inválido: nem chega ao servidor.
    baterComPin('12');
    assert.match(doc.getElementById('m-pin-erro').textContent, /4 a 6 números/);
    assert.equal(doc.getElementById('m-pin').getAttribute('aria-invalid'), 'true');
    assert.ok(!fetchFn.chamadas.some((c) => c.caminho === '/api/ponto'), 'PIN curto não é enviado');

    // PIN errado: mensagem do servidor junto do campo, sem registrar.
    baterComPin('9999');
    await aguardar(() => /PIN incorreto/.test(doc.getElementById('m-pin-erro').textContent));
    assert.equal(marcacoes.length, 0);
    assert.equal(doc.getElementById('m-pin').value, '', 'campo de PIN é limpo após erro');
    assert.equal(doc.activeElement?.id, 'm-pin', 'foco volta ao PIN');

    baterComPin('1234');
    await aguardar(() => doc.getElementById('btn-ponto')?.textContent === 'Registrar saída para almoço');
    assert.deepEqual(fetchFn.chamadas.filter((c) => c.metodo === 'POST' && c.caminho === '/api/ponto').at(-1).corpo,
      { tipo: 'entrada', origem: 'app', pin: '1234' });
    assert.equal(doc.getElementById('alerta').textContent, 'Entrada de Mecânico registrada às 08:17 — 17 min de atraso.');
    assert.equal(doc.getElementById('ponto-nome').textContent, 'Mecânico', 'tela mostra de quem é o ponto');
    assert.match(doc.getElementById('tela').textContent, /Registrada às 08:17.*17 min de atraso/s);

    baterComPin('1234');
    await aguardar(() => doc.getElementById('btn-ponto')?.dataset.tipo === 'volta_almoco');
    baterComPin('1234');
    await aguardar(() => doc.getElementById('btn-ponto')?.dataset.tipo === 'saida');

    // A saída encerra o dia: pede confirmação.
    dom.window.confirm = () => false;
    baterComPin('1234');
    await new Promise((r) => setTimeout(r, 30));
    assert.equal(marcacoes.length, 3, 'sem confirmação a saída não é registrada');
    dom.window.confirm = () => true;
    baterComPin('1234');
    await aguardar(() => /Jornada de hoje encerrada/.test(doc.getElementById('tela').textContent));
    assert.equal(doc.getElementById('btn-ponto'), null);

    // "Não sou eu" leva à troca de usuário (celular compartilhado).
    dom.window.confirm = () => true;
    doc.getElementById('btn-nao-sou-eu').click();
    await aguardar(() => doc.getElementById('form-login'));
    assert.equal(dom.window.localStorage.getItem('mtoken'), null, '"Não sou eu" encerra a sessão');
    doc.getElementById('m-email').value = 'mecanico@oficina.local';
    doc.getElementById('m-senha').value = 'senhaforte123';
    doc.getElementById('form-login').dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
    await aguardar(() => /Jornada de hoje encerrada/.test(doc.getElementById('tela').textContent));

    // Sem internet não há botão: o horário tem de ser o do servidor.
    dom.definirConexao(false);
    dom.window.location.hash = '#/';
    await aguardar(() => doc.querySelector('a[data-aba="lista"]').getAttribute('aria-current') === 'page');
    dom.window.location.hash = '#/ponto';
    await aguardar(() => /O ponto precisa de internet/.test(doc.getElementById('tela').textContent));
    assert.equal(doc.getElementById('btn-ponto'), null);
  } finally {
    dom.definirConexao(true);
    delete dom.window.confirm;
    app.parar();
    dom.window.location.hash = '';
  }
});

test('o app usa a chave "mtoken" e rejeita login de quem não é mecânico', async () => {
  dom.window.localStorage.clear();
  dom.window.localStorage.setItem('token', 'token-do-painel');
  const armazenamento = criarArmazenamento(dom.window.localStorage);
  const fetchAtendente = criarFetch([['POST', /login/, () => [200, { token: 'x', usuario: { id: 2, perfil: 'atendente' } }]]]);
  const api = criarApi({ armazenamento, fetchFn: fetchAtendente });
  await assert.rejects(api.login('atendente@oficina.local', 'senhaforte123'), /exclusivo para a equipe de mecânica/);
  assert.equal(dom.window.localStorage.getItem(CHAVE_TOKEN), null);

  const api2 = criarApi({ armazenamento, fetchFn: criarFetch([['POST', /login/, () => [200, { token: 'mtok', usuario: mecanico }]]]) });
  await api2.login('mecanico@oficina.local', 'senhaforte123');
  assert.equal(CHAVE_TOKEN, 'mtoken');
  assert.equal(dom.window.localStorage.getItem('mtoken'), 'mtok');
  assert.equal(dom.window.localStorage.getItem('token'), 'token-do-painel', 'token do painel intocado');

  api2.sair();
  assert.equal(dom.window.localStorage.getItem('mtoken'), null);
  assert.equal(dom.window.localStorage.getItem('token'), 'token-do-painel', 'sair do app não derruba o painel');
});

test('fluxo completo: login, lista escapada, alteração offline e sincronização ao voltar a rede', async () => {
  dom.window.localStorage.clear();
  dom.window.location.hash = '';
  const estado = { status: 'em_andamento' };
  const fetchFn = criarFetch(rotasPadrao(estado));
  let n = 0;
  const app = iniciarApp({ doc, janela: dom.window, fetchFn, gerarId: () => `id-${++n}` });

  // Login
  doc.getElementById('m-email').value = 'mecanico@oficina.local';
  doc.getElementById('m-senha').value = 'senhaforte123';
  doc.getElementById('form-login').dispatchEvent(new dom.window.Event('submit', { cancelable: true }));
  await aguardar(() => doc.querySelector('h1')?.textContent === 'Minhas ordens de serviço');

  // XSS: conteúdo malicioso aparece só como texto
  const tela = doc.getElementById('tela');
  assert.equal(tela.querySelectorAll('img, script').length, 0);
  assert.ok(tela.textContent.includes(PAYLOAD_XSS));
  assert.equal(globalThis.__xss, undefined);

  // Abre a OS (fica em cache) e cai a conexão
  dom.window.location.hash = '#/os/1';
  await aguardar(() => doc.querySelector('h1')?.textContent.startsWith('OS 1'));
  const botoes = [...tela.querySelectorAll('button[data-status]')].map((b) => b.dataset.status);
  assert.deepEqual(botoes, ['aguardando_peca', 'concluida'], 'mecânico não vê "cancelada"');

  fetchFn.semRede(true);
  dom.definirConexao(false);
  await aguardar(() => doc.getElementById('conexao').textContent === 'Sem conexão');

  tela.querySelector('button[data-status="concluida"]').click();
  await aguardar(() => doc.getElementById('pendentes').textContent.startsWith('1 alteração'));
  await aguardar(() => tela.querySelector('.selo')?.textContent === 'Concluída');
  assert.ok(tela.textContent.includes('Cópia salva no aparelho'), 'tela mostra dados do cache offline');
  assert.equal(JSON.parse(dom.window.localStorage.getItem('mfila')).length, 1);

  // Volta a rede: sincroniza sozinho
  fetchFn.semRede(false);
  dom.definirConexao(true);
  await aguardar(() => doc.getElementById('pendentes').textContent === 'Tudo sincronizado.');
  const sync = fetchFn.chamadas.filter((c) => c.caminho === '/api/sync');
  assert.equal(sync.length, 1);
  assert.deepEqual(Object.keys(sync[0].corpo.operacoes[0]).sort(), ['criado_em', 'id', 'os_id', 'status', 'tipo']);
  assert.equal(sync[0].headers.Authorization, 'Bearer mtok');
  assert.equal(estado.status, 'concluida');

  // Sair limpa token e caches locais
  doc.getElementById('btn-sair').click();
  assert.equal(dom.window.localStorage.getItem('mtoken'), null);
  assert.ok(!Object.keys(dom.window.localStorage).some((k) => k.startsWith('mcache_')), 'cache local apagado');
  app.parar();
});
