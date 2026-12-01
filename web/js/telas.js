// =============================================================================
// Telas do painel. Cada tela recebe o contexto (ctx) e os parâmetros da rota e
// escreve em ctx.tela. Toda interpolação em HTML passa por esc().
// ctx = { api, tela, usuario, anunciar(msg), avisar(msg, erro?), navegar(hash), titulo(texto) }
// =============================================================================
import {
  esc, moeda, numero, data, dataHora, hojeIso, formatarDocumento, formatarTelefone,
  seloStatus, rotuloStatus, ROTULOS_STATUS, ROTULOS_FORMA, TRANSICOES, lerFormulario, mostrarErros,
  ORDEM_PONTO, ROTULOS_PONTO, horasMinutos, nomeExibicao,
} from './util.js';

const TAMANHO_PAGINA = 20;
const STATUS_MECANICO = ['em_andamento', 'aguardando_peca', 'concluida'];

const ehBalcao = (u) => u?.perfil === 'admin' || u?.perfil === 'atendente';
const ehAdmin = (u) => u?.perfil === 'admin';

function renderizar(ctx, titulo, html) {
  ctx.tela.innerHTML = `<h1 id="titulo-tela" tabindex="-1">${esc(titulo)}</h1>${html}`;
  ctx.titulo(titulo);
}

// Rótulo padrão: nome social quando houver (clientes e usuários); demais listas usam "nome".
function opcoes(lista, selecionado, valor = (x) => x.id, rotulo = nomeExibicao, vazio = 'Selecione…') {
  const itens = lista.map((x) => {
    const v = String(valor(x));
    return `<option value="${esc(v)}"${v === String(selecionado ?? '') ? ' selected' : ''}>${esc(rotulo(x))}</option>`;
  });
  return (vazio === null ? '' : `<option value="">${esc(vazio)}</option>`) + itens.join('');
}

function paginacao(total, pagina, rota, params) {
  const paginas = Math.max(1, Math.ceil(total / TAMANHO_PAGINA));
  if (paginas <= 1) return `<p class="dica">${esc(numero(total))} registro(s).</p>`;
  const link = (p) => {
    const q = new URLSearchParams(params);
    q.set('pagina', String(p));
    return `#/${rota}?${q.toString()}`;
  };
  return `<nav class="paginacao" aria-label="Paginação">
    ${pagina > 1 ? `<a class="botao secundario" href="${esc(link(pagina - 1))}">Anterior</a>` : ''}
    <span>Página ${esc(pagina)} de ${esc(paginas)} (${esc(numero(total))} registros)</span>
    ${pagina < paginas ? `<a class="botao secundario" href="${esc(link(pagina + 1))}">Próxima</a>` : ''}
  </nav>`;
}

/** Trata falha de chamada: erros por campo no formulário e aviso geral. */
export function tratarErro(ctx, erro, form = null) {
  if (form && erro?.campos) mostrarErros(form, erro.campos);
  ctx.avisar(erro?.message ?? 'Erro inesperado.', true);
}

function ligarFormulario(ctx, form, enviar) {
  form.addEventListener('submit', async (ev) => {
    ev.preventDefault();
    mostrarErros(form, null);
    const botao = form.querySelector('[type="submit"]');
    if (botao) botao.disabled = true;
    try {
      await enviar(lerFormulario(form));
    } catch (e) {
      tratarErro(ctx, e, form);
    } finally {
      if (botao && botao.isConnected) botao.disabled = false;
    }
  });
}

const pagina = (params) => Math.max(1, Number.parseInt(params.get('pagina') ?? '1', 10) || 1);

// -----------------------------------------------------------------------------
// Painel
// -----------------------------------------------------------------------------
export async function telaPainel(ctx) {
  const p = await ctx.api.get('/api/painel');

  if (!ehBalcao(ctx.usuario)) {
    const minhas = p.minhas_os ?? {};
    const linhas = Object.entries(minhas)
      .map(([s, q]) => `<tr><th scope="row">${esc(rotuloStatus(s))}</th><td class="num">${esc(numero(q))}</td></tr>`).join('');
    renderizar(ctx, 'Meu painel', `
      <section class="cartao" aria-labelledby="t-minhas">
        <h2 id="t-minhas">Minhas ordens de serviço em aberto</h2>
        ${linhas ? `<table><thead><tr><th scope="col">Status</th><th scope="col" class="num">Quantidade</th></tr></thead><tbody>${linhas}</tbody></table>`
                 : '<p>Nenhuma OS em aberto atribuída a você.</p>'}
        <p class="acoes"><a class="botao" href="#/os">Ver minhas OS</a>
           <a class="botao secundario" href="/mecanico/">Abrir o app do mecânico</a></p>
      </section>`);
    return;
  }

  const alertas = await ctx.api.get('/api/pecas/alertas');
  const indicador = (rotulo, valor, link = null) => link
    ? `<a class="cartao indicador indicador-link" href="${esc(link)}"><span class="valor">${esc(valor)}</span><span class="rotulo">${esc(rotulo)}</span></a>`
    : `<div class="cartao indicador"><span class="valor">${esc(valor)}</span><span class="rotulo">${esc(rotulo)}</span></div>`;
  const porStatus = (p.os_por_status ?? []).map((s) =>
    `<tr><th scope="row">${seloStatus(s.status)}</th><td class="num">${esc(numero(s.quantidade))}</td><td class="num">${esc(moeda(s.valor_total))}</td></tr>`).join('');
  const linhasAlerta = alertas.map((a) =>
    `<tr><td>${esc(a.codigo)}</td><td>${esc(a.nome)}</td><td class="num">${esc(numero(a.estoque))}</td><td class="num">${esc(numero(a.estoque_minimo))}</td><td>${esc(dataHora(a.criado_em))}</td></tr>`).join('');

  renderizar(ctx, 'Painel', `
    <section aria-label="Indicadores" class="grade">
      ${indicador('Faturamento hoje', moeda(p.faturamento_hoje))}
      ${indicador('Faturamento no mês', moeda(p.faturamento_mes))}
      ${indicador('A receber (OS em aberto)', moeda(p.a_receber))}
      ${indicador('Alertas de estoque', numero(p.alertas_estoque))}
      ${indicador('OS com entrega atrasada', numero(p.os_atrasadas))}
      ${indicador('OS sem mecânico (não aparecem no app)', numero(p.os_sem_mecanico), '#/os?sem_mecanico=true')}
    </section>
    <section class="cartao" aria-labelledby="t-status">
      <h2 id="t-status">Ordens de serviço por status</h2>
      <div class="tabela-rolagem"><table>
        <thead><tr><th scope="col">Status</th><th scope="col" class="num">Quantidade</th><th scope="col" class="num">Valor</th></tr></thead>
        <tbody>${porStatus}</tbody>
      </table></div>
    </section>
    <section class="cartao" aria-labelledby="t-alertas">
      <h2 id="t-alertas">Peças com estoque baixo</h2>
      ${linhasAlerta ? `<div class="tabela-rolagem"><table>
        <thead><tr><th scope="col">Código</th><th scope="col">Peça</th><th scope="col" class="num">Estoque</th><th scope="col" class="num">Mínimo</th><th scope="col">Desde</th></tr></thead>
        <tbody>${linhasAlerta}</tbody></table></div>` : '<p>Nenhum alerta em aberto.</p>'}
    </section>`);
}

// -----------------------------------------------------------------------------
// Clientes
// -----------------------------------------------------------------------------
export async function telaClientes(ctx, params) {
  const busca = params.get('busca') ?? '';
  const pg = pagina(params);
  const dados = await ctx.api.get('/api/clientes' + ctx.api.qs({ busca, pagina: pg, tamanho: TAMANHO_PAGINA }));

  const linhas = dados.itens.map((c) => `<tr>
      <td>${esc(nomeExibicao(c))}</td>
      <td>${esc(formatarDocumento(c.documento))}</td>
      <td>${esc(formatarTelefone(c.telefone))}</td>
      <td>${esc(c.email)}</td>
      <td class="num">${esc(numero(c.qtd_veiculos))}</td>
      <td><div class="acoes">
        <button type="button" class="botao secundario" data-acao="editar" data-id="${esc(c.id)}">Editar <span class="somente-leitor">${esc(nomeExibicao(c))}</span></button>
        <a class="botao secundario" href="#/veiculos?cliente_id=${esc(c.id)}">Veículos</a>
        ${ehAdmin(ctx.usuario) ? `<button type="button" class="botao perigo" data-acao="excluir" data-id="${esc(c.id)}" data-nome="${esc(nomeExibicao(c))}">Excluir</button>` : ''}
      </div></td></tr>`).join('');

  renderizar(ctx, 'Clientes', `
    <form id="form-busca" class="cartao acoes" role="search">
      <label for="busca">Buscar por nome ou CPF/CNPJ</label>
      <input id="busca" name="busca" type="search" value="${esc(busca)}">
      <button type="submit" class="botao">Buscar</button>
      <button type="button" class="botao secundario" id="btn-novo">Novo cliente</button>
    </form>
    ${formularioCliente()}
    <div class="tabela-rolagem"><table>
      <caption>Clientes cadastrados</caption>
      <thead><tr><th scope="col">Nome</th><th scope="col">CPF/CNPJ</th><th scope="col">Telefone</th><th scope="col">E-mail</th><th scope="col" class="num">Veículos</th><th scope="col">Ações</th></tr></thead>
      <tbody>${linhas || '<tr><td colspan="6">Nenhum cliente encontrado.</td></tr>'}</tbody>
    </table></div>
    ${paginacao(dados.total, pg, 'clientes', { busca })}`);

  const t = ctx.tela;
  const secao = t.querySelector('#secao-cliente');
  const form = t.querySelector('#form-cliente');

  t.querySelector('#form-busca').addEventListener('submit', (ev) => {
    ev.preventDefault();
    ctx.navegar(`#/clientes${ctx.api.qs({ busca: t.querySelector('#busca').value.trim() })}`);
  });
  t.querySelector('#btn-novo').addEventListener('click', () => abrirFormulario(secao, form, null));
  t.querySelector('#btn-cancelar-cliente').addEventListener('click', () => { secao.hidden = true; });

  t.querySelector('tbody').addEventListener('click', async (ev) => {
    const botao = ev.target.closest('button[data-acao]');
    if (!botao) return;
    const id = botao.dataset.id;
    try {
      if (botao.dataset.acao === 'editar') {
        abrirFormulario(secao, form, await ctx.api.get(`/api/clientes/${encodeURIComponent(id)}`));
      } else if (botao.dataset.acao === 'excluir' && globalThis.confirm?.(`Excluir o cliente "${botao.dataset.nome}"?`)) {
        await ctx.api.del(`/api/clientes/${encodeURIComponent(id)}`);
        ctx.avisar('Cliente excluído.');
        await telaClientes(ctx, params);
      }
    } catch (e) { tratarErro(ctx, e); }
  });

  ligarFormulario(ctx, form, async (corpo) => {
    const id = form.dataset.id;
    delete corpo.id;
    if (id) await ctx.api.put(`/api/clientes/${encodeURIComponent(id)}`, corpo);
    else await ctx.api.post('/api/clientes', corpo);
    ctx.avisar('Cliente salvo.');
    await telaClientes(ctx, params);
  });
}

