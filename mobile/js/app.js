// =============================================================================
// App do mecânico (PWA). Telas: login, minhas OS e detalhe da OS.
// Toda alteração entra na fila offline e é sincronizada assim que houver rede.
// Dados guardados no aparelho (mínimo necessário): lista e detalhe das OS do
// próprio mecânico e o catálogo de peças; tudo é apagado ao sair.
// =============================================================================
import { criarApi } from './api.js';
import { criarFila } from './fila.js';
import {
  esc, rotuloStatus, proximosStatusMecanico, dataHora, criarArmazenamento, ORDEM_PONTO, ROTULOS_PONTO, situacaoPonto,
} from './util.js';

const PREFIXO_CACHE = 'mcache_';
const STATUS_ATIVOS = 'aberta,em_andamento,aguardando_peca,concluida';

export function iniciarApp({ doc = document, janela = window, fetchFn, gerarId, intervaloMs = 60_000 } = {}) {
  const $ = (id) => doc.getElementById(id);
  const armaz = criarArmazenamento(janela.localStorage);
  const tela = $('tela');
  let temporizador = null;
  let rotaAtual = 'login';        // 'login' | 'lista' | 'detalhe'
  let idsConhecidos = null;       // OS já mostradas, para avisar quando surgir uma nova

  const api = criarApi({
    armazenamento: armaz,
    fetchFn,
    aoNaoAutorizado: () => {
      api.sair(); // a fila não é apagada: volta a ser enviada quando o mesmo mecânico entrar
      telaLogin('Sessão expirada. Entre novamente; as alterações pendentes continuam guardadas.');
    },
  });
  const fila = criarFila({ armazenamento: armaz, api, usuarioAtual: () => api.usuario()?.id ?? null, gerarId });

  const online = () => janela.navigator.onLine !== false;

  function anunciar(msg) {
    $('anuncio').textContent = '';
    janela.setTimeout(() => { $('anuncio').textContent = msg; }, 30);
  }

  function alertar(msg, ok = false) {
    const el = $('alerta');
    el.textContent = msg;
    el.classList.toggle('ok', ok);
    el.hidden = false;
    janela.clearTimeout(temporizador);
    temporizador = janela.setTimeout(() => { el.hidden = true; }, 7000);
  }

  function atualizarBarra() {
    const conexao = $('conexao');
    conexao.textContent = online() ? 'Online' : 'Sem conexão';
    conexao.classList.toggle('offline', !online());
    const n = fila.pendentes();
    $('pendentes').textContent = n === 0
      ? 'Tudo sincronizado.'
      : `${n} alteração(ões) aguardando sincronização.`;
    $('btn-sincronizar').disabled = n === 0 || !online();
  }

  const cache = {
    ler: (nome, padrao) => armaz.lerJson(PREFIXO_CACHE + nome, padrao),
    gravar: (nome, valor) => armaz.gravarJson(PREFIXO_CACHE + nome, valor),
    limpar: () => armaz.chaves().filter((k) => k?.startsWith(PREFIXO_CACHE)).forEach((k) => armaz.remover(k)),
  };

  /** Busca da API; sem rede, usa a última cópia guardada no aparelho. */
  async function obter(caminho, nomeCache, padrao) {
    try {
      const dados = await api.get(caminho);
      cache.gravar(nomeCache, dados);
      return { dados, doCache: false };
    } catch (e) {
      if (!e.semConexao) throw e;
      return { dados: cache.ler(nomeCache, padrao), doCache: true };
    }
  }

  /** Reflete na tela as alterações ainda não sincronizadas. */
  function aplicarPendentes(os) {
    if (!os) return os;
    const copia = { ...os, pecas_pendentes: [] };
    for (const op of fila.pendentesDaOs(os.id)) {
      if (op.dados.tipo === 'status') copia.status = op.dados.status;
      if (op.dados.tipo === 'diagnostico') copia.diagnostico = op.dados.diagnostico;
      if (op.dados.tipo === 'peca') copia.pecas_pendentes.push(op);
    }
    return copia;
  }

  /**
   * Troca o conteúdo da tela. Numa navegação, o foco vai para o título. Numa
   * atualização automática (manterFoco), o foco fica onde estava: o mecânico não
   * perde o lugar nem o leitor de tela recomeça a ler a página.
   */
  function mostrarTela(html, { manterFoco = false } = {}) {
    const idFoco = manterFoco && tela.contains(doc.activeElement) ? doc.activeElement.id : null;
    tela.innerHTML = html;
    const h1 = tela.querySelector('h1');
    if (h1) { h1.setAttribute('tabindex', '-1'); doc.title = `${h1.textContent} — Mecânico`; }
    if (manterFoco) {
      if (idFoco) doc.getElementById(idFoco)?.focus();
      return;
    }
    h1?.focus();
  }

  // ---------------------------------------------------------------------------
  function marcarAba() {
    const abas = $('abas');
    abas.hidden = rotaAtual === 'login';
    for (const a of abas.querySelectorAll('a[data-aba]')) {
      const atual = a.dataset.aba === rotaAtual || (a.dataset.aba === 'lista' && rotaAtual === 'detalhe');
      if (atual) a.setAttribute('aria-current', 'page'); else a.removeAttribute('aria-current');
    }
  }

  function telaLogin(mensagem = '') {
    rotaAtual = 'login';
    idsConhecidos = null;
    marcarAba();
    $('sincronia').hidden = true;
    mostrarTela(`
      <h1>Entrar</h1>
      <form id="form-login" novalidate>
        <div class="campo"><label for="m-email">E-mail</label><input id="m-email" name="email" type="email" autocomplete="username" required></div>
        <div class="campo"><label for="m-senha">Senha</label><input id="m-senha" name="senha" type="password" autocomplete="current-password" required></div>
        <button type="submit" class="botao">Entrar</button>
        <p id="login-erro" class="erro" role="alert">${esc(mensagem)}</p>
      </form>`);
    const form = $('form-login');
    form.addEventListener('submit', async (ev) => {
      ev.preventDefault();
      $('login-erro').textContent = '';
      try {
        await api.login(form.elements.namedItem('email').value.trim(), form.elements.namedItem('senha').value);
        entrar();
      } catch (e) {
        $('login-erro').textContent = e.semConexao ? 'Sem conexão: o primeiro acesso precisa de internet.' : e.message;
      }
    });
  }

  /**
   * Lista "Minhas OS". automatico = atualização em segundo plano (a cada
   * intervaloMs, ao voltar para o app ou pelo botão "Atualizar"): mantém o foco e
   * avisa quando surgem OS novas atribuídas ao mecânico.
   */
  async function telaLista({ automatico = false, manual = false } = {}) {
    const { dados, doCache } = await obter(`/api/os?status=${STATUS_ATIVOS}&tamanho=100`, 'os_lista', { itens: [] });
    if (automatico && rotaAtual !== 'lista') return; // o usuário saiu da lista enquanto carregava
    const itens = (dados?.itens ?? []).map(aplicarPendentes);
    const anteriores = idsConhecidos;
    idsConhecidos = new Set(itens.map((o) => o.id));
    const novas = anteriores ? itens.filter((o) => !anteriores.has(o.id)) : [];
    const hora = new Date().toLocaleTimeString('pt-BR', { timeZone: 'America/Sao_Paulo', hour: '2-digit', minute: '2-digit' });

    // nome do login = nome de exibição (nome social, se houver); o nome civil não vem para o app.
    const nome = api.usuario()?.nome ?? '';
    mostrarTela(`
      <h1>Minhas ordens de serviço</h1>
      ${nome ? `<p class="saudacao" id="saudacao">Boas-vindas, ${esc(nome)}!</p>` : ''}
      <p class="atualizacao"><span class="suave">${doCache ? 'Cópia salva no aparelho (sem conexão).' : `Atualizada às ${esc(hora)}.`}</span>
        <button type="button" class="botao pequeno secundario" id="btn-atualizar">Atualizar</button></p>
      ${itens.length === 0 ? '<p>Nenhuma OS atribuída a você no momento.</p>' : `<ul class="lista">
        ${itens.map((o) => `<li class="item-os"><a id="os-link-${esc(o.id)}" href="#/os/${esc(o.id)}">
          ${novas.some((n) => n.id === o.id) ? '<span class="novo">Nova</span> ' : ''}
          <span class="placa">${esc(o.placa)}</span> — ${esc(o.marca)} ${esc(o.modelo)}<br>
          <span class="selo">${esc(rotuloStatus(o.status))}</span> OS ${esc(o.id)} · ${esc(o.cliente_nome)}<br>
          <span class="suave">${esc(o.descricao_problema)}</span>
          ${fila.pendentesDaOs(o.id).length ? '<br><span class="pendente">Alterações aguardando sincronização</span>' : ''}
        </a></li>`).join('')}
      </ul>`}`, { manterFoco: automatico });

    $('btn-atualizar').addEventListener('click', () => atualizarLista({ manual: true }));

    if (novas.length) {
      const msg = novas.length === 1
        ? `Nova OS atribuída a você: OS ${novas[0].id} (${novas[0].placa}).`
        : `${novas.length} novas OS atribuídas a você.`;
      anunciar(msg);
      alertar(msg, true);
    } else if (manual) {
      anunciar(doCache ? 'Sem conexão: mostrando a cópia salva.' : 'Lista atualizada.');
    }
  }

  // ---------------------------------------------------------------------------
  // Bater ponto. Exige internet: o horário registrado é o do servidor, não o do
  // celular (por isso não entra na fila offline).
  // ---------------------------------------------------------------------------
  async function telaPonto(hojeJaCarregado = null) {
    if (!online()) {
      mostrarTela(`<h1>Bater ponto</h1>
        <p class="erro">Sem conexão. O ponto precisa de internet: o horário registrado é o do servidor, não o do celular.</p>`);
      return;
    }
    const hoje = hojeJaCarregado ?? await api.get('/api/ponto/hoje');
    if (rotaAtual !== 'ponto') return;
    const j = hoje.jornada ?? {};
    const porTipo = Object.fromEntries((hoje.marcacoes ?? []).map((m) => [m.tipo, m]));
    const [ano, mes, dia] = String(hoje.data ?? '').split('-');

    const itens = ORDEM_PONTO.map((tipo) => {
      const m = porTipo[tipo];
      const rotulo = ROTULOS_PONTO[tipo];
      if (!m) {
        return `<li class="marcacao"><strong>${esc(rotulo)}</strong><br>
          <span class="suave">Prevista ${esc(j[tipo])} · não registrada</span></li>`;
      }
      const classe = m.situacao === 'no_horario' ? 'ok' : 'atraso';
      return `<li class="marcacao"><strong>${esc(rotulo)}</strong><br>
        Registrada às <strong>${esc(m.hora)}</strong> <span class="suave">(prevista ${esc(m.previsto)})</span><br>
        <span class="selo selo-${classe}">${esc(situacaoPonto(m))}</span>
        ${m.origem === 'ajuste' ? '<span class="suave">· incluída pelo administrador</span>' : ''}</li>`;
    }).join('');

    const nome = api.usuario()?.nome ?? '';
    mostrarTela(`
      <h1>Bater ponto</h1>
      <p class="quem">Ponto de <strong id="ponto-nome">${esc(nome)}</strong>
        <button type="button" class="botao pequeno secundario" id="btn-nao-sou-eu">Não sou eu</button></p>
      <p>${esc(`${dia}/${mes}/${ano}`)} · Jornada ${esc(j.entrada)}–${esc(j.saida_almoco)} e ${esc(j.volta_almoco)}–${esc(j.saida)}
         <span class="suave">(tolerância de ${esc(j.tolerancia_minutos)} min)</span></p>
      ${hoje.proxima
        ? `<form id="form-ponto" novalidate>
             <div class="campo"><label for="m-pin">Seu PIN de ponto</label>
               <input id="m-pin" name="pin" type="password" inputmode="numeric" autocomplete="off" maxlength="6"
                      required aria-describedby="m-pin-erro"></div>
             <p id="m-pin-erro" class="erro" role="alert"></p>
             <button type="submit" class="botao grande" id="btn-ponto" data-tipo="${esc(hoje.proxima)}">Registrar ${esc(ROTULOS_PONTO[hoje.proxima].toLowerCase())}</button>
           </form>
           <p class="suave">Vale o horário do servidor no momento do toque (agora: ${esc(hoje.agora)}).</p>`
        : '<p class="concluido">Jornada de hoje encerrada. Até amanhã!</p>'}
      <h2>Marcações de hoje</h2>
      <ol class="marcacoes">${itens}</ol>`);

    // Celular compartilhado: quem não é a pessoa logada sai e entra com o próprio usuário.
    $('btn-nao-sou-eu').addEventListener('click', () => $('btn-sair').click());

    const form = $('form-ponto');
    form?.addEventListener('submit', async (ev) => {
      ev.preventDefault();
      const botao = $('btn-ponto');
      const campoPin = $('m-pin');
      const erroPin = $('m-pin-erro');
      const tipo = botao.dataset.tipo;
      const pin = campoPin.value.trim();
      const marcarErroPin = (msg) => {
        erroPin.textContent = msg;
        campoPin.setAttribute('aria-invalid', 'true');
        campoPin.value = '';
        campoPin.focus();
      };

      if (!/^\d{4,6}$/.test(pin)) { marcarErroPin('Digite o seu PIN de ponto (4 a 6 números).'); return; }
      if (tipo === 'saida' && !janela.confirm?.('Registrar a saída e encerrar a jornada de hoje?')) return;
      erroPin.textContent = '';
      campoPin.removeAttribute('aria-invalid');
      botao.disabled = true;
      try {
        const novo = await api.post('/api/ponto', { tipo, origem: 'app', pin });
        const m = (novo.marcacoes ?? []).find((x) => x.tipo === tipo);
        const msg = `${ROTULOS_PONTO[tipo]} de ${nome} registrada às ${m?.hora ?? '?'}${m && m.situacao !== 'no_horario' ? ` — ${situacaoPonto(m)}` : ''}.`;
        await telaPonto(novo);
        alertar(msg, true);
        anunciar(msg);
      } catch (e) {
        botao.disabled = false;
        if (e.campos?.pin) { marcarErroPin(e.campos.pin.join(' ')); return; }          // PIN incorreto / sem PIN
        if (e.status === 429) { marcarErroPin(e.message); return; }                     // PIN bloqueado
        alertar(e.semConexao ? 'Sem conexão: o ponto NÃO foi registrado. Tente de novo.' : e.message);
        if (e.status !== 401) await telaPonto().catch(() => {});
      }
    });
  }

  let atualizando = false;
  /** Sincroniza a fila e, se o mecânico está na lista, recarrega-a sem tirar o foco. */
  async function atualizarLista({ manual = false } = {}) {
    if (atualizando || !api.token()) return;
    if (!manual && (!online() || doc.visibilityState === 'hidden')) return;
    atualizando = true;
    try {
      await sincronizar();
      if (rotaAtual === 'lista' && api.token()) await telaLista({ automatico: true, manual });
    } catch {
      // Falha pontual (rede caiu no meio): tenta de novo no próximo ciclo.
    } finally {
      atualizando = false;
    }
  }

  async function telaDetalhe(id) {
    const [{ dados: bruto, doCache }, { dados: pecas }] = await Promise.all([
      obter(`/api/os/${encodeURIComponent(id)}`, `os_${id}`, null),
      obter('/api/pecas?tamanho=100', 'pecas', { itens: [] }),
    ]);
    if (!bruto) {
      mostrarTela('<h1>OS indisponível</h1><p>Esta OS ainda não foi aberta neste aparelho e não há conexão.</p><p><a href="#/">Voltar</a></p>');
      return;
    }
    const os = aplicarPendentes(bruto);
    const encerrada = ['entregue', 'cancelada'].includes(os.status);
    const editavel = ['aberta', 'em_andamento', 'aguardando_peca'].includes(os.status);
    const proximos = proximosStatusMecanico(os.status);

    mostrarTela(`
      <p><a href="#/">← Minhas OS</a></p>
      <h1>OS ${esc(os.id)} — ${esc(os.veiculo?.placa)}</h1>
      ${doCache ? '<p class="suave">Cópia salva no aparelho (sem conexão).</p>' : ''}
      <p><span class="selo">${esc(rotuloStatus(os.status))}</span></p>
      <p>${esc(os.veiculo?.marca)} ${esc(os.veiculo?.modelo)} · ${esc(os.cliente?.nome)}</p>
      <p><strong>Problema:</strong> ${esc(os.descricao_problema)}</p>
      <p class="suave">Aberta em ${esc(dataHora(os.aberta_em))}</p>

      ${proximos.length ? `<h2>Alterar status</h2><div class="botoes" role="group" aria-label="Alterar status">
        ${proximos.map((s) => `<button type="button" class="botao" data-status="${esc(s)}">${esc(rotuloStatus(s))}</button>`).join('')}
      </div>` : ''}

      <h2>Diagnóstico</h2>
      <form id="form-diag" novalidate>
        <div class="campo"><label for="m-diag">Diagnóstico técnico</label>
          <textarea id="m-diag" name="diagnostico" maxlength="4000"${encerrada ? ' disabled' : ''}>${esc(os.diagnostico ?? '')}</textarea></div>
        ${encerrada ? '' : '<button type="submit" class="botao">Salvar diagnóstico</button>'}
      </form>

      <h2>Peças</h2>
      <ul>
        ${(os.pecas ?? []).map((p) => `<li>${esc(p.quantidade)}× ${esc(p.nome)}</li>`).join('')}
        ${os.pecas_pendentes.map((op) => `<li class="pendente">${esc(op.descricao)} (aguardando sincronização)</li>`).join('')}
      </ul>
      ${editavel ? `<form id="form-peca" novalidate>
        <div class="campo"><label for="m-peca">Peça</label>
          <select id="m-peca" name="peca_id" required><option value="">Selecione…</option>
            ${(pecas?.itens ?? []).map((p) => `<option value="${esc(p.id)}">${esc(p.codigo)} — ${esc(p.nome)} (estoque: ${esc(p.estoque)})</option>`).join('')}
          </select></div>
        <div class="campo"><label for="m-qtd">Quantidade</label><input id="m-qtd" name="quantidade" type="number" min="1" max="100" value="1" inputmode="numeric" required></div>
        <button type="submit" class="botao">Lançar peça</button>
      </form>` : ''}`);

    const registrar = async (operacao, mensagem) => {
      try {
        fila.adicionar({ ...operacao, os_id: os.id });
      } catch (e) {
        alertar(e.message);
        return;
      }
      anunciar(online() ? `${mensagem} Sincronizando…` : `${mensagem} Será enviado quando houver conexão.`);
      atualizarBarra();
      await sincronizar();
      await telaDetalhe(id);
    };

    tela.querySelectorAll('button[data-status]').forEach((b) => b.addEventListener('click', () =>
      registrar({ tipo: 'status', status: b.dataset.status, descricao: `Status: ${rotuloStatus(b.dataset.status)}` },
        `Status alterado para ${rotuloStatus(b.dataset.status)}.`)));

    $('form-diag')?.addEventListener('submit', (ev) => {
      ev.preventDefault();
      const texto = ev.target.elements.namedItem('diagnostico').value.trim();
      if (!texto) { alertar('Escreva o diagnóstico antes de salvar.'); return; }
      registrar({ tipo: 'diagnostico', diagnostico: texto, descricao: 'Diagnóstico' }, 'Diagnóstico salvo.');
    });

    $('form-peca')?.addEventListener('submit', (ev) => {
      ev.preventDefault();
      const f = ev.target.elements;
      const pecaId = Number.parseInt(f.namedItem('peca_id').value, 10);
      const quantidade = Number.parseInt(f.namedItem('quantidade').value, 10);
      if (!pecaId || !(quantidade >= 1 && quantidade <= 100)) { alertar('Escolha a peça e uma quantidade entre 1 e 100.'); return; }
      const nome = f.namedItem('peca_id').selectedOptions[0]?.textContent ?? 'peça';
      registrar({ tipo: 'peca', peca_id: pecaId, quantidade, descricao: `${quantidade}× ${nome}` }, 'Peça lançada.');
    });
  }

  // ---------------------------------------------------------------------------
  async function sincronizar() {
    atualizarBarra();
    if (!online() || !api.token() || fila.pendentes() === 0) return null;
    const r = await fila.sincronizar();
    if (r.rejeitadas.length) {
      alertar(r.rejeitadas.map((x) => `OS ${x.os_id} — ${x.descricao}: ${x.mensagem}`).join(' | '));
    } else if (r.aplicadas) {
      anunciar(`${r.aplicadas} alteração(ões) sincronizada(s).`);
    }
    atualizarBarra();
    return r;
  }

  async function rotear() {
    if (!api.token()) { telaLogin(); return; }
    const m = /^#\/os\/(\d+)$/.exec(janela.location.hash);
    const ponto = janela.location.hash === '#/ponto';
    rotaAtual = m ? 'detalhe' : ponto ? 'ponto' : 'lista';
    marcarAba();
    try {
      if (m) await telaDetalhe(m[1]);
      else if (ponto) await telaPonto();
      else await telaLista();
    } catch (e) {
      if (e?.status !== 401) mostrarTela(`<h1>Erro</h1><p class="erro">${esc(e?.message ?? 'Erro inesperado.')}</p><p><a href="#/">Voltar</a></p>`);
    }
  }

  function entrar() {
    $('sincronia').hidden = false;
    atualizarBarra();
    sincronizar().finally(rotear);
  }

  $('btn-sincronizar').addEventListener('click', async () => { await sincronizar(); await rotear(); });
  $('btn-sair').addEventListener('click', () => {
    const n = fila.pendentes();
    if (n > 0 && !janela.confirm?.(`Há ${n} alteração(ões) não sincronizada(s). Elas ficam guardadas neste aparelho e serão enviadas quando você entrar de novo. Sair mesmo assim?`)) return;
    api.sair();
    cache.limpar();
    telaLogin('Você saiu.');
  });
  const aoFicarOnline = () => { anunciar('Conexão restabelecida.'); sincronizar().then(rotear); };
  const aoFicarOffline = () => { anunciar('Sem conexão. As alterações serão guardadas no aparelho.'); atualizarBarra(); };
  // Ao voltar para o app (tela desbloqueada, troca de aba), atualiza na hora.
  const aoMudarVisibilidade = () => { if (doc.visibilityState === 'visible') atualizarLista(); };
  janela.addEventListener('online', aoFicarOnline);
  janela.addEventListener('offline', aoFicarOffline);
  janela.addEventListener('hashchange', rotear);
  doc.addEventListener('visibilitychange', aoMudarVisibilidade);
  // A cada intervaloMs: envia a fila e, na lista, busca OS novas.
  const intervalo = janela.setInterval(() => { atualizarLista(); }, intervaloMs);

  if (api.token()) entrar(); else telaLogin();

  function parar() {
    janela.clearInterval(intervalo);
    janela.removeEventListener('online', aoFicarOnline);
    janela.removeEventListener('offline', aoFicarOffline);
    janela.removeEventListener('hashchange', rotear);
    doc.removeEventListener('visibilitychange', aoMudarVisibilidade);
  }

  return { api, fila, sincronizar, rotear, atualizarLista, parar };
}

if (typeof window !== 'undefined' && !window.__OFICINA_TESTE__) {
  iniciarApp();
  if ('serviceWorker' in navigator) {
    navigator.serviceWorker.register('./sw.js', { scope: './' }).catch(() => { /* app segue funcionando online */ });
  }
}
