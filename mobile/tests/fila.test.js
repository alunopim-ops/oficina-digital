import { test } from 'node:test';
import assert from 'node:assert/strict';
import { memoria } from './ambiente.js';
import { criarFila, gerarUuid, CHAVE_FILA, CHAVE_REJEITADAS, TAMANHO_LOTE } from '../js/fila.js';
import { webcrypto } from 'node:crypto';

const UUID_V4 = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/;

test('gerarUuid funciona sem crypto.randomUUID (página aberta por http://IP da rede)', () => {
  const semRandomUUID = { getRandomValues: (a) => webcrypto.getRandomValues(a) };
  const ids = new Set(Array.from({ length: 500 }, () => gerarUuid(semRandomUUID)));
  assert.equal(ids.size, 500, 'ids únicos');
  for (const id of ids) assert.match(id, UUID_V4);
  assert.match(gerarUuid(webcrypto), UUID_V4, 'com randomUUID disponível também gera v4');
});

test('fila criada sem gerarId usa o gerador seguro em contexto inseguro', () => {
  const original = globalThis.crypto;
  Object.defineProperty(globalThis, 'crypto', { configurable: true, value: { getRandomValues: (a) => webcrypto.getRandomValues(a) } });
  try {
    const fila = criarFila({ armazenamento: memoria(), api: {}, usuarioAtual: () => 3 });
    assert.match(fila.adicionar({ tipo: 'status', os_id: 1, status: 'concluida' }).dados.id, UUID_V4);
  } finally {
    Object.defineProperty(globalThis, 'crypto', { configurable: true, value: original });
  }
});
import { ErroApi } from '../js/api.js';

function preparar({ responder, usuario = 3 } = {}) {
  const armazenamento = memoria();
  const enviados = [];
  let n = 0;
  const api = {
    post: async (caminho, corpo) => {
      enviados.push({ caminho, corpo });
      return responder ? responder(corpo) : { resultados: corpo.operacoes.map((o) => ({ id: o.id, sucesso: true, definitivo: true })) };
    },
  };
  let atual = usuario;
  const fila = criarFila({
    armazenamento, api,
    usuarioAtual: () => atual,
    gerarId: () => `00000000-0000-4000-8000-${String(++n).padStart(12, '0')}`,
    agora: () => new Date('2026-11-26T12:00:00Z'),
  });
  return { armazenamento, fila, enviados, trocarUsuario: (u) => { atual = u; } };
}

test('adicionar guarda a operação com UUID, dono e data, no armazenamento "mfila"', () => {
  const { fila, armazenamento } = preparar();
  const op = fila.adicionar({ tipo: 'status', os_id: 10, status: 'em_andamento', descricao: 'Status' });
  assert.equal(op.dados.id, '00000000-0000-4000-8000-000000000001');
  assert.equal(op.dados.criado_em, '2026-11-26T12:00:00.000Z');
  assert.equal(op.dono, 3);
  assert.equal(armazenamento.lerJson(CHAVE_FILA, []).length, 1);
  assert.equal(fila.pendentes(), 1);
});

test('sincronizar envia só os campos aceitos pela API e esvazia a fila', async () => {
  const { fila, enviados } = preparar();
  fila.adicionar({ tipo: 'peca', os_id: 10, peca_id: 5, quantidade: 2, descricao: '2× Filtro' });
  const r = await fila.sincronizar();

  assert.equal(enviados.length, 1);
  assert.equal(enviados[0].caminho, '/api/sync');
  assert.deepEqual(enviados[0].corpo.operacoes[0], {
    id: '00000000-0000-4000-8000-000000000001', tipo: 'peca', os_id: 10, peca_id: 5, quantidade: 2,
    criado_em: '2026-11-26T12:00:00.000Z',
  });
  assert.equal(r.aplicadas, 1);
  assert.equal(fila.pendentes(), 0);
});

test('sem rede: nada se perde e a ordem é mantida', async () => {
  const { fila } = preparar({ responder: () => { throw new ErroApi(0, 'Sem conexão.', true); } });
  fila.adicionar({ tipo: 'status', os_id: 1, status: 'em_andamento' });
  fila.adicionar({ tipo: 'status', os_id: 1, status: 'concluida' });
  const r = await fila.sincronizar();
  assert.equal(r.offline, true);
  assert.deepEqual(fila.listar().map((o) => o.dados.status), ['em_andamento', 'concluida']);
});