function formularioCliente() {
  return `<section id="secao-cliente" class="cartao" aria-labelledby="titulo-form-cliente" hidden>
    <h2 id="titulo-form-cliente">Cliente</h2>
    <form id="form-cliente" novalidate>
      <div class="campos">
        <div class="campo"><label for="c-nome">Nome civil *</label><input id="c-nome" name="nome" required maxlength="150" autocomplete="name" aria-describedby="c-nome-dica">
          <span id="c-nome-dica" class="dica">Como consta no documento. Só aparece neste cadastro.</span></div>
        <div class="campo"><label for="c-nome-social">Nome social (opcional)</label><input id="c-nome-social" name="nome_social" maxlength="120" autocomplete="off" aria-describedby="c-nome-social-dica">
          <span id="c-nome-social-dica" class="dica">Se preenchido, é o nome usado em todo o sistema.</span></div>
        <div class="campo"><label for="c-tipo">Tipo de pessoa *</label>
          <select id="c-tipo" name="tipo_pessoa" required><option value="F">Física (CPF)</option><option value="J">Jurídica (CNPJ)</option></select></div>
        <div class="campo"><label for="c-doc">CPF/CNPJ *</label><input id="c-doc" name="documento" required maxlength="18" aria-describedby="c-doc-dica">
          <span id="c-doc-dica" class="dica">Aceita CNPJ alfanumérico. Pontuação é opcional.</span></div>
        <div class="campo"><label for="c-tel">Telefone</label><input id="c-tel" name="telefone" type="tel" autocomplete="tel" maxlength="16"></div>
        <div class="campo"><label for="c-email">E-mail</label><input id="c-email" name="email" type="email" autocomplete="email" maxlength="160"></div>
        <div class="campo"><label for="c-end">Endereço</label><input id="c-end" name="endereco" maxlength="250" autocomplete="street-address"></div>
      </div>
      <div class="campo"><label for="c-obs">Observações</label><textarea id="c-obs" name="observacoes" maxlength="2000"></textarea></div>
      <div class="acoes"><button type="submit" class="botao">Salvar</button>
        <button type="button" class="botao secundario" id="btn-cancelar-cliente">Cancelar</button></div>
    </form></section>`;
}

/** Preenche (ou limpa) um formulário e o exibe, levando o foco ao primeiro campo. */
function abrirFormulario(secao, form, registro) {
  form.reset();
  mostrarErros(form, null);
  if (registro) {
    form.dataset.id = registro.id;
    for (const el of form.elements) {
      if (el.name && registro[el.name] !== undefined && registro[el.name] !== null) {
        if (el.type === 'checkbox') el.checked = Boolean(registro[el.name]);
        else el.value = String(registro[el.name]);
      }
    }
  } else {
    delete form.dataset.id;
  }
  secao.hidden = false;
  form.querySelector('input, select, textarea')?.focus();
}

// -----------------------------------------------------------------------------
// Veículos
// -----------------------------------------------------------------------------
export async function telaVeiculos(ctx, params) {
  const clienteId = params.get('cliente_id') ?? '';
  const placa = params.get('placa') ?? '';
  const pg = pagina(params);
  const [dados, clientes] = await Promise.all([
    ctx.api.get('/api/veiculos' + ctx.api.qs({ cliente_id: clienteId, placa, pagina: pg, tamanho: TAMANHO_PAGINA })),
    ctx.api.get('/api/clientes?tamanho=100'),
  ]);

  const linhas = dados.itens.map((v) => `<tr>
      <td>${esc(v.placa)}</td><td>${esc(v.marca)} ${esc(v.modelo)}</td><td>${esc(v.ano)}</td>
      <td>${esc(v.cliente_nome)}</td><td class="num">${esc(numero(v.km))}</td>
      <td><div class="acoes">
        <button type="button" class="botao secundario" data-acao="editar" data-id="${esc(v.id)}">Editar <span class="somente-leitor">${esc(v.placa)}</span></button>
        <a class="botao secundario" href="#/os?busca=${esc(encodeURIComponent(v.placa))}">Histórico</a>
      </div></td></tr>`).join('');

  renderizar(ctx, 'Veículos', `
    <form id="form-filtro" class="cartao acoes" role="search">
      <label for="f-placa">Placa</label><input id="f-placa" name="placa" value="${esc(placa)}" maxlength="8">
      <label for="f-cliente">Cliente</label><select id="f-cliente" name="cliente_id">${opcoes(clientes.itens, clienteId, undefined, undefined, 'Todos')}</select>
      <button type="submit" class="botao">Filtrar</button>
      <button type="button" class="botao secundario" id="btn-novo">Novo veículo</button>
    </form>
    <section id="secao-veiculo" class="cartao" aria-labelledby="titulo-form-veiculo" hidden>
      <h2 id="titulo-form-veiculo">Veículo</h2>
      <form id="form-veiculo" novalidate><div class="campos">
        <div class="campo"><label for="v-cliente">Cliente *</label><select id="v-cliente" name="cliente_id" data-tipo="inteiro" required>${opcoes(clientes.itens, clienteId)}</select></div>
        <div class="campo"><label for="v-placa">Placa *</label><input id="v-placa" name="placa" required maxlength="8" aria-describedby="v-placa-dica"><span id="v-placa-dica" class="dica">ABC1234 ou ABC1D23</span></div>
        <div class="campo"><label for="v-marca">Marca *</label><input id="v-marca" name="marca" required maxlength="60"></div>
        <div class="campo"><label for="v-modelo">Modelo *</label><input id="v-modelo" name="modelo" required maxlength="80"></div>
        <div class="campo"><label for="v-ano">Ano</label><input id="v-ano" name="ano" type="number" data-tipo="inteiro" min="1950" max="2100"></div>
        <div class="campo"><label for="v-cor">Cor</label><input id="v-cor" name="cor" maxlength="30"></div>
        <div class="campo"><label for="v-km">Quilometragem</label><input id="v-km" name="km" type="number" data-tipo="inteiro" min="0"></div>
      </div>
      <div class="acoes"><button type="submit" class="botao">Salvar</button><button type="button" class="botao secundario" id="btn-cancelar">Cancelar</button></div>
      </form></section>
    <div class="tabela-rolagem"><table>
      <caption>Veículos</caption>
      <thead><tr><th scope="col">Placa</th><th scope="col">Veículo</th><th scope="col">Ano</th><th scope="col">Cliente</th><th scope="col" class="num">Km</th><th scope="col">Ações</th></tr></thead>
      <tbody>${linhas || '<tr><td colspan="6">Nenhum veículo encontrado.</td></tr>'}</tbody>
    </table></div>
    ${paginacao(dados.total, pg, 'veiculos', { cliente_id: clienteId, placa })}`);

  const t = ctx.tela;
  const secao = t.querySelector('#secao-veiculo');
  const form = t.querySelector('#form-veiculo');
  t.querySelector('#form-filtro').addEventListener('submit', (ev) => {
    ev.preventDefault();
    const f = lerFormulario(ev.target);
    ctx.navegar(`#/veiculos${ctx.api.qs(f)}`);
  });
  t.querySelector('#btn-novo').addEventListener('click', () => {
    abrirFormulario(secao, form, null);
    if (clienteId) form.elements.namedItem('cliente_id').value = clienteId;
  });
  t.querySelector('#btn-cancelar').addEventListener('click', () => { secao.hidden = true; });
  t.querySelector('tbody').addEventListener('click', async (ev) => {
    const botao = ev.target.closest('button[data-acao="editar"]');
    if (!botao) return;
    try { abrirFormulario(secao, form, await ctx.api.get(`/api/veiculos/${encodeURIComponent(botao.dataset.id)}`)); }
    catch (e) { tratarErro(ctx, e); }
  });
  ligarFormulario(ctx, form, async (corpo) => {
    const id = form.dataset.id;
    if (id) await ctx.api.put(`/api/veiculos/${encodeURIComponent(id)}`, corpo);
    else await ctx.api.post('/api/veiculos', corpo);
    ctx.avisar('Veículo salvo.');
    await telaVeiculos(ctx, params);
  });
}

