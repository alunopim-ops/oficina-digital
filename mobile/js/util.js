// Utilitários do app do mecânico. Toda saída em innerHTML passa por esc().

const ENTIDADES = { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;', '`': '&#96;', '=': '&#61;' };

export function esc(valor) {
  if (valor === null || valor === undefined) return '';
  return String(valor).replace(/[&<>"'`=]/g, (c) => ENTIDADES[c]);
}

export const ROTULOS_STATUS = Object.freeze({
  aberta: 'Aberta',
  em_andamento: 'Em andamento',
  aguardando_peca: 'Aguardando peça',
  concluida: 'Concluída',
  entregue: 'Entregue',
  cancelada: 'Cancelada',
});

const TRANSICOES = Object.freeze({
  aberta: ['em_andamento', 'cancelada'],
  em_andamento: ['aguardando_peca', 'concluida', 'cancelada'],
  aguardando_peca: ['em_andamento', 'cancelada'],
  concluida: ['entregue', 'em_andamento'],
  entregue: [],
  cancelada: [],
});

/** Status que o mecânico pode definir (o resto é do balcão). */
export const PERMITIDOS_MECANICO = Object.freeze(['em_andamento', 'aguardando_peca', 'concluida']);

export function proximosStatusMecanico(status) {
  return (TRANSICOES[status] ?? []).filter((s) => PERMITIDOS_MECANICO.includes(s));
}

export function rotuloStatus(s) { return ROTULOS_STATUS[s] ?? s; }

// Marcações de ponto, na ordem do dia (mesma de fn_ordem_tipo_ponto no banco).
export const ORDEM_PONTO = Object.freeze(['entrada', 'saida_almoco', 'volta_almoco', 'saida']);
export const ROTULOS_PONTO = Object.freeze({
  entrada: 'Entrada',
  saida_almoco: 'Saída para almoço',
  volta_almoco: 'Volta do almoço',
  saida: 'Saída',
});

/** Texto da situação de uma marcação (atraso / saída antecipada / no horário). */
export function situacaoPonto(m) {
  if (!m) return '';
  if (m.situacao === 'atrasado') return `${m.diferenca_min} min de atraso`;
  if (m.situacao === 'antecipado') return `${-m.diferenca_min} min antes do horário`;
  return 'No horário';
}

export function dataHora(iso) {
  if (!iso) return '—';
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? '—'
    : d.toLocaleString('pt-BR', { timeZone: 'America/Sao_Paulo', dateStyle: 'short', timeStyle: 'short' });
}

/** Acesso ao armazenamento local que nunca lança exceção. */
export function criarArmazenamento(base = globalThis.localStorage) {
  return {
    lerJson(chave, padrao) {
      try { const v = base?.getItem(chave); return v === null || v === undefined ? padrao : JSON.parse(v); } catch { return padrao; }
    },
    gravarJson(chave, valor) {
      try { base?.setItem(chave, JSON.stringify(valor)); return true; } catch { return false; }
    },
    ler(chave) { try { return base?.getItem(chave) ?? null; } catch { return null; } },
    gravar(chave, valor) { try { base?.setItem(chave, valor); return true; } catch { return false; } },
    remover(chave) { try { base?.removeItem(chave); } catch { /* ignora */ } },
    chaves() {
      try { return Array.from({ length: base?.length ?? 0 }, (_, i) => base.key(i)); } catch { return []; }
    },
  };
}
