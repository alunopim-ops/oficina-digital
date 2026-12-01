// =============================================================================
// Utilitários do painel. Regra de ouro contra XSS: todo dado vindo da API ou do
// usuário que entra em innerHTML passa por esc().
// =============================================================================

const ENTIDADES = { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;', '`': '&#96;', '=': '&#61;' };

/** Escapa texto para uso seguro em HTML (conteúdo e atributos entre aspas). */
export function esc(valor) {
  if (valor === null || valor === undefined) return '';
  return String(valor).replace(/[&<>"'`=]/g, (c) => ENTIDADES[c]);
}

const moedaFmt = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' });
const numeroFmt = new Intl.NumberFormat('pt-BR');

export function moeda(valor) {
  const n = Number(valor);
  return Number.isFinite(n) ? moedaFmt.format(n) : '—';
}

export function numero(valor) {
  const n = Number(valor);
  return Number.isFinite(n) ? numeroFmt.format(n) : '—';
}

/** Data/hora ISO → "26/11/2026 14:30" (horário de Brasília). */
export function dataHora(iso) {
  if (!iso) return '—';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return '—';
  return d.toLocaleString('pt-BR', { timeZone: 'America/Sao_Paulo', dateStyle: 'short', timeStyle: 'short' });
}

/** Data ISO (AAAA-MM-DD) → "26/11/2026" sem conversão de fuso. */
export function data(iso) {
  if (!iso) return '—';
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(String(iso));
  return m ? `${m[3]}/${m[2]}/${m[1]}` : '—';
}

/** Hoje (Brasília) em AAAA-MM-DD, para campos type="date". */
export function hojeIso(agora = new Date()) {
  const partes = new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Sao_Paulo', year: 'numeric', month: '2-digit', day: '2-digit' })
    .format(agora);
  return partes; // en-CA já formata como AAAA-MM-DD
}

export function formatarDocumento(doc) {
  const d = String(doc ?? '');
  if (/^\d{11}$/.test(d)) return d.replace(/^(\d{3})(\d{3})(\d{3})(\d{2})$/, '$1.$2.$3-$4');
  if (/^[A-Z0-9]{12}\d{2}$/.test(d)) return d.replace(/^(.{2})(.{3})(.{3})(.{4})(.{2})$/, '$1.$2.$3/$4-$5');
  return d;
}

export function formatarTelefone(tel) {
  const t = String(tel ?? '');
  if (/^\d{11}$/.test(t)) return t.replace(/^(\d{2})(\d{5})(\d{4})$/, '($1) $2-$3');
  if (/^\d{10}$/.test(t)) return t.replace(/^(\d{2})(\d{4})(\d{4})$/, '($1) $2-$3');
  return t;
}

export const ROTULOS_STATUS = Object.freeze({
  aberta: 'Aberta',
  em_andamento: 'Em andamento',
  aguardando_peca: 'Aguardando peça',
  concluida: 'Concluída',
  entregue: 'Entregue',
  cancelada: 'Cancelada',
});

// Mesma máquina de estados do banco (fn_transicao_status_valida).
export const TRANSICOES = Object.freeze({
  aberta: ['em_andamento', 'cancelada'],
  em_andamento: ['aguardando_peca', 'concluida', 'cancelada'],
  aguardando_peca: ['em_andamento', 'cancelada'],
  concluida: ['entregue', 'em_andamento'],
  entregue: [],
  cancelada: [],
});

export const ROTULOS_FORMA = Object.freeze({
  dinheiro: 'Dinheiro', pix: 'Pix', debito: 'Cartão de débito', credito: 'Cartão de crédito', boleto: 'Boleto',
});

export function rotuloStatus(s) { return ROTULOS_STATUS[s] ?? s; }

// Marcações de ponto, na ordem do dia (mesma de fn_ordem_tipo_ponto no banco).
export const ORDEM_PONTO = Object.freeze(['entrada', 'saida_almoco', 'volta_almoco', 'saida']);
export const ROTULOS_PONTO = Object.freeze({
  entrada: 'Entrada',
  saida_almoco: 'Saída para almoço',
  volta_almoco: 'Volta do almoço',
  saida: 'Saída',
});

/** Minutos → "6h29" (ou "—" quando não há valor). */
export function horasMinutos(minutos) {
  const n = Number(minutos);
  if (!Number.isFinite(n) || n <= 0) return n === 0 ? '0h00' : '—';
  return `${Math.floor(n / 60)}h${String(Math.round(n % 60)).padStart(2, '0')}`;
}

export function seloStatus(s) {
  return `<span class="selo selo-${esc(s)}">${esc(rotuloStatus(s))}</span>`;
}

/**
 * Lê um formulário para objeto. Atributo data-tipo: "inteiro", "decimal",
 * "booleano" (checkbox). Campos vazios viram null.
 */
/**
 * Nome exibido de uma pessoa (cliente ou usuário): o nome social, se houver.
 * O nome civil só aparece no formulário de cadastro.
 */
export function nomeExibicao(p) {
  return p?.nome_exibicao || p?.nome_social || p?.nome || '';
}

export function lerFormulario(form) {
  const obj = {};
  for (const el of form.elements) {
    if (!el.name || el.disabled) continue;
    const tipo = el.dataset.tipo;
    if (el.type === 'checkbox') { obj[el.name] = el.checked; continue; }
    const bruto = el.value.trim();
    if (bruto === '') { obj[el.name] = null; continue; }
    if (tipo === 'inteiro') obj[el.name] = Number.parseInt(bruto, 10);
    // Campos decimais usam type="number" (valor sempre com ponto); a vírgula é aceita por segurança.
    else if (tipo === 'decimal') obj[el.name] = Number.parseFloat(bruto.replace(',', '.'));
    else obj[el.name] = bruto;
  }
  return obj;
}

/** Limpa e mostra erros por campo (ProblemDetails.errors), com aria-invalid e aria-describedby. */
export function mostrarErros(form, erros) {
  for (const el of form.querySelectorAll('[aria-invalid="true"]')) el.removeAttribute('aria-invalid');
  for (const p of form.querySelectorAll('.erro-campo')) p.remove();
  if (!erros) return null;
  let primeiro = null;
  for (const [campo, mensagens] of Object.entries(erros)) {
    const el = form.elements.namedItem(campo);
    if (!el || !el.id) continue;
    const id = `erro-${el.id}`;
    el.setAttribute('aria-invalid', 'true');
    el.setAttribute('aria-describedby', id);
    const p = form.ownerDocument.createElement('p');
    p.className = 'erro-campo';
    p.id = id;
    p.textContent = [].concat(mensagens).join(' ');
    el.insertAdjacentElement('afterend', p);
    primeiro ??= el;
  }
  primeiro?.focus();
  return primeiro;
}

export function debounce(fn, ms = 300) {
  let t;
  return (...args) => { clearTimeout(t); t = setTimeout(() => fn(...args), ms); };
}

/** Armazenamento tolerante a falhas (modo privado, cota, bloqueio). */
export const armazenamento = {
  ler(chave, padrao = null) {
    try { const v = globalThis.localStorage?.getItem(chave); return v ?? padrao; } catch { return padrao; }
  },
  gravar(chave, valor) {
    try { globalThis.localStorage?.setItem(chave, valor); return true; } catch { return false; }
  },
  remover(chave) {
    try { globalThis.localStorage?.removeItem(chave); } catch { /* ignora */ }
  },
};