// -----------------------------------------------------------------------------
// Peças
// -----------------------------------------------------------------------------
export async function telaPecas(ctx, params) {
  const busca = params.get('busca') ?? '';
  const pg = pagina(params);
  const dados = await ctx.api.get('/api/pecas' + ctx.api.qs({ busca, ativas: 'false', pagina: pg, tamanho: TAMANHO_PAGINA }));

  const linhas = dados.itens.map((p) => `<tr>
      <td>${esc(p.codigo)}</td>
      <td>${esc(p.nome)}${p.ativo ? '' : ' <span class="selo">Inativa</span>'}</td>
      <td class="num">${esc(numero(p.estoque))} ${esc(p.unidade)}${p.estoque_baixo ? ' <span class="selo selo-baixo">Estoque baixo</span>' : ''}</td>
      <td class="num">${esc(numero(p.estoque_minimo))}</td>
      <td class="num">${esc(moeda(p.preco_venda))}</td>
      <td><div class="acoes">
        <button type="button" class="botao secundario" data-acao="editar" data-id="${esc(p.id)}">Editar <span class="somente-leitor">${esc(p.nome)}</span></button>
        <button type="button" class="botao secundario" data-acao="entrada" data-id="${esc(p.id)}" data-nome="${esc(p.nome)}">Entrada <span class="somente-leitor">de ${esc(p.nome)}</span></button>
      </div></td></tr>`).join('');

  renderizar(ctx, 'Peças e estoque', `
    <form id="form-busca" class="cartao acoes" role="search">
      <label for="busca">Buscar por nome ou código</label><input id="busca" type="search" value="${esc(busca)}">
      <button type="submit" class="botao">Buscar</button>
      <button type="button" class="botao secundario" id="btn-novo">Nova peça</button>
    </form>
    <section id="secao-entrada" class="cartao" aria-labelledby="titulo-entrada" hidden>
      <h2 id="titulo-entrada">Entrada de estoque</h2>
      <form id="form-entrada" novalidate class="acoes">
        <label for="e-qtd">Quantidade recebida</label><input id="e-qtd" name="quantidade" type="number" min="1" max="100000" data-tipo="inteiro" required>
        <button type="submit" class="botao">Registrar entrada</button>
        <button type="button" class="botao secundario" id="btn-cancelar-entrada">Cancelar</button>
      </form></section>
    <section id="secao-peca" class="cartao" aria-labelledby="titulo-form-peca" hidden>
      <h2 id="titulo-form-peca">Peça</h2>
      <form id="form-peca" novalidate><div class="campos">
        <div class="campo"><label for="p-codigo">Código *</label><input id="p-codigo" name="codigo" required maxlength="30"></div>
        <div class="campo"><label for="p-nome">Nome *</label><input id="p-nome" name="nome" required maxlength="150"></div>
        <div class="campo"><label for="p-fab">Fabricante</label><input id="p-fab" name="fabricante" maxlength="80"></div>
        <div class="campo"><label for="p-un">Unidade</label><select id="p-un" name="unidade">
          <option value="UN">Unidade</option><option value="PC">Peça</option><option value="JG">Jogo</option>
          <option value="L">Litro</option><option value="KG">Quilo</option><option value="M">Metro</option></select></div>
        <div class="campo"><label for="p-custo">Preço de custo (R$)</label><input id="p-custo" name="preco_custo" type="number" step="0.01" min="0" data-tipo="decimal"></div>
        <div class="campo"><label for="p-venda">Preço de venda (R$) *</label><input id="p-venda" name="preco_venda" type="number" step="0.01" min="0" data-tipo="decimal" required></div>
        <div class="campo"><label for="p-estoque">Estoque inicial</label><input id="p-estoque" name="estoque" type="number" min="0" data-tipo="inteiro"></div>
        <div class="campo"><label for="p-min">Estoque mínimo</label><input id="p-min" name="estoque_minimo" type="number" min="0" data-tipo="inteiro"></div>
        <div class="campo"><label><input id="p-ativo" name="ativo" type="checkbox" checked> Ativa</label></div>
      </div>
      <div class="acoes"><button type="submit" class="botao">Salvar</button><button type="button" class="botao secundario" id="btn-cancelar">Cancelar</button></div>
      </form></section>
    <div class="tabela-rolagem"><table>
      <caption>Peças</caption>
      <thead><tr><th scope="col">Código</th><th scope="col">Peça</th><th scope="col" class="num">Estoque</th><th scope="col" class="num">Mínimo</th><th scope="col" class="num">Preço</th><th scope="col">Ações</th></tr></thead>
      <tbody>${linhas || '<tr><td colspan="6">Nenhuma peça encontrada.</td></tr>'}</tbody>
    </table></div>
    ${paginacao(dados.total, pg, 'pecas', { busca })}`);

  const t = ctx.tela;
  const secao = t.querySelector('#secao-peca');
  const form = t.querySelector('#form-peca');
  const secaoEntrada = t.querySelector('#secao-entrada');
  const formEntrada = t.querySelector('#form-entrada');
  const campoEstoque = form.elements.namedItem('estoque');

  t.querySelector('#form-busca').addEventListener('submit', (ev) => {
    ev.preventDefault();
    ctx.navegar(`#/pecas${ctx.api.qs({ busca: t.querySelector('#busca').value.trim() })}`);
  });
  t.querySelector('#btn-novo').addEventListener('click', () => {
    abrirFormulario(secao, form, null);
    campoEstoque.disabled = false;
    form.elements.namedItem('ativo').checked = true;
  });
  t.querySelector('#btn-cancelar').addEventListener('click', () => { secao.hidden = true; });
  t.querySelector('#btn-cancelar-entrada').addEventListener('click', () => { secaoEntrada.hidden = true; });

  t.querySelector('tbody').addEventListener('click', async (ev) => {
    const botao = ev.target.closest('button[data-acao]');
    if (!botao) return;
    try {
      if (botao.dataset.acao === 'editar') {
        abrirFormulario(secao, form, await ctx.api.get(`/api/pecas/${encodeURIComponent(botao.dataset.id)}`));
        campoEstoque.disabled = true; // estoque só muda por entrada ou OS
      } else if (botao.dataset.acao === 'entrada') {
        formEntrada.dataset.id = botao.dataset.id;
        t.querySelector('#titulo-entrada').textContent = `Entrada de estoque: ${botao.dataset.nome}`;
        formEntrada.reset();
        secaoEntrada.hidden = false;
        formEntrada.elements.namedItem('quantidade').focus();
      }
    } catch (e) { tratarErro(ctx, e); }
  });

  ligarFormulario(ctx, form, async (corpo) => {
    const id = form.dataset.id;
    if (id) await ctx.api.put(`/api/pecas/${encodeURIComponent(id)}`, corpo);
    else await ctx.api.post('/api/pecas', corpo);
    ctx.avisar('Peça salva.');
    await telaPecas(ctx, params);
  });
  ligarFormulario(ctx, formEntrada, async (corpo) => {
    const p = await ctx.api.post(`/api/pecas/${encodeURIComponent(formEntrada.dataset.id)}/entrada`, corpo);
    ctx.avisar(`Entrada registrada. Estoque atual de ${p.nome}: ${p.estoque}.`);
    await telaPecas(ctx, params);
  });
}

// -----------------------------------------------------------------------------
// Ordens de serviço: lista e abertura
// -----------------------------------------------------------------------------
export async function telaOrdens(ctx, params) {
  const status = params.get('status') ?? '';
  const busca = params.get('busca') ?? '';
  const semMecanico = params.get('sem_mecanico') === 'true';
  const pg = pagina(params);
  const dados = await ctx.api.get('/api/os' + ctx.api.qs({
    status, busca, sem_mecanico: semMecanico ? 'true' : '', pagina: pg, tamanho: TAMANHO_PAGINA,
  }));
  const balcao = ehBalcao(ctx.usuario);

  // OS em aberto sem mecânico não aparecem no app de ninguém: destaque visível e textual.
  const celulaMecanico = (o) => {
    if (o.mecanico_nome) return esc(o.mecanico_nome);
    if (['entregue', 'cancelada'].includes(o.status)) return '—';
    return '<span class="selo selo-sem-mecanico">Sem mecânico</span>';
  };

  const linhas = dados.itens.map((o) => `<tr>
      <td><a href="#/os/${esc(o.id)}">OS ${esc(o.id)}</a></td>
      <td>${seloStatus(o.status)}</td>
      <td>${esc(o.cliente_nome)}</td>
      <td>${esc(o.placa)} — ${esc(o.modelo)}</td>
      <td>${celulaMecanico(o)}</td>
      <td>${esc(dataHora(o.aberta_em))}</td>
      <td class="num">${esc(moeda(o.valor_total))}</td>
      <td class="num">${esc(moeda(o.saldo))}</td></tr>`).join('');

  const statusOpcoes = Object.entries(ROTULOS_STATUS).map(([v, r]) => ({ id: v, nome: r }));

  renderizar(ctx, balcao ? 'Ordens de serviço' : 'Minhas ordens de serviço', `
    <form id="form-filtro" class="cartao acoes" role="search">
      <label for="f-status">Status</label><select id="f-status" name="status">${opcoes(statusOpcoes, status, undefined, undefined, 'Todos')}</select>
      <label for="f-busca">Cliente ou placa</label><input id="f-busca" name="busca" type="search" value="${esc(busca)}">
      ${balcao ? `<label for="f-sem-mecanico"><input id="f-sem-mecanico" name="sem_mecanico" type="checkbox"${semMecanico ? ' checked' : ''}> Só sem mecânico</label>` : ''}
      <button type="submit" class="botao">Filtrar</button>
      ${balcao ? '<a class="botao secundario" href="#/os/nova">Nova OS</a>' : ''}
    </form>
    <div class="tabela-rolagem"><table>
      <caption>Ordens de serviço</caption>
      <thead><tr><th scope="col">Número</th><th scope="col">Status</th><th scope="col">Cliente</th><th scope="col">Veículo</th><th scope="col">Mecânico</th><th scope="col">Abertura</th><th scope="col" class="num">Total</th><th scope="col" class="num">Saldo</th></tr></thead>
      <tbody>${linhas || '<tr><td colspan="8">Nenhuma ordem de serviço encontrada.</td></tr>'}</tbody>
    </table></div>
    ${paginacao(dados.total, pg, 'os', { status, busca, sem_mecanico: semMecanico ? 'true' : '' })}`);

  ctx.tela.querySelector('#form-filtro').addEventListener('submit', (ev) => {
    ev.preventDefault();
    const f = lerFormulario(ev.target);
    f.sem_mecanico = f.sem_mecanico ? 'true' : '';
    ctx.navegar(`#/os${ctx.api.qs(f)}`);
  });
}