test('erro 5xx mantém a fila', async () => {
  const { fila } = preparar({ responder: () => { throw new ErroApi(503, 'Banco indisponível'); } });
  fila.adicionar({ tipo: 'diagnostico', os_id: 1, diagnostico: 'x' });
  const r = await fila.sincronizar();
  assert.equal(r.offline, false);
  assert.equal(r.pendentes, 1);
});

test('rejeição definitiva sai da fila e fica registrada para o mecânico', async () => {
  const { fila, armazenamento } = preparar({
    responder: (corpo) => ({ resultados: [{ id: corpo.operacoes[0].id, sucesso: false, definitivo: true, mensagem: 'Estoque insuficiente' }] }),
  });
  fila.adicionar({ tipo: 'peca', os_id: 4, peca_id: 9, quantidade: 50, descricao: '50× Vela' });
  const r = await fila.sincronizar();
  assert.equal(fila.pendentes(), 0);
  assert.deepEqual(r.rejeitadas, [{ id: '00000000-0000-4000-8000-000000000001', descricao: '50× Vela', os_id: 4, mensagem: 'Estoque insuficiente' }]);
  assert.equal(armazenamento.lerJson(CHAVE_REJEITADAS, []).length, 1);
});

test('resultado não definitivo permanece na fila para reenvio (mesmo id = idempotente)', async () => {
  const { fila, enviados } = preparar({
    responder: (corpo) => ({ resultados: [
      { id: corpo.operacoes[0].id, sucesso: true, definitivo: true },
      { id: corpo.operacoes[1].id, sucesso: false, definitivo: false, mensagem: 'Falha temporária' },
    ] }),
  });
  fila.adicionar({ tipo: 'status', os_id: 1, status: 'em_andamento' });
  fila.adicionar({ tipo: 'status', os_id: 1, status: 'concluida' });
  await fila.sincronizar();
  assert.deepEqual(fila.listar().map((o) => o.dados.id), ['00000000-0000-4000-8000-000000000002']);
  assert.equal(enviados.length, 1, 'não insiste em loop no mesmo ciclo');
});

test(`lotes de no máximo ${TAMANHO_LOTE} operações`, async () => {
  const { fila, enviados } = preparar();
  for (let i = 0; i < 120; i++) fila.adicionar({ tipo: 'diagnostico', os_id: 1, diagnostico: `d${i}` });
  const r = await fila.sincronizar();
  assert.deepEqual(enviados.map((e) => e.corpo.operacoes.length), [50, 50, 20]);
  assert.equal(r.aplicadas, 120);
});

test('chamadas simultâneas de sincronizar compartilham um único envio', async () => {
  const { fila, enviados } = preparar();
  fila.adicionar({ tipo: 'status', os_id: 1, status: 'em_andamento' });
  const [a, b] = await Promise.all([fila.sincronizar(), fila.sincronizar()]);
  assert.equal(enviados.length, 1);
  assert.equal(a, b);
});

test('operação criada durante o envio não é perdida', async () => {
  let filaRef;
  const { fila } = preparar({
    responder: (corpo) => {
      if (corpo.operacoes.length === 1 && corpo.operacoes[0].status === 'em_andamento') {
        filaRef.adicionar({ tipo: 'status', os_id: 1, status: 'concluida' });
      }
      return { resultados: corpo.operacoes.map((o) => ({ id: o.id, sucesso: true, definitivo: true })) };
    },
  });
  filaRef = fila;
  fila.adicionar({ tipo: 'status', os_id: 1, status: 'em_andamento' });
  const r = await fila.sincronizar();
  assert.equal(r.aplicadas, 2, 'a operação nova é enviada no lote seguinte');
  assert.equal(fila.pendentes(), 0);
});

test('operações de outro mecânico no mesmo aparelho não são enviadas com o token errado', async () => {
  const { fila, enviados, trocarUsuario, armazenamento } = preparar();
  fila.adicionar({ tipo: 'status', os_id: 1, status: 'em_andamento' }); // dono 3
  trocarUsuario(8);
  assert.equal(fila.pendentes(), 0);
  await fila.sincronizar();
  assert.equal(enviados.length, 0);
  assert.equal(armazenamento.lerJson(CHAVE_FILA, []).length, 1, 'a operação do outro mecânico continua guardada');
  trocarUsuario(3);
  await fila.sincronizar();
  assert.equal(enviados.length, 1);
});

test('falha ao gravar no aparelho é informada', () => {
  const { fila, armazenamento } = preparar();
  armazenamento.gravarJson = () => false;
  assert.throws(() => fila.adicionar({ tipo: 'status', os_id: 1, status: 'concluida' }), /Não foi possível salvar/);
});
