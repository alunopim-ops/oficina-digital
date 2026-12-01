// =============================================================================
// Fila offline do app do mecânico.
// Cada ação (status, diagnóstico, peça) vira uma operação com UUID gerado no
// aparelho e é guardada em "mfila". A sincronização envia o lote para
// POST /api/sync, que é idempotente pelo id: reenviar não duplica nada.
//  * resultado definitivo (aplicado ou rejeitado por regra) → sai da fila;
//  * rejeitado → vai para "mrejeitadas" para o mecânico ver o motivo;
//  * sem rede, 5xx ou resultado não definitivo → continua na fila, na mesma ordem.
// =============================================================================

export const CHAVE_FILA = 'mfila';
export const CHAVE_REJEITADAS = 'mrejeitadas';
export const TAMANHO_LOTE = 50;

/**
 * UUID v4. crypto.randomUUID() só existe em contexto seguro (HTTPS ou localhost);
 * aberto por http://IP-da-rede, o navegador não o oferece. Nesse caso o UUID é
 * montado com crypto.getRandomValues(), que funciona em qualquer contexto.
 */
export function gerarUuid(c = globalThis.crypto) {
  if (typeof c?.randomUUID === 'function') {
    try { return c.randomUUID(); } catch { /* segue para a alternativa */ }
  }
  const b = c.getRandomValues(new Uint8Array(16));
  b[6] = (b[6] & 0x0f) | 0x40; // versão 4
  b[8] = (b[8] & 0x3f) | 0x80; // variante RFC 4122
  const h = Array.from(b, (x) => x.toString(16).padStart(2, '0')).join('');
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
}

// Campos aceitos pelo servidor (a API rejeita campos desconhecidos).
const CAMPOS_SERVIDOR = ['id', 'tipo', 'os_id', 'status', 'diagnostico', 'peca_id', 'quantidade', 'criado_em'];

export function criarFila({
  armazenamento, api, usuarioAtual = () => null,
  gerarId = () => gerarUuid(), agora = () => new Date(),
}) {
  let emAndamento = null;

  const todas = () => armazenamento.lerJson(CHAVE_FILA, []);
  const salvar = (ops) => armazenamento.gravarJson(CHAVE_FILA, ops);
  // Cada operação pertence ao mecânico que a criou e só é enviada com o token dele.
  const listar = () => todas().filter((op) => op.dono === usuarioAtual());

  /**
   * Enfileira uma operação. "descricao" é só para exibir no aparelho e não é enviada.
   * Retorna a operação criada.
   */
  function adicionar({ tipo, os_id, status, diagnostico, peca_id, quantidade, descricao }) {
    const op = {
      dados: Object.fromEntries(Object.entries({
        id: gerarId(), tipo, os_id, status, diagnostico, peca_id, quantidade, criado_em: agora().toISOString(),
      }).filter(([, v]) => v !== undefined && v !== null)),
      descricao: descricao ?? tipo,
      dono: usuarioAtual(),
    };
    const ops = todas();
    ops.push(op);
    if (!salvar(ops)) throw new Error('Não foi possível salvar a operação no aparelho (armazenamento cheio ou bloqueado).');
    return op;
  }

  function paraServidor(op) {
    return Object.fromEntries(CAMPOS_SERVIDOR.filter((c) => op.dados[c] !== undefined).map((c) => [c, op.dados[c]]));
  }

  async function enviarLotes() {
    const resumo = { aplicadas: 0, rejeitadas: [], pendentes: 0, offline: false };

    for (;;) {
      const fila = listar();
      if (fila.length === 0) break;
      const lote = fila.slice(0, TAMANHO_LOTE);

      let resposta;
      try {
        resposta = await api.post('/api/sync', { operacoes: lote.map(paraServidor) });
      } catch (e) {
        resumo.offline = Boolean(e?.semConexao);
        resumo.erro = e?.message;
        break; // mantém tudo na fila
      }

      const porId = new Map((resposta?.resultados ?? []).map((r) => [r.id, r]));
      const concluidas = new Set();
      for (const op of lote) {
        const r = porId.get(op.dados.id);
        if (!r || !r.definitivo) continue;
        concluidas.add(op.dados.id);
        if (r.sucesso) resumo.aplicadas++;
        else resumo.rejeitadas.push({ id: op.dados.id, descricao: op.descricao, os_id: op.dados.os_id, mensagem: r.mensagem });
      }

      // Relê a fila: operações adicionadas durante o envio (e as de outros usuários) são preservadas.
      salvar(todas().filter((op) => !concluidas.has(op.dados.id)));
      if (concluidas.size < lote.length) break; // algo ficou pendente: tenta no próximo ciclo
    }

    if (resumo.rejeitadas.length) {
      const anteriores = armazenamento.lerJson(CHAVE_REJEITADAS, []);
      armazenamento.gravarJson(CHAVE_REJEITADAS, [...anteriores, ...resumo.rejeitadas].slice(-50));
    }
    resumo.pendentes = listar().length;
    return resumo;
  }

  /** Sincroniza; chamadas simultâneas compartilham o mesmo envio. */
  function sincronizar() {
    emAndamento ??= enviarLotes().finally(() => { emAndamento = null; });
    return emAndamento;
  }

  return {
    listar,
    adicionar,
    sincronizar,
    pendentes: () => listar().length,
    rejeitadas: () => armazenamento.lerJson(CHAVE_REJEITADAS, []),
    limparRejeitadas: () => armazenamento.remover(CHAVE_REJEITADAS),
    pendentesDaOs: (osId) => listar().filter((op) => op.dados.os_id === osId),
  };
}