export async function telaNovaOs(ctx) {
  const [clientes, mecanicos] = await Promise.all([
    ctx.api.get('/api/clientes?tamanho=100'),
    ctx.api.get('/api/usuarios?perfil=mecanico'),
  ]);

  renderizar(ctx, 'Nova ordem de serviço', `
    <form id="form-os" class="cartao" novalidate>
      <div class="campos">
        <div class="campo"><label for="os-cliente">Cliente *</label><select id="os-cliente" name="cliente_id" data-tipo="inteiro" required>${opcoes(clientes.itens, null)}</select></div>
        <div class="campo"><label for="os-veiculo">Veículo *</label><select id="os-veiculo" name="veiculo_id" data-tipo="inteiro" required disabled><option value="">Escolha o cliente primeiro</option></select></div>
        <div class="campo"><label for="os-mecanico">Mecânico responsável</label><select id="os-mecanico" name="mecanico_id" data-tipo="inteiro" aria-describedby="os-mecanico-dica">${opcoes(mecanicos, null, undefined, undefined, 'Definir depois')}</select>
          <span id="os-mecanico-dica" class="dica">Sem mecânico, a OS não aparece no app de nenhum mecânico.</span></div>
        <div class="campo"><label for="os-km">Km na entrada *</label><input id="os-km" name="km_entrada" type="number" min="0" data-tipo="inteiro" required></div>
        <div class="campo"><label for="os-previsao">Previsão de entrega</label><input id="os-previsao" name="previsao_entrega" type="date" min="${esc(hojeIso())}"></div>
      </div>
      <div class="campo"><label for="os-desc">Problema relatado pelo cliente *</label><textarea id="os-desc" name="descricao_problema" required maxlength="2000"></textarea></div>
      <div class="acoes"><button type="submit" class="botao">Abrir OS</button><a class="botao secundario" href="#/os">Cancelar</a></div>
    </form>`);

  const form = ctx.tela.querySelector('#form-os');
  const selVeiculo = form.elements.namedItem('veiculo_id');
  form.elements.namedItem('cliente_id').addEventListener('change', async (ev) => {
    selVeiculo.disabled = true;
    if (!ev.target.value) return;
    try {
      const v = await ctx.api.get(`/api/veiculos?cliente_id=${encodeURIComponent(ev.target.value)}&tamanho=100`);
      selVeiculo.innerHTML = opcoes(v.itens, null, undefined, (x) => `${x.placa} — ${x.marca} ${x.modelo} (${numero(x.km)} km)`,
        v.itens.length ? 'Selecione…' : 'Cliente sem veículos');
      selVeiculo.disabled = v.itens.length === 0;
      ctx.anunciar(`${v.itens.length} veículo(s) do cliente carregado(s).`);
    } catch (e) { tratarErro(ctx, e); }
  });

  ligarFormulario(ctx, form, async (corpo) => {
    const os = await ctx.api.post('/api/os', corpo);
    ctx.avisar(corpo.mecanico_id
      ? `OS ${os.id} aberta.`
      : `OS ${os.id} aberta sem mecânico. Ela só aparece no app depois que um mecânico for atribuído.`);
    ctx.navegar(`#/os/${os.id}`);
  });
}

