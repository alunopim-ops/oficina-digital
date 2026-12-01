// =============================================================================
// Preferências de acessibilidade: alto contraste e tamanho da fonte.
// Aplicadas como atributos em <html> (data-contraste, data-fonte) e lidas pelo CSS.
// A escolha fica salva no navegador; se o armazenamento falhar, vale só na sessão.
// =============================================================================
import { armazenamento } from './util.js';

export const NIVEIS_FONTE = [87.5, 100, 112.5, 125, 150]; // % do tamanho base
const PADRAO_FONTE = 1;

export function aplicarPreferencias(doc = document) {
  const raiz = doc.documentElement;
  const contraste = armazenamento.ler('pref_contraste') === 'alto';
  const nivel = Number.parseInt(armazenamento.ler('pref_fonte') ?? '', 10);
  raiz.dataset.contraste = contraste ? 'alto' : 'normal';
  raiz.dataset.fonte = String(Number.isInteger(nivel) && nivel >= 0 && nivel < NIVEIS_FONTE.length ? nivel : PADRAO_FONTE);
  atualizarControles(doc);
}

export function alternarContraste(doc = document) {
  const raiz = doc.documentElement;
  const alto = raiz.dataset.contraste !== 'alto';
  raiz.dataset.contraste = alto ? 'alto' : 'normal';
  armazenamento.gravar('pref_contraste', alto ? 'alto' : 'normal');
  atualizarControles(doc);
  return alto;
}

/** passo: +1 aumenta, -1 diminui, 0 volta ao padrão. Retorna o percentual aplicado. */
export function ajustarFonte(passo, doc = document) {
  const raiz = doc.documentElement;
  const atual = Number.parseInt(raiz.dataset.fonte ?? String(PADRAO_FONTE), 10);
  const novo = passo === 0 ? PADRAO_FONTE : Math.min(NIVEIS_FONTE.length - 1, Math.max(0, atual + passo));
  raiz.dataset.fonte = String(novo);
  armazenamento.gravar('pref_fonte', String(novo));
  atualizarControles(doc);
  return NIVEIS_FONTE[novo];
}

function atualizarControles(doc) {
  const raiz = doc.documentElement;
  const botao = doc.getElementById('btn-contraste');
  if (botao) botao.setAttribute('aria-pressed', String(raiz.dataset.contraste === 'alto'));
  const nivel = Number.parseInt(raiz.dataset.fonte, 10);
  const menor = doc.getElementById('btn-fonte-menor');
  const maior = doc.getElementById('btn-fonte-maior');
  if (menor) menor.disabled = nivel <= 0;
  if (maior) maior.disabled = nivel >= NIVEIS_FONTE.length - 1;
}

export function ligarControles(doc = document, anunciar = () => {}) {
  doc.getElementById('btn-contraste')?.addEventListener('click', () => {
    anunciar(alternarContraste(doc) ? 'Alto contraste ativado.' : 'Alto contraste desativado.');
  });
  doc.getElementById('btn-fonte-maior')?.addEventListener('click', () => anunciar(`Fonte em ${ajustarFonte(+1, doc)}%.`));
  doc.getElementById('btn-fonte-menor')?.addEventListener('click', () => anunciar(`Fonte em ${ajustarFonte(-1, doc)}%.`));
  doc.getElementById('btn-fonte-padrao')?.addEventListener('click', () => anunciar(`Fonte em ${ajustarFonte(0, doc)}%.`));
}