// -----------------------------------------------------------------------------
// Ordem de serviço: detalhe
// -----------------------------------------------------------------------------
export async function telaDetalheOs(ctx, id) {
  const os = await ctx.api.get(`/api/os/${encodeURIComponent(id)}`);
  const balcao = ehBalcao(ctx.usuario);
  const editavel = ['aberta', 'em_andamento', 'aguardando_peca'].includes(os.status);
  const encerrada = ['entregue', 'cancelada'].includes(os.status);
  const proximos = (TRANSICOES[os.status] ?? []).filter((s) => balcao || STATUS_MECANICO.includes(s));

  const [pecas, mecanicos] = await Promise.all([
    editavel ? ctx.api.get('/api/pecas?tamanho=100') : Promise.resolve({ itens: [] }),
    balcao && !encerrada ? ctx.api.get('/api/usuarios?perfil=mecanico') : Promise.resolve([]),
  ]);

  const servicos = os.servicos.map((s) => `<tr>
      <td>${esc(s.descricao)}</td><td class="num">${esc(numero(s.quantidade))}</td>
      <td class="num">${esc(moeda(s.valor_unitario))}</td><td class="num">${esc(moeda(s.subtotal))}</td>
      <td>${balcao && editavel ? `<button type="button" class="botao secundario" data-acao="remover-servico" data-id="${esc(s.id)}">Remover <span class="somente-leitor">${esc(s.descricao)}</span></button>` : ''}</td></tr>`).join('');

  const itensPeca = os.pecas.map((p) => `<tr>
      <td>${esc(p.codigo)}</td><td>${esc(p.nome)}</td><td class="num">${esc(numero(p.quantidade))}</td>
      <td class="num">${esc(moeda(p.valor_unitario))}</td><td class="num">${esc(moeda(p.subtotal))}</td>
      <td>${balcao && editavel ? `<button type="button" class="botao secundario" data-acao="remover-peca" data-id="${esc(p.peca_id)}">Devolver <span class="somente-leitor">${esc(p.nome)}</span></button>` : ''}</td></tr>`).join('');

  const pagamentos = os.pagamentos.map((p) => `<tr>
      <td>${esc(dataHora(p.pago_em))}</td><td>${esc(ROTULOS_FORMA[p.forma] ?? p.forma)}${p.parcelas > 1 ? ` (${esc(p.parcelas)}x)` : ''}</td>
      <td class="num">${esc(moeda(p.valor))}</td></tr>`).join('');

  renderizar(ctx, `OS ${os.id}`, `
    <section class="cartao" aria-labelledby="t-resumo">
      <h2 id="t-resumo">Resumo</h2>
      <p>Status: ${seloStatus(os.status)}</p>
      ${balcao && !os.mecanico && !encerrada ? `<p class="aviso-inline" id="aviso-sem-mecanico">
        <strong>Sem mecânico.</strong> Esta OS não aparece no app de nenhum mecânico.
        <button type="button" class="botao secundario" id="btn-atribuir">Atribuir um mecânico</button></p>` : ''}
      <dl class="campos">
        <div><dt>Cliente</dt><dd>${esc(os.cliente.nome)} — ${esc(formatarTelefone(os.cliente.telefone))}</dd></div>
        <div><dt>Veículo</dt><dd>${esc(os.veiculo.placa)} — ${esc(os.veiculo.marca)} ${esc(os.veiculo.modelo)} ${esc(os.veiculo.ano ?? '')}</dd></div>
        <div><dt>Km na entrada</dt><dd>${esc(numero(os.km_entrada))}</dd></div>
        <div><dt>Mecânico</dt><dd>${esc(os.mecanico?.nome ?? 'Não atribuído')}</dd></div>
        <div><dt>Abertura</dt><dd>${esc(dataHora(os.aberta_em))}</dd></div>
        <div><dt>Previsão</dt><dd>${esc(data(os.previsao_entrega))}</dd></div>
      </dl>
      <p><strong>Problema relatado:</strong> ${esc(os.descricao_problema)}</p>
      ${proximos.length ? `<div class="acoes" role="group" aria-label="Alterar status">
        ${proximos.map((s) => `<button type="button" class="botao${s === 'cancelada' ? ' perigo' : ''}" data-status="${esc(s)}">Mudar para: ${esc(rotuloStatus(s))}</button>`).join('')}
      </div>` : ''}
    </section>

    <section class="cartao" aria-labelledby="t-diag">
      <h2 id="t-diag">Diagnóstico${balcao ? ' e ajustes' : ''}</h2>
      <form id="form-diagnostico" novalidate>
        <div class="campo"><label for="d-diag">Diagnóstico técnico</label><textarea id="d-diag" name="diagnostico" maxlength="4000"${encerrada ? ' disabled' : ''}>${esc(os.diagnostico ?? '')}</textarea></div>
        ${balcao && !encerrada ? `<div class="campos">
          <div class="campo"><label for="d-mec">Mecânico responsável</label><select id="d-mec" name="mecanico_id" data-tipo="inteiro">${opcoes(mecanicos, os.mecanico?.id, undefined, undefined, 'Não atribuído')}</select></div>
          <div class="campo"><label for="d-desc">Desconto (R$)</label><input id="d-desc" name="desconto" type="number" step="0.01" min="0" data-tipo="decimal" value="${esc(os.desconto)}"></div>
          <div class="campo"><label for="d-prev">Previsão de entrega</label><input id="d-prev" name="previsao_entrega" type="date" value="${esc(os.previsao_entrega ?? '')}"></div>
        </div>` : ''}
        ${encerrada ? '' : '<div class="acoes"><button type="submit" class="botao">Salvar</button></div>'}
      </form>
    </section>

    <section class="cartao" aria-labelledby="t-serv">
      <h2 id="t-serv">Serviços</h2>
      <div class="tabela-rolagem"><table>
        <thead><tr><th scope="col">Descrição</th><th scope="col" class="num">Qtd.</th><th scope="col" class="num">Valor unit.</th><th scope="col" class="num">Subtotal</th><th scope="col"><span class="somente-leitor">Ações</span></th></tr></thead>
        <tbody id="corpo-servicos">${servicos || '<tr><td colspan="5">Nenhum serviço lançado.</td></tr>'}</tbody>
      </table></div>
      ${balcao && editavel ? `<form id="form-servico" class="acoes" novalidate>
        <label for="s-desc">Serviço</label><input id="s-desc" name="descricao" required maxlength="200">
        <label for="s-qtd">Qtd.</label><input id="s-qtd" name="quantidade" type="number" step="0.01" min="0.01" value="1" data-tipo="decimal">
        <label for="s-valor">Valor unit. (R$)</label><input id="s-valor" name="valor_unitario" type="number" step="0.01" min="0" data-tipo="decimal" required>
        <button type="submit" class="botao">Adicionar serviço</button></form>` : ''}
    </section>

    <section class="cartao" aria-labelledby="t-pecas">
      <h2 id="t-pecas">Peças</h2>
      <div class="tabela-rolagem"><table>
        <thead><tr><th scope="col">Código</th><th scope="col">Peça</th><th scope="col" class="num">Qtd.</th><th scope="col" class="num">Valor unit.</th><th scope="col" class="num">Subtotal</th><th scope="col"><span class="somente-leitor">Ações</span></th></tr></thead>
        <tbody id="corpo-pecas">${itensPeca || '<tr><td colspan="6">Nenhuma peça lançada.</td></tr>'}</tbody>
      </table></div>
      ${editavel ? `<form id="form-peca-os" class="acoes" novalidate>
        <label for="po-peca">Peça</label><select id="po-peca" name="peca_id" data-tipo="inteiro" required>${opcoes(pecas.itens, null, undefined, (p) => `${p.codigo} — ${p.nome} (estoque: ${p.estoque})`)}</select>
        <label for="po-qtd">Qtd.</label><input id="po-qtd" name="quantidade" type="number" min="1" value="1" data-tipo="inteiro" required>
        <button type="submit" class="botao">Lançar peça</button></form>` : ''}
    </section>

    <section class="cartao" aria-labelledby="t-fin">
      <h2 id="t-fin">Financeiro</h2>
      <dl class="campos">
        <div><dt>Serviços</dt><dd>${esc(moeda(os.valor_servicos))}</dd></div>
        <div><dt>Peças</dt><dd>${esc(moeda(os.valor_pecas))}</dd></div>
        <div><dt>Desconto</dt><dd>${esc(moeda(os.desconto))}</dd></div>
        <div><dt>Total</dt><dd><strong>${esc(moeda(os.valor_total))}</strong></dd></div>
        <div><dt>Pago</dt><dd>${esc(moeda(os.valor_pago))}</dd></div>
        <div><dt>Saldo</dt><dd><strong>${esc(moeda(os.saldo))}</strong></dd></div>
      </dl>
      ${pagamentos ? `<table><caption>Pagamentos</caption><thead><tr><th scope="col">Data</th><th scope="col">Forma</th><th scope="col" class="num">Valor</th></tr></thead><tbody>${pagamentos}</tbody></table>` : ''}
      ${balcao && Number(os.saldo) > 0 && os.status !== 'cancelada'
        ? `<p class="acoes"><a class="botao" href="#/pagamentos?os_id=${esc(os.id)}">Registrar pagamento</a></p>` : ''}
    </section>`);

  const t = ctx.tela;
  const recarregar = async (mensagem) => { ctx.avisar(mensagem); await telaDetalheOs(ctx, id); };

  t.querySelectorAll('button[data-status]').forEach((b) => b.addEventListener('click', async () => {
    const novo = b.dataset.status;
    if (novo === 'cancelada' && !globalThis.confirm?.('Cancelar a OS? As peças voltam ao estoque.')) return;
    try {
      await ctx.api.post(`/api/os/${encodeURIComponent(id)}/status`, { status: novo });
      await recarregar(`Status alterado para ${rotuloStatus(novo)}.`);
    } catch (e) { tratarErro(ctx, e); }
  }));

  // O roteador usa o hash da URL, então "ir até o campo" é feito com foco, não com âncora.
  t.querySelector('#btn-atribuir')?.addEventListener('click', () => {
    const campo = t.querySelector('#d-mec');
    campo?.scrollIntoView?.({ block: 'center' });
    campo?.focus();
  });

  const formDiag = t.querySelector('#form-diagnostico');
  ligarFormulario(ctx, formDiag, async (corpo) => {
    if (!balcao) { corpo = { diagnostico: corpo.diagnostico }; }
    await ctx.api.patch(`/api/os/${encodeURIComponent(id)}`, corpo);
    await recarregar('Ordem de serviço atualizada.');
  });

  const formServico = t.querySelector('#form-servico');
  if (formServico) ligarFormulario(ctx, formServico, async (corpo) => {
    await ctx.api.post(`/api/os/${encodeURIComponent(id)}/servicos`, corpo);
    await recarregar('Serviço adicionado.');
  });

  const formPeca = t.querySelector('#form-peca-os');
  if (formPeca) ligarFormulario(ctx, formPeca, async (corpo) => {
    await ctx.api.post(`/api/os/${encodeURIComponent(id)}/pecas`, corpo);
    await recarregar('Peça lançada e estoque atualizado.');
  });

  t.querySelector('#corpo-servicos').addEventListener('click', async (ev) => {
    const b = ev.target.closest('button[data-acao="remover-servico"]');
    if (!b) return;
    try {
      await ctx.api.del(`/api/os/${encodeURIComponent(id)}/servicos/${encodeURIComponent(b.dataset.id)}`);
      await recarregar('Serviço removido.');
    } catch (e) { tratarErro(ctx, e); }
  });
  t.querySelector('#corpo-pecas').addEventListener('click', async (ev) => {
    const b = ev.target.closest('button[data-acao="remover-peca"]');
    if (!b) return;
    try {
      await ctx.api.del(`/api/os/${encodeURIComponent(id)}/pecas/${encodeURIComponent(b.dataset.id)}`);
      await recarregar('Peça devolvida ao estoque.');
    } catch (e) { tratarErro(ctx, e); }
  });
}

// -----------------------------------------------------------------------------
// Pagamentos
// -----------------------------------------------------------------------------
export async function telaPagamentos(ctx, params) {
  const osId = params.get('os_id') ?? '';
  const de = params.get('de') ?? '';
  const ate = params.get('ate') ?? '';
  const pg = pagina(params);
  const [dados, os] = await Promise.all([
    ctx.api.get('/api/pagamentos' + ctx.api.qs({ os_id: osId, de, ate, pagina: pg, tamanho: TAMANHO_PAGINA })),
    osId ? ctx.api.get(`/api/os/${encodeURIComponent(osId)}`).catch(() => null) : Promise.resolve(null),
  ]);

  const linhas = dados.itens.map((p) => `<tr>
      <td>${esc(dataHora(p.pago_em))}</td><td><a href="#/os/${esc(p.os_id)}">OS ${esc(p.os_id)}</a></td>
      <td>${esc(p.cliente_nome)} (${esc(p.placa)})</td>
      <td>${esc(ROTULOS_FORMA[p.forma] ?? p.forma)}${p.parcelas > 1 ? ` (${esc(p.parcelas)}x)` : ''}</td>
      <td class="num">${esc(moeda(p.valor))}</td><td>${esc(p.registrado_por ?? '—')}</td></tr>`).join('');
  const formas = Object.entries(ROTULOS_FORMA).map(([v, r]) => ({ id: v, nome: r }));

  renderizar(ctx, 'Pagamentos', `
    <section class="cartao" aria-labelledby="t-registrar">
      <h2 id="t-registrar">Registrar pagamento</h2>
      ${os ? `<p>OS ${esc(os.id)} — ${esc(os.cliente.nome)} — total ${esc(moeda(os.valor_total))}, saldo <strong>${esc(moeda(os.saldo))}</strong></p>` : ''}
      <form id="form-pagamento" novalidate><div class="campos">
        <div class="campo"><label for="pg-os">Número da OS *</label><input id="pg-os" name="os_id" type="number" min="1" data-tipo="inteiro" required value="${esc(osId)}"></div>
        <div class="campo"><label for="pg-valor">Valor (R$) *</label><input id="pg-valor" name="valor" type="number" step="0.01" min="0.01" data-tipo="decimal" required value="${esc(os && Number(os.saldo) > 0 ? os.saldo : '')}"></div>
        <div class="campo"><label for="pg-forma">Forma *</label><select id="pg-forma" name="forma" required>${opcoes(formas, 'pix', undefined, undefined, null)}</select></div>
        <div class="campo"><label for="pg-parc">Parcelas</label><input id="pg-parc" name="parcelas" type="number" min="1" max="12" value="1" data-tipo="inteiro" aria-describedby="pg-parc-dica"><span id="pg-parc-dica" class="dica">Parcelamento só no cartão de crédito.</span></div>
        <div class="campo"><label for="pg-obs">Observação</label><input id="pg-obs" name="observacao" maxlength="250"></div>
      </div><div class="acoes"><button type="submit" class="botao">Registrar</button></div></form>
    </section>
    <form id="form-filtro" class="cartao acoes" role="search">
      <label for="f-de">De</label><input id="f-de" name="de" type="date" value="${esc(de)}">
      <label for="f-ate">Até</label><input id="f-ate" name="ate" type="date" value="${esc(ate)}">
      <label for="f-os">OS</label><input id="f-os" name="os_id" type="number" min="1" value="${esc(osId)}">
      <button type="submit" class="botao">Filtrar</button>
    </form>
    <div class="tabela-rolagem"><table>
      <caption>Pagamentos registrados</caption>
      <thead><tr><th scope="col">Data</th><th scope="col">OS</th><th scope="col">Cliente</th><th scope="col">Forma</th><th scope="col" class="num">Valor</th><th scope="col">Registrado por</th></tr></thead>
      <tbody>${linhas || '<tr><td colspan="6">Nenhum pagamento no período.</td></tr>'}</tbody>
    </table></div>
    ${paginacao(dados.total, pg, 'pagamentos', { os_id: osId, de, ate })}`);

  ctx.tela.querySelector('#form-filtro').addEventListener('submit', (ev) => {
    ev.preventDefault();
    ctx.navegar(`#/pagamentos${ctx.api.qs(lerFormulario(ev.target))}`);
  });
  ligarFormulario(ctx, ctx.tela.querySelector('#form-pagamento'), async (corpo) => {
    const r = await ctx.api.post('/api/pagamentos', corpo);
    ctx.avisar(`Pagamento nº ${r.id} registrado.`);
    await telaPagamentos(ctx, params);
  });
}

// -----------------------------------------------------------------------------
// Faturamento e relatórios
// -----------------------------------------------------------------------------
export async function telaFaturamento(ctx, params) {
  const hoje = hojeIso();
  const ate = params.get('ate') || hoje;
  const de = params.get('de') || `${ate.slice(0, 8)}01`;
  const [diario, mensal, critico] = await Promise.all([
    ctx.api.get('/api/relatorios/faturamento' + ctx.api.qs({ de, ate })),
    ctx.api.get('/api/relatorios/faturamento/mensal?meses=12'),
    ctx.api.get('/api/relatorios/estoque-critico'),
  ]);

  const formas = Object.entries(diario.por_forma ?? {}).map(([f, v]) =>
    `<tr><th scope="row">${esc(ROTULOS_FORMA[f] ?? f)}</th><td class="num">${esc(moeda(v))}</td></tr>`).join('');
  const dias = (diario.dias ?? []).map((d) =>
    `<tr><td>${esc(data(d.dia))}</td><td class="num">${esc(numero(d.qtd_os))}</td><td class="num">${esc(numero(d.qtd_pagamentos))}</td><td class="num">${esc(moeda(d.total))}</td></tr>`).join('');
  const meses = mensal.map((m) =>
    `<tr><td>${esc(data(m.mes).slice(3))}</td><td class="num">${esc(numero(m.qtd_os))}</td><td class="num">${esc(moeda(m.ticket_medio))}</td><td class="num">${esc(moeda(m.total))}</td></tr>`).join('');
  const criticas = critico.map((p) =>
    `<tr><td>${esc(p.codigo)}</td><td>${esc(p.nome)}</td><td class="num">${esc(numero(p.estoque))}</td><td class="num">${esc(numero(p.estoque_minimo))}</td><td class="num">${esc(numero(p.sugestao_compra))}</td><td class="num">${esc(moeda(p.custo_reposicao))}</td></tr>`).join('');

  renderizar(ctx, 'Faturamento', `
    <form id="form-periodo" class="cartao acoes">
      <label for="fat-de">De</label><input id="fat-de" name="de" type="date" value="${esc(de)}" required>
      <label for="fat-ate">Até</label><input id="fat-ate" name="ate" type="date" value="${esc(ate)}" required>
      <button type="submit" class="botao">Atualizar</button>
      <button type="button" class="botao secundario" id="btn-imprimir">Imprimir</button>
    </form>
    <section class="grade" aria-label="Totais do período">
      <div class="cartao indicador"><span class="valor">${esc(moeda(diario.total))}</span><span class="rotulo">Faturado de ${esc(data(de))} a ${esc(data(ate))}</span></div>
      <div class="cartao indicador"><span class="valor">${esc(numero(diario.qtd_pagamentos))}</span><span class="rotulo">Pagamentos recebidos</span></div>
    </section>
    <section class="cartao" aria-labelledby="t-forma"><h2 id="t-forma">Por forma de pagamento</h2>
      <table><thead><tr><th scope="col">Forma</th><th scope="col" class="num">Total</th></tr></thead><tbody>${formas}</tbody></table></section>
    <section class="cartao" aria-labelledby="t-dias"><h2 id="t-dias">Por dia</h2>
      <div class="tabela-rolagem"><table><thead><tr><th scope="col">Dia</th><th scope="col" class="num">OS</th><th scope="col" class="num">Pagamentos</th><th scope="col" class="num">Total</th></tr></thead>
      <tbody>${dias || '<tr><td colspan="4">Sem pagamentos no período.</td></tr>'}</tbody></table></div></section>
    <section class="cartao" aria-labelledby="t-meses"><h2 id="t-meses">Últimos 12 meses</h2>
      <div class="tabela-rolagem"><table><thead><tr><th scope="col">Mês</th><th scope="col" class="num">OS pagas</th><th scope="col" class="num">Ticket médio</th><th scope="col" class="num">Total</th></tr></thead>
      <tbody>${meses || '<tr><td colspan="4">Sem dados.</td></tr>'}</tbody></table></div></section>
    <section class="cartao" aria-labelledby="t-critico"><h2 id="t-critico">Estoque crítico</h2>
      <div class="tabela-rolagem"><table><thead><tr><th scope="col">Código</th><th scope="col">Peça</th><th scope="col" class="num">Estoque</th><th scope="col" class="num">Mínimo</th><th scope="col" class="num">Sugestão de compra</th><th scope="col" class="num">Custo estimado</th></tr></thead>
      <tbody>${criticas || '<tr><td colspan="6">Nenhuma peça abaixo do mínimo.</td></tr>'}</tbody></table></div></section>`);

  ctx.tela.querySelector('#form-periodo').addEventListener('submit', (ev) => {
    ev.preventDefault();
    ctx.navegar(`#/faturamento${ctx.api.qs(lerFormulario(ev.target))}`);
  });
  ctx.tela.querySelector('#btn-imprimir').addEventListener('click', () => globalThis.print?.());
}

// -----------------------------------------------------------------------------
// Ponto: "Meu ponto" (qualquer perfil) e "Controle de ponto" (admin)
// -----------------------------------------------------------------------------
function textoSituacao(m) {
  if (m.situacao === 'atrasado') return `${m.diferenca_min} min de atraso`;
  if (m.situacao === 'antecipado') return `${-m.diferenca_min} min antes do horário`;
  return 'No horário';
}

export async function telaMeuPonto(ctx, hojeJaCarregado = null) {
  const hoje = hojeJaCarregado ?? await ctx.api.get('/api/ponto/hoje');
  const j = hoje.jornada ?? {};
  const porTipo = Object.fromEntries((hoje.marcacoes ?? []).map((m) => [m.tipo, m]));

  const linhas = ORDEM_PONTO.map((tipo) => {
    const m = porTipo[tipo];
    return `<tr>
      <th scope="row">${esc(ROTULOS_PONTO[tipo])}</th>
      <td>${esc(j[tipo])}</td>
      <td>${m ? `<strong>${esc(m.hora)}</strong>${m.origem === 'ajuste' ? ' <span class="dica">(ajuste do admin)</span>' : ''}` : '<span class="dica">não registrada</span>'}</td>
      <td>${m ? `<span class="selo ${m.situacao === 'no_horario' ? 'selo-concluida' : 'selo-atraso'}">${esc(textoSituacao(m))}</span>` : ''}</td>
    </tr>`;
  }).join('');

  renderizar(ctx, 'Meu ponto', `
    <section class="cartao" aria-labelledby="t-hoje">
      <h2 id="t-hoje">Hoje, ${esc(data(hoje.data))}</h2>
      <p>Ponto de <strong id="ponto-nome">${esc(ctx.usuario?.nome)}</strong>
        <span class="dica">(não é você? use "Sair" no topo e entre com o seu usuário)</span></p>
      <p>Jornada: ${esc(j.entrada)}–${esc(j.saida_almoco)} e ${esc(j.volta_almoco)}–${esc(j.saida)}
         <span class="dica">(tolerância de ${esc(j.tolerancia_minutos)} min por marcação)</span></p>
      ${hoje.proxima
        ? `<form id="form-ponto" class="acoes" novalidate>
             <label for="mp-pin">Seu PIN de ponto</label>
             <input id="mp-pin" name="pin" type="password" inputmode="numeric" autocomplete="off" maxlength="6" required>
             <button type="submit" class="botao" id="btn-ponto" data-tipo="${esc(hoje.proxima)}">Registrar ${esc(ROTULOS_PONTO[hoje.proxima].toLowerCase())}</button>
           </form>
           <p class="dica">Vale o horário do servidor no momento do clique (agora: ${esc(hoje.agora)}).</p>`
        : '<p><strong>Jornada de hoje encerrada.</strong></p>'}
      <div class="tabela-rolagem"><table>
        <caption>Marcações de hoje</caption>
        <thead><tr><th scope="col">Marcação</th><th scope="col">Prevista</th><th scope="col">Registrada</th><th scope="col">Situação</th></tr></thead>
        <tbody>${linhas}</tbody>
      </table></div>
    </section>`);

  const form = ctx.tela.querySelector('#form-ponto');
  form?.addEventListener('submit', async (ev) => {
    ev.preventDefault();
    const botao = form.querySelector('#btn-ponto');
    const campoPin = form.querySelector('#mp-pin');
    const tipo = botao.dataset.tipo;
    const pin = campoPin.value.trim();
    mostrarErros(form, null);
    if (!/^\d{4,6}$/.test(pin)) { mostrarErros(form, { pin: ['Digite o seu PIN de ponto (4 a 6 números).'] }); return; }
    if (tipo === 'saida' && !globalThis.confirm?.('Registrar a saída e encerrar a jornada de hoje?')) return;
    botao.disabled = true;
    try {
      const novo = await ctx.api.post('/api/ponto', { tipo, origem: 'painel', pin });
      const m = (novo.marcacoes ?? []).find((x) => x.tipo === tipo);
      await telaMeuPonto(ctx, novo);
      ctx.avisar(`${ROTULOS_PONTO[tipo]} de ${ctx.usuario?.nome ?? ''} registrada às ${m?.hora ?? '?'}${m && m.situacao !== 'no_horario' ? ` — ${textoSituacao(m)}` : ''}.`);
    } catch (e) {
      botao.disabled = false;
      campoPin.value = '';
      // PIN incorreto, sem PIN ou bloqueado: mensagem junto do campo, sem redesenhar a tela.
      if (e?.campos?.pin || e?.status === 429) {
        mostrarErros(form, e.campos ?? { pin: [e.message] });
        ctx.avisar(e.message, true);
        return;
      }
      tratarErro(ctx, e);
      if (e?.status !== 401) await telaMeuPonto(ctx).catch(() => {});
    }
  });
}

// -----------------------------------------------------------------------------
// Equipe (admin): cadastro, senha, PIN de ponto e desativação
// -----------------------------------------------------------------------------
const ROTULOS_PERFIL = Object.freeze({ admin: 'Administrador', atendente: 'Atendente', mecanico: 'Mecânico' });

function situacaoPin(u) {
  if (u.pin_bloqueado_ate) return `<span class="selo selo-atraso">Bloqueado até ${esc(dataHora(u.pin_bloqueado_ate).split(', ')[1] ?? '')}</span>`;
  if (u.tem_pin) return '<span class="selo selo-concluida">Cadastrado</span>';
  return '<span class="selo selo-sem-mecanico">Sem PIN</span>';
}

export async function telaFuncionarios(ctx) {
  const usuarios = await ctx.api.get('/api/usuarios?ativos=false');
  const porId = new Map(usuarios.map((u) => [String(u.id), u]));
  const perfis = Object.entries(ROTULOS_PERFIL).map(([id, nome]) => ({ id, nome }));

  const linhas = usuarios.map((u) => `<tr>
      <th scope="row">${esc(nomeExibicao(u))}</th>
      <td>${esc(u.email)}</td>
      <td>${esc(ROTULOS_PERFIL[u.perfil] ?? u.perfil)}</td>
      <td>${u.ativo ? 'Ativo' : '<span class="selo selo-cancelada">Inativo</span>'}</td>
      <td>${situacaoPin(u)}</td>
      <td><button type="button" class="botao secundario" data-acao="editar" data-id="${esc(u.id)}">Editar <span class="somente-leitor">${esc(nomeExibicao(u))}</span></button></td>
    </tr>`).join('');

  renderizar(ctx, 'Equipe', `
    <p class="acoes"><button type="button" class="botao" id="btn-novo">Novo cadastro</button></p>
    <section id="secao-funcionario" class="cartao" aria-labelledby="titulo-form-funcionario" hidden>
      <h2 id="titulo-form-funcionario">Cadastro</h2>
      <form id="form-funcionario" novalidate><div class="campos">
        <div class="campo"><label for="fu-nome">Nome civil *</label><input id="fu-nome" name="nome" required maxlength="120" autocomplete="off" aria-describedby="fu-nome-dica">
          <span id="fu-nome-dica" class="dica">Como consta no documento. Só aparece neste cadastro.</span></div>
        <div class="campo"><label for="fu-nome-social">Nome social (opcional)</label><input id="fu-nome-social" name="nome_social" maxlength="120" autocomplete="off" aria-describedby="fu-nome-social-dica">
          <span id="fu-nome-social-dica" class="dica">Se preenchido, é o nome usado no sistema, no app e no ponto.</span></div>
        <div class="campo"><label for="fu-email">E-mail (login) *</label><input id="fu-email" name="email" type="email" required maxlength="160" autocomplete="off"></div>
        <div class="campo"><label for="fu-perfil">Perfil *</label><select id="fu-perfil" name="perfil" required>${opcoes(perfis, 'mecanico', undefined, undefined, null)}</select></div>
        <div class="campo"><label for="fu-senha">Senha <span id="fu-senha-obrig">*</span></label>
          <input id="fu-senha" name="senha" type="password" autocomplete="new-password" maxlength="128" aria-describedby="fu-senha-dica">
          <span id="fu-senha-dica" class="dica">10 a 128 caracteres, com letras e números.</span></div>
        <div class="campo"><label for="fu-pin">PIN de ponto</label>
          <input id="fu-pin" name="pin" type="password" inputmode="numeric" autocomplete="off" maxlength="6" aria-describedby="fu-pin-dica">
          <span id="fu-pin-dica" class="dica">4 a 6 números, sem todos iguais. Definir um PIN novo também desbloqueia o ponto.</span></div>
        <div class="campo"><label><input id="fu-ativo" name="ativo" type="checkbox" checked> Ativo</label></div>
      </div>
      <div class="acoes"><button type="submit" class="botao">Salvar</button><button type="button" class="botao secundario" id="btn-cancelar">Cancelar</button></div>
      </form>
    </section>
    <div class="tabela-rolagem"><table>
      <caption>Pessoas da equipe com acesso ao sistema</caption>
      <thead><tr><th scope="col">Nome</th><th scope="col">E-mail</th><th scope="col">Perfil</th><th scope="col">Situação</th><th scope="col">PIN de ponto</th><th scope="col">Ações</th></tr></thead>
      <tbody>${linhas || '<tr><td colspan="6">Ninguém cadastrado.</td></tr>'}</tbody>
    </table></div>`);

  const t = ctx.tela;
  const secao = t.querySelector('#secao-funcionario');
  const form = t.querySelector('#form-funcionario');
  const abrir = (u) => {
    abrirFormulario(secao, form, u ? {
      id: u.id, nome: u.nome, nome_social: u.nome_social, email: u.email, perfil: u.perfil, ativo: u.ativo,
    } : null);
    form.elements.namedItem('ativo').checked = u ? Boolean(u.ativo) : true;
    t.querySelector('#titulo-form-funcionario').textContent = u ? `Editar: ${nomeExibicao(u)}` : 'Novo cadastro';
    // Na edição, senha e PIN são opcionais: em branco mantém os atuais.
    t.querySelector('#fu-senha-obrig').hidden = Boolean(u);
    t.querySelector('#fu-senha-dica').textContent = u
      ? 'Deixe em branco para manter a senha atual.' : '10 a 128 caracteres, com letras e números.';
    t.querySelector('#fu-pin-dica').textContent = u
      ? 'Deixe em branco para manter o PIN atual. Um PIN novo também desbloqueia o ponto.'
      : '4 a 6 números, sem todos iguais. Necessário para bater ponto.';
  };

  t.querySelector('#btn-novo').addEventListener('click', () => abrir(null));
  t.querySelector('#btn-cancelar').addEventListener('click', () => { secao.hidden = true; });
  t.querySelector('tbody').addEventListener('click', (ev) => {
    const b = ev.target.closest('button[data-acao="editar"]');
    if (b) abrir(porId.get(b.dataset.id));
  });

  ligarFormulario(ctx, form, async (corpo) => {
    const id = form.dataset.id;
    if (id) await ctx.api.put(`/api/usuarios/${encodeURIComponent(id)}`, corpo);
    else await ctx.api.post('/api/usuarios', corpo);
    ctx.avisar(id ? 'Cadastro atualizado.' : `Cadastro de ${corpo.nome_social ?? corpo.nome} criado.`);
    await telaFuncionarios(ctx);
  });
}

/** Célula de horário no relatório: hora, desvio destacado e marca de ajuste. */
function celulaPonto(dia, tipo) {
  const hora = dia[tipo];
  if (!hora) return '<span class="dica">—</span>';
  let desvio = '';
  if (tipo === 'entrada' && dia.atraso_entrada_min > 0) {
    desvio = ` <span class="selo selo-atraso">+${esc(dia.atraso_entrada_min)} min<span class="somente-leitor"> de atraso</span></span>`;
  } else if (tipo === 'volta_almoco' && dia.atraso_volta_almoco_min > 0) {
    desvio = ` <span class="selo selo-atraso">+${esc(dia.atraso_volta_almoco_min)} min<span class="somente-leitor"> de atraso</span></span>`;
  } else if (tipo === 'saida' && dia.saida_antecipada_min > 0) {
    desvio = ` <span class="selo selo-atraso">−${esc(dia.saida_antecipada_min)} min<span class="somente-leitor"> antes do horário</span></span>`;
  }
  const ajuste = (dia.tipos_ajustados ?? []).includes(tipo) ? ' <span class="dica">(ajuste)</span>' : '';
  return `${esc(hora)}${desvio}${ajuste}`;
}

function situacaoDia(dia, hoje) {
  const itens = [];
  if (dia.atraso_entrada_min > 0) itens.push(`Atraso na entrada (${dia.atraso_entrada_min} min)`);
  if (dia.atraso_volta_almoco_min > 0) itens.push(`Atraso na volta do almoço (${dia.atraso_volta_almoco_min} min)`);
  if (dia.saida_antecipada_min > 0) itens.push(`Saída antecipada (${dia.saida_antecipada_min} min)`);
  if (!dia.completo && dia.data < hoje) itens.push('Marcações incompletas');
  if (!dia.completo && dia.data >= hoje) itens.push('Em andamento');
  return itens.length ? itens.join('; ') : 'Regular';
}

export async function telaControlePonto(ctx, params) {
  const hoje = hojeIso();
  const ate = params.get('ate') || hoje;
  const de = params.get('de') || `${ate.slice(0, 8)}01`;
  const usuarioId = params.get('usuario_id') ?? '';
  const irregulares = params.get('somente_irregulares') === 'true';
  const [rel, usuarios] = await Promise.all([
    ctx.api.get('/api/ponto/relatorio' + ctx.api.qs({ de, ate, usuario_id: usuarioId, somente_irregulares: irregulares ? 'true' : '' })),
    ctx.api.get('/api/usuarios?ativos=false'),
  ]);
  const j = rel.jornada ?? {};
  const tiposOpcoes = ORDEM_PONTO.map((t) => ({ id: t, nome: ROTULOS_PONTO[t] }));

  const resumo = (rel.resumo ?? []).map((r) => `<tr>
      <th scope="row">${esc(r.nome)}</th>
      <td class="num">${esc(numero(r.dias))}</td>
      <td class="num">${r.dias_com_atraso > 0 ? `<span class="selo selo-atraso">${esc(numero(r.dias_com_atraso))}</span>` : '0'}</td>
      <td class="num">${esc(horasMinutos(r.minutos_atraso))}</td>
      <td class="num">${esc(numero(r.dias_saida_antecipada))}</td>
      <td class="num">${esc(numero(r.dias_incompletos))}</td>
      <td class="num">${esc(horasMinutos(r.minutos_trabalhados))}</td></tr>`).join('');

  const dias = (rel.dias ?? []).map((d) => `<tr${d.atrasado ? ' class="linha-atraso"' : ''}>
      <td>${esc(data(d.data))}</td>
      <th scope="row">${esc(d.nome)}</th>
      <td>${celulaPonto(d, 'entrada')}</td>
      <td>${celulaPonto(d, 'saida_almoco')}</td>
      <td>${celulaPonto(d, 'volta_almoco')}</td>
      <td>${celulaPonto(d, 'saida')}</td>
      <td class="num">${esc(horasMinutos(d.minutos_trabalhados))}</td>
      <td>${esc(situacaoDia(d, hoje))}</td></tr>`).join('');

  renderizar(ctx, 'Controle de ponto', `
    <form id="form-filtro" class="cartao acoes" role="search">
      <label for="cp-de">De</label><input id="cp-de" name="de" type="date" value="${esc(de)}" required>
      <label for="cp-ate">Até</label><input id="cp-ate" name="ate" type="date" value="${esc(ate)}" max="${esc(hoje)}" required>
      <label for="cp-usuario">Pessoa</label><select id="cp-usuario" name="usuario_id">${opcoes(usuarios, usuarioId, undefined, undefined, 'Todos')}</select>
      <label for="cp-irregulares"><input id="cp-irregulares" name="somente_irregulares" type="checkbox"${irregulares ? ' checked' : ''}> Só atrasos e irregularidades</label>
      <button type="submit" class="botao">Filtrar</button>
      <button type="button" class="botao secundario" id="btn-imprimir">Imprimir</button>
    </form>
    <p class="dica">Jornada atual: ${esc(j.entrada)}–${esc(j.saida_almoco)} e ${esc(j.volta_almoco)}–${esc(j.saida)}, tolerância de ${esc(j.tolerancia_minutos)} min por marcação.
      O horário previsto de cada dia é o da jornada vigente quando o ponto foi batido.</p>

    <section class="cartao" aria-labelledby="t-resumo-ponto">
      <h2 id="t-resumo-ponto">Resumo por pessoa (${esc(data(de))} a ${esc(data(ate))})</h2>
      <div class="tabela-rolagem"><table>
        <thead><tr><th scope="col">Nome</th><th scope="col" class="num">Dias com registro</th><th scope="col" class="num">Dias com atraso</th>
          <th scope="col" class="num">Total de atraso</th><th scope="col" class="num">Saídas antecipadas</th><th scope="col" class="num">Dias incompletos</th>
          <th scope="col" class="num">Horas trabalhadas</th></tr></thead>
        <tbody>${resumo || '<tr><td colspan="7">Nenhuma marcação no período.</td></tr>'}</tbody>
      </table></div>
    </section>

    <section class="cartao" aria-labelledby="t-dias-ponto">
      <h2 id="t-dias-ponto">Marcações por dia${irregulares ? ' (só irregulares)' : ''}</h2>
      <div class="tabela-rolagem"><table>
        <thead><tr><th scope="col">Data</th><th scope="col">Nome</th><th scope="col">Entrada</th><th scope="col">Saída almoço</th>
          <th scope="col">Volta almoço</th><th scope="col">Saída</th><th scope="col" class="num">Trabalhado</th><th scope="col">Situação</th></tr></thead>
        <tbody>${dias || '<tr><td colspan="8">Nenhum registro no período.</td></tr>'}</tbody>
      </table></div>
    </section>

    <section class="cartao" aria-labelledby="t-ajuste">
      <h2 id="t-ajuste">Incluir marcação esquecida</h2>
      <p class="dica">Marcações não podem ser alteradas nem apagadas. Um esquecimento é corrigido incluindo a marcação, com justificativa; ela aparece como "ajuste".</p>
      <form id="form-ajuste" novalidate><div class="campos">
        <div class="campo"><label for="aj-usuario">Pessoa *</label><select id="aj-usuario" name="usuario_id" data-tipo="inteiro" required>${opcoes(usuarios, usuarioId)}</select></div>
        <div class="campo"><label for="aj-data">Data *</label><input id="aj-data" name="data" type="date" max="${esc(hoje)}" required></div>
        <div class="campo"><label for="aj-tipo">Marcação *</label><select id="aj-tipo" name="tipo" required>${opcoes(tiposOpcoes, null)}</select></div>
        <div class="campo"><label for="aj-hora">Horário *</label><input id="aj-hora" name="hora" type="time" required></div>
      </div>
      <div class="campo"><label for="aj-just">Justificativa *</label><textarea id="aj-just" name="justificativa" maxlength="300" required></textarea></div>
      <div class="acoes"><button type="submit" class="botao">Incluir marcação</button></div></form>
    </section>

    <section class="cartao" aria-labelledby="t-jornada">
      <h2 id="t-jornada">Jornada padrão</h2>
      <p class="dica">A mudança vale para as próximas marcações; as já registradas mantêm o horário previsto da época.</p>
      <form id="form-jornada" novalidate><div class="campos">
        <div class="campo"><label for="jo-entrada">Entrada</label><input id="jo-entrada" name="entrada" type="time" value="${esc(j.entrada)}" required></div>
        <div class="campo"><label for="jo-saida-almoco">Saída para almoço</label><input id="jo-saida-almoco" name="saida_almoco" type="time" value="${esc(j.saida_almoco)}" required></div>
        <div class="campo"><label for="jo-volta-almoco">Volta do almoço</label><input id="jo-volta-almoco" name="volta_almoco" type="time" value="${esc(j.volta_almoco)}" required></div>
        <div class="campo"><label for="jo-saida">Saída</label><input id="jo-saida" name="saida" type="time" value="${esc(j.saida)}" required></div>
        <div class="campo"><label for="jo-tolerancia">Tolerância (min)</label><input id="jo-tolerancia" name="tolerancia_minutos" type="number" min="0" max="30" data-tipo="inteiro" value="${esc(j.tolerancia_minutos)}" required></div>
      </div>
      <div class="acoes"><button type="submit" class="botao">Salvar jornada</button></div></form>
    </section>`);

  const t = ctx.tela;
  t.querySelector('#form-filtro').addEventListener('submit', (ev) => {
    ev.preventDefault();
    const f = lerFormulario(ev.target);
    f.somente_irregulares = f.somente_irregulares ? 'true' : '';
    ctx.navegar(`#/controle-ponto${ctx.api.qs(f)}`);
  });
  t.querySelector('#btn-imprimir').addEventListener('click', () => globalThis.print?.());
  ligarFormulario(ctx, t.querySelector('#form-ajuste'), async (corpo) => {
    await ctx.api.post('/api/ponto/ajustes', corpo);
    ctx.avisar('Marcação incluída como ajuste.');
    await telaControlePonto(ctx, params);
  });
  ligarFormulario(ctx, t.querySelector('#form-jornada'), async (corpo) => {
    await ctx.api.put('/api/ponto/jornada', corpo);
    ctx.avisar('Jornada atualizada. Vale para as próximas marcações.');
    await telaControlePonto(ctx, params);
  });
}
