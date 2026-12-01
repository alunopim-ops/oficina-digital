// =============================================================================
// Teste de ponta a ponta: API real + PostgreSQL real.
// Pré-requisito: banco recém-criado com db/init (inclusive o seed) e a API no ar
// conectada como oficina_api. Não usa dependências (Node 20+).
// Uso: node backend/tests/e2e/fluxo-completo.mjs http://127.0.0.1:5090
// Executar só uma vez por banco novo: o fluxo cria registros e conta com o seed.
// =============================================================================
import { randomUUID } from 'node:crypto';

const BASE = (process.argv[2] ?? 'http://127.0.0.1:5090').replace(/\/$/, '');
const SENHA_DEMO = 'senhaforte123';
// Papel de login usado pela API no banco (padrão do projeto: oficina_api).
const PAPEL_DB = process.env.E2E_PAPEL_DB ?? 'oficina_api';
let aprovadas = 0;
const falhas = [];
let secao = '';

function verificar(condicao, descricao, detalhe) {
  if (condicao) { aprovadas++; console.log(`  ok - ${descricao}`); return true; }
  const msg = `${secao}: ${descricao}${detalhe === undefined ? '' : ` → ${typeof detalhe === 'string' ? detalhe : JSON.stringify(detalhe)}`}`;
  falhas.push(msg);
  console.log(`  FALHOU - ${descricao}${detalhe === undefined ? '' : `\n           ${typeof detalhe === 'string' ? detalhe : JSON.stringify(detalhe).slice(0, 400)}`}`);
  return false;
}

/** Interrompe o fluxo quando um passo do qual os seguintes dependem falha. */
function exigir(condicao, descricao, detalhe) {
  if (!verificar(condicao, descricao, detalhe)) throw new Error(`Passo essencial falhou: ${descricao}`);
}

function titulo(t) { secao = t; console.log(`\n== ${t}`); }

async function req(token, metodo, caminho, corpo) {
  const headers = { Accept: 'application/json' };
  if (corpo !== undefined) headers['Content-Type'] = 'application/json';
  if (token) headers.Authorization = `Bearer ${token}`;
  const r = await fetch(BASE + caminho, { method: metodo, headers, body: corpo === undefined ? undefined : JSON.stringify(corpo) });
  const texto = await r.text();
  let json = null;
  try { json = texto ? JSON.parse(texto) : null; } catch { /* não é JSON */ }
  return { status: r.status, json, texto, headers: r.headers };
}

async function login(email, senha = SENHA_DEMO) { return req(null, 'POST', '/api/auth/login', { email, senha }); }

async function principal() {
  // ---------------------------------------------------------------------------
  titulo('Saúde');
  const pronto = await req(null, 'GET', '/health/ready');
  exigir(pronto.status === 200 && pronto.json?.status === 'ok', '/health/ready = 200 com o banco no ar', pronto.texto);

  // ---------------------------------------------------------------------------
  titulo('Login (seed)');
  const lAdmin = await login('admin@oficina.local');
  const lAtd = await login('Atendente@Oficina.local'); // e-mail normalizado
  const lMec = await login('mecanico@oficina.local');
  exigir(lAdmin.status === 200 && lAtd.status === 200 && lMec.status === 200, 'os 3 usuários do seed entram com a senha de demonstração',
    [lAdmin.status, lAtd.status, lMec.status]);
  const admin = lAdmin.json.token, atd = lAtd.json.token, mec = lMec.json.token;
  verificar(lMec.json.usuario.perfil === 'mecanico', 'perfil vem no login');
  const errada = await login('admin@oficina.local', 'senhaerrada123');
  const inexistente = await login('ninguem@oficina.local', 'senhaerrada123');
  verificar(errada.status === 401 && inexistente.status === 401 && errada.json?.detail === inexistente.json?.detail,
    'senha errada e e-mail inexistente dão o mesmo 401 (não revela quais e-mails existem)', [errada.json?.detail, inexistente.json?.detail]);
  const euMec = await req(mec, 'GET', '/api/auth/eu');
  const mecId = euMec.json?.id;
  exigir(euMec.status === 200 && mecId > 0, '/api/auth/eu identifica o mecânico', euMec.texto);

  // ---------------------------------------------------------------------------
  titulo('Clientes');
  const novoCli = await req(atd, 'POST', '/api/clientes', {
    nome: '  Carlos Eduardo Souza ', tipo_pessoa: 'f', documento: '987.654.321-00',
    telefone: '(11) 99876-5432', email: ' Carlos@Exemplo.com ',
  });
  exigir(novoCli.status === 201 && novoCli.json?.id > 0, 'atendente cadastra cliente (201)', novoCli.texto);
  const cliId = novoCli.json.id;
  const cli = await req(atd, 'GET', `/api/clientes/${cliId}`);
  verificar(cli.json?.documento === '98765432100' && cli.json?.telefone === '11998765432' && cli.json?.email === 'carlos@exemplo.com'
    && cli.json?.nome === 'Carlos Eduardo Souza' && cli.json?.tipo_pessoa === 'F', 'dados gravados normalizados', cli.json);
  const dup = await req(atd, 'POST', '/api/clientes', { nome: 'Outro Nome', tipo_pessoa: 'F', documento: '98765432100' });
  verificar(dup.status === 409 && dup.json?.detail === 'Já existe um cliente com este CPF/CNPJ.', 'CPF duplicado → 409 com mensagem amigável (23505)', dup.texto);
  const cpfRuim = await req(atd, 'POST', '/api/clientes', { nome: 'Fulano de Tal', tipo_pessoa: 'F', documento: '123.456.789-00' });
  verificar(cpfRuim.status === 400 && cpfRuim.json?.errors?.documento?.[0] === 'CPF inválido.', 'CPF inválido → 400 com erro no campo', cpfRuim.texto);
  const busca = await req(atd, 'GET', '/api/clientes?busca=eduardo');
  verificar(busca.json?.itens?.some((c) => c.id === cliId), 'busca por parte do nome (pg_trgm) encontra o cliente', busca.json);
  const buscaDoc = await req(atd, 'GET', `/api/clientes?busca=${encodeURIComponent('987.654.321-00')}`);
  verificar(buscaDoc.json?.total === 1 && buscaDoc.json.itens[0].id === cliId, 'busca por CPF formatado encontra o cliente', buscaDoc.json);
  const buscaCuringa = await req(atd, 'GET', `/api/clientes?busca=${encodeURIComponent("%_' OR 1=1 --")}`);
  verificar(buscaCuringa.status === 200 && buscaCuringa.json?.total === 0, 'curingas e SQL na busca são tratados como texto', buscaCuringa.json);
  const alt = await req(atd, 'PUT', `/api/clientes/${cliId}`, {
    nome: 'Carlos Eduardo Souza', tipo_pessoa: 'F', documento: '98765432100', telefone: '1133334444', email: 'carlos@exemplo.com',
  });
  verificar(alt.status === 204, 'atendente altera cliente (204)', alt.texto);
  const delAtd = await req(atd, 'DELETE', `/api/clientes/${cliId}`);
  verificar(delAtd.status === 403, 'atendente não exclui cliente (403)', delAtd.status);
  const cnpjAlfa = await req(atd, 'POST', '/api/clientes', { nome: 'Empresa Duplicada', tipo_pessoa: 'J', documento: '12.ABC.345/01DE-35' });
  verificar(cnpjAlfa.status === 409, 'CNPJ alfanumérico do seed é reconhecido como duplicado', cnpjAlfa.texto);

  // ---------------------------------------------------------------------------
  titulo('Veículos');
  const novoVei = await req(atd, 'POST', '/api/veiculos', { cliente_id: cliId, placa: 'qwe-4r56', marca: 'Honda', modelo: 'Civic', ano: 2018, km: 50000 });
  exigir(novoVei.status === 201, 'atendente cadastra veículo (201)', novoVei.texto);
  const veiId = novoVei.json.id;
  const veis = await req(atd, 'GET', `/api/veiculos?cliente_id=${cliId}`);
  verificar(veis.json?.itens?.[0]?.placa === 'QWE4R56', 'placa gravada normalizada (QWE4R56)', veis.json);
  const kmMenor = await req(atd, 'PUT', `/api/veiculos/${veiId}`, { cliente_id: cliId, placa: 'QWE4R56', marca: 'Honda', modelo: 'Civic', ano: 2018, km: 40000 });
  verificar(kmMenor.status === 400 && /não pode diminuir/.test(kmMenor.json?.detail ?? ''), 'reduzir km → 400 (trigger km_veiculo, P0001)', kmMenor.texto);
  const placaDup = await req(atd, 'POST', '/api/veiculos', { cliente_id: cliId, placa: 'BRA2E19', marca: 'VW', modelo: 'Gol' });
  verificar(placaDup.status === 409 && placaDup.json?.detail === 'Já existe um veículo com esta placa.', 'placa duplicada → 409', placaDup.texto);

  // ---------------------------------------------------------------------------
  titulo('Peças e estoque');
  const novaPeca = await req(atd, 'POST', '/api/pecas', {
    codigo: 'e2e-filtro-ar', nome: 'Filtro de ar E2E', preco_custo: 20, preco_venda: 45.5, estoque: 5, estoque_minimo: 2,
  });
  exigir(novaPeca.status === 201, 'atendente cadastra peça (201)', novaPeca.texto);
  const pecaId = novaPeca.json.id;
  const comEstoque = await req(atd, 'PUT', `/api/pecas/${pecaId}`, { codigo: 'E2E-FILTRO-AR', nome: 'Filtro de ar E2E', preco_custo: 20, preco_venda: 45.5, estoque: 99, estoque_minimo: 2 });
  verificar(comEstoque.status === 400 && comEstoque.json?.errors?.estoque, 'edição não altera estoque diretamente (400)', comEstoque.texto);
  const entrada = await req(atd, 'POST', `/api/pecas/${pecaId}/entrada`, { quantidade: 3 });
  verificar(entrada.status === 200 && entrada.json?.estoque === 8, 'entrada de 3 unidades → estoque 8 (sp_entrada_estoque)', entrada.json);
  const pecasMec = await req(mec, 'GET', '/api/pecas?busca=filtro');
  verificar(pecasMec.status === 200 && pecasMec.json.itens.some((p) => p.id === pecaId), 'mecânico consulta peças');
  const pecaMec = await req(mec, 'POST', '/api/pecas', { codigo: 'X-1', nome: 'Peça', preco_venda: 1 });
  verificar(pecaMec.status === 403, 'mecânico não cadastra peça (403)', pecaMec.status);
  const estoquePeca = async () => (await req(atd, 'GET', `/api/pecas/${pecaId}`)).json?.estoque;

  // ---------------------------------------------------------------------------
  titulo('OS sem mecânico');
  const painelInicio = await req(atd, 'GET', '/api/painel');
  verificar(painelInicio.json?.os_sem_mecanico === 1, 'painel conta 1 OS em aberto sem mecânico (OS 2 do seed)', painelInicio.json?.os_sem_mecanico);
  const semMecanico = await req(atd, 'GET', '/api/os?sem_mecanico=true');
  verificar(semMecanico.status === 200 && semMecanico.json?.total === 1 && semMecanico.json.itens[0].id === 2 && semMecanico.json.itens[0].mecanico_id === null,
    'filtro sem_mecanico=true lista só a OS 2', semMecanico.json);
  const semMecanicoMec = await req(mec, 'GET', '/api/os?sem_mecanico=true');
  verificar(semMecanicoMec.status === 200 && semMecanicoMec.json?.total === 0, 'para o mecânico o filtro não revela OS de ninguém');
  verificar((await req(atd, 'GET', '/api/os?sem_mecanico=talvez')).status === 400, 'valor inválido no filtro → 400');

  titulo('Ordem de serviço (balcão)');
  const mecanicos = await req(atd, 'GET', '/api/usuarios?perfil=mecanico');
  verificar(mecanicos.status === 200 && mecanicos.json.some((u) => u.id === mecId), 'atendente lista mecânicos para atribuir');
  verificar(!mecanicos.texto.includes('senha'), 'listagem de usuários não expõe senha_hash');
  const kmBaixo = await req(atd, 'POST', '/api/os', { cliente_id: cliId, veiculo_id: veiId, mecanico_id: mecId, km_entrada: 49000, descricao_problema: 'Barulho no motor' });
  verificar(kmBaixo.status === 400 && /quilometragem/i.test(kmBaixo.json?.detail ?? ''), 'OS com km menor que o do veículo → 400', kmBaixo.texto);
  const outroDono = await req(atd, 'POST', '/api/os', { cliente_id: cliId, veiculo_id: 1, km_entrada: 999999, descricao_problema: 'Teste' });
  verificar(outroDono.status === 400 && /não pertence/.test(outroDono.json?.detail ?? ''), 'veículo de outro cliente → 400', outroDono.texto);
  const naoMec = await req(atd, 'POST', '/api/os', { cliente_id: cliId, veiculo_id: veiId, mecanico_id: 1, km_entrada: 50500, descricao_problema: 'Teste' });
  verificar(naoMec.status === 400 && /mecânico ativo/.test(naoMec.json?.detail ?? ''), 'responsável que não é mecânico → 400', naoMec.texto);
  const novaOs = await req(atd, 'POST', '/api/os', {
    cliente_id: cliId, veiculo_id: veiId, mecanico_id: mecId, km_entrada: 50500, descricao_problema: 'Barulho no motor ao acelerar',
  });
  exigir(novaOs.status === 201 && novaOs.json?.status === 'aberta', 'atendente abre OS (201, status aberta)', novaOs.texto);
  const osId = novaOs.json.id;
  verificar((await req(atd, 'GET', `/api/veiculos/${veiId}`)).json?.km === 50500, 'abrir OS atualiza o km do veículo');

  let os = await req(atd, 'POST', `/api/os/${osId}/servicos`, { descricao: 'Troca do filtro de ar', valor_unitario: 150 });
  verificar(os.status === 200 && os.json?.valor_servicos === 150, 'serviço lançado → valor_servicos 150', os.json);
  os = await req(atd, 'POST', `/api/os/${osId}/pecas`, { peca_id: pecaId, quantidade: 2 });
  verificar(os.status === 200 && os.json?.valor_pecas === 91 && (await estoquePeca()) === 6, '2 peças lançadas → valor_pecas 91 e estoque 6', os.json?.valor_pecas);
  const semEstoque = await req(atd, 'POST', `/api/os/${osId}/pecas`, { peca_id: pecaId, quantidade: 99 });
  verificar(semEstoque.status === 400 && /Estoque insuficiente/.test(semEstoque.json?.detail ?? ''), 'estoque insuficiente → 400 com mensagem do banco', semEstoque.texto);
  verificar((await estoquePeca()) === 6, 'falha não altera o estoque');
  os = await req(atd, 'DELETE', `/api/os/${osId}/pecas/${pecaId}?quantidade=1`);
  verificar(os.status === 200 && os.json?.valor_pecas === 45.5 && (await estoquePeca()) === 7, 'devolver 1 peça → valor_pecas 45,5 e estoque 7', os.json?.valor_pecas);
  const descontoAlto = await req(atd, 'PATCH', `/api/os/${osId}`, { desconto: 500 });
  verificar(descontoAlto.status === 400 && descontoAlto.json?.detail === 'O desconto não pode ser maior que o valor da OS.',
    'desconto maior que o total → 400 com a mensagem do CHECK (correção do trigger)', descontoAlto.texto);
  os = await req(atd, 'PATCH', `/api/os/${osId}`, { desconto: 5.5 });
  verificar(os.status === 200 && os.json?.valor_total === 190, 'desconto 5,50 → total 190', os.json?.valor_total);
  const pulo = await req(atd, 'POST', `/api/os/${osId}/status`, { status: 'concluida' });
  verificar(pulo.status === 400 && /Transição de status inválida/.test(pulo.json?.detail ?? ''), 'aberta → concluida → 400', pulo.texto);
  os = await req(atd, 'POST', `/api/os/${osId}/status`, { status: 'em_andamento' });
  verificar(os.status === 200 && os.json?.status === 'em_andamento', 'aberta → em_andamento', os.json?.status);
  const inexistente404 = await req(atd, 'GET', '/api/os/999999');
  verificar(inexistente404.status === 404, 'OS inexistente → 404');

  // ---------------------------------------------------------------------------
  titulo('Mecânico (só as próprias OS)');
  const minhas = await req(mec, 'GET', '/api/os');
  verificar(minhas.status === 200 && minhas.json.itens.length > 0 && minhas.json.itens.every((o) => o.mecanico_id === mecId),
    'lista contém só OS do mecânico', minhas.json?.itens?.map((o) => o.mecanico_id));
  verificar(minhas.json.itens.some((o) => o.id === osId) && !minhas.json.itens.some((o) => o.id === 2), 'inclui a OS nova e não a OS 2 (sem mecânico)');
  verificar((await req(mec, 'GET', '/api/os/2')).status === 404, 'OS de outro → 404 (não revela que existe)');
  verificar((await req(mec, 'POST', '/api/os/2/pecas', { peca_id: pecaId, quantidade: 1 })).status === 404, 'não lança peça em OS de outro (404)');
  verificar((await req(mec, 'GET', '/api/clientes')).status === 403, 'mecânico não acessa clientes (403)');
  verificar((await req(mec, 'PATCH', `/api/os/${osId}`, { desconto: 1 })).status === 403, 'mecânico não dá desconto (403)');
  verificar((await req(mec, 'POST', `/api/os/${osId}/status`, { status: 'cancelada' })).status === 403, 'mecânico não cancela OS (403)');
  const diag = await req(mec, 'PATCH', `/api/os/${osId}`, { diagnostico: 'Filtro de ar saturado; sensor MAP ok.' });
  verificar(diag.status === 200 && diag.json?.diagnostico === 'Filtro de ar saturado; sensor MAP ok.', 'mecânico registra diagnóstico', diag.texto);
  const painelMec = await req(mec, 'GET', '/api/painel');
  verificar(painelMec.status === 200 && painelMec.json?.minhas_os?.em_andamento >= 1 && painelMec.json.faturamento_hoje === undefined,
    'painel do mecânico mostra só as suas OS, sem faturamento', painelMec.json);

  // ---------------------------------------------------------------------------
  titulo('Sincronização offline (/api/sync)');
  const ops = [
    { id: randomUUID(), tipo: 'diagnostico', os_id: osId, diagnostico: 'Feito offline: filtro trocado.', criado_em: new Date().toISOString() },
    { id: randomUUID(), tipo: 'peca', os_id: osId, peca_id: pecaId, quantidade: 1, criado_em: new Date().toISOString() },
    { id: randomUUID(), tipo: 'status', os_id: osId, status: 'aguardando_peca' },
    { id: randomUUID(), tipo: 'status', os_id: osId, status: 'em_andamento' },
    { id: randomUUID(), tipo: 'peca', os_id: osId, peca_id: 999999, quantidade: 1 },
    { id: randomUUID(), tipo: 'status', os_id: 2, status: 'em_andamento' },
    { id: randomUUID(), tipo: 'status', os_id: osId, status: 'entregue' },
  ];
  const sync1 = await req(mec, 'POST', '/api/sync', { operacoes: ops });
  exigir(sync1.status === 200 && sync1.json?.resultados?.length === 7, 'lote de 7 operações processado', sync1.texto);
  const r1 = sync1.json.resultados;
  verificar(r1.slice(0, 4).every((r) => r.sucesso && r.definitivo && !r.duplicada), 'operações 1–4 aplicadas', r1.slice(0, 4));
  verificar(!r1[4].sucesso && r1[4].definitivo && /não encontrada/i.test(r1[4].mensagem ?? ''), 'peça inexistente → rejeição definitiva', r1[4]);
  verificar(!r1[5].sucesso && r1[5].definitivo && /não encontrada/i.test(r1[5].mensagem ?? ''), 'OS de outro mecânico → rejeição definitiva', r1[5]);
  verificar(!r1[6].sucesso && r1[6].definitivo && /não pode definir/.test(r1[6].mensagem ?? ''), 'status "entregue" pelo mecânico → rejeitado', r1[6]);
  verificar(sync1.json.processadas === 7 && sync1.json.pendentes === 0, 'resumo: 7 processadas, 0 pendentes', sync1.json);
  os = await req(mec, 'GET', `/api/os/${osId}`);
  verificar(os.json?.status === 'em_andamento' && os.json?.diagnostico === 'Feito offline: filtro trocado.' && (await estoquePeca()) === 6,
    'efeitos aplicados: status, diagnóstico e estoque 6', [os.json?.status, os.json?.diagnostico]);

  const sync2 = await req(mec, 'POST', '/api/sync', { operacoes: ops });
  const r2 = sync2.json?.resultados ?? [];
  verificar(sync2.status === 200 && r2.slice(0, 6).every((r) => r.duplicada && r.definitivo), 'reenvio do mesmo lote: operações reconhecidas como duplicadas', r2);
  verificar(r2[0].sucesso && r2[1].sucesso && !r2[4].sucesso, 'reenvio devolve o resultado original (sucesso/rejeição)');
  verificar((await estoquePeca()) === 6, 'reenvio não baixa o estoque de novo (idempotência)');
  const sync3 = await req(atd, 'POST', '/api/sync', { operacoes: [{ ...ops[0] }] });
  verificar(sync3.json?.resultados?.[0]?.definitivo && !sync3.json.resultados[0].sucesso && /outro usuário/.test(sync3.json.resultados[0].mensagem ?? ''),
    'id de operação de outro usuário é recusado', sync3.json);
  const campoExtra = await req(mec, 'POST', '/api/sync', { operacoes: [{ id: randomUUID(), tipo: 'status', os_id: osId, status: 'concluida', apagar: true }] });
  verificar(campoExtra.status === 400, 'campo desconhecido na operação → 400', campoExtra.status);
  const conclui = await req(mec, 'POST', '/api/sync', { operacoes: [{ id: randomUUID(), tipo: 'status', os_id: osId, status: 'concluida' }] });
  verificar(conclui.json?.resultados?.[0]?.sucesso === true, 'mecânico conclui a OS pelo app');

  // ---------------------------------------------------------------------------
  titulo('Pagamentos');
  os = await req(atd, 'GET', `/api/os/${osId}`);
  const total = os.json.valor_total; // 150 + 2 x 45,50 - 5,50 = 235,50
  verificar(total === 235.5 && os.json.saldo === 235.5, 'total e saldo da OS = 235,50', [total, os.json.saldo]);
  const acima = await req(atd, 'POST', '/api/pagamentos', { os_id: osId, valor: 300, forma: 'pix' });
  verificar(acima.status === 400 && /ultrapassa o saldo/.test(acima.json?.detail ?? ''), 'pagamento acima do saldo → 400 (valida_pagamento)', acima.texto);
  const parc = await req(atd, 'POST', '/api/pagamentos', { os_id: osId, valor: 10, forma: 'pix', parcelas: 3 });
  verificar(parc.status === 400 && parc.json?.errors?.parcelas, 'parcelamento no pix → 400', parc.texto);
  const preEntrega = await req(atd, 'POST', `/api/os/${osId}/status`, { status: 'entregue' });
  verificar(preEntrega.status === 400 && /quitação/.test(preEntrega.json?.detail ?? ''), 'entregar sem quitar → 400', preEntrega.texto);
  // Concorrência: dois pagamentos simultâneos de 200 com saldo 235,50 — só um pode passar.
  const [p1, p2] = await Promise.all([
    req(atd, 'POST', '/api/pagamentos', { os_id: osId, valor: 200, forma: 'dinheiro' }),
    req(admin, 'POST', '/api/pagamentos', { os_id: osId, valor: 200, forma: 'debito' }),
  ]);
  verificar([p1.status, p2.status].sort().join(',') === '201,400', 'pagamentos simultâneos: exatamente um aceito (trava da OS)', [p1.status, p2.status, p1.json?.detail ?? p2.json?.detail]);
  const resto = await req(atd, 'POST', '/api/pagamentos', { os_id: osId, valor: 35.5, forma: 'credito', parcelas: 2, observacao: 'Restante' });
  verificar(resto.status === 201 && resto.json?.id > 0, 'pagamento do restante no crédito 2x (id via INOUT p_id)', resto.texto);
  const extra = await req(atd, 'POST', '/api/pagamentos', { os_id: osId, valor: 0.01, forma: 'pix' });
  verificar(extra.status === 400, 'OS quitada não aceita mais pagamento');
  os = await req(atd, 'POST', `/api/os/${osId}/status`, { status: 'entregue' });
  verificar(os.status === 200 && os.json?.status === 'entregue' && os.json?.saldo === 0, 'OS quitada é entregue', os.json?.status);
  const posEntrega = await req(atd, 'POST', `/api/os/${osId}/servicos`, { descricao: 'Serviço extra', valor_unitario: 10 });
  verificar(posEntrega.status === 400, 'OS entregue não aceita novos itens', posEntrega.texto);
  const pags = await req(atd, 'GET', `/api/pagamentos?os_id=${osId}`);
  verificar(pags.json?.total === 2 && pags.json.itens.every((p) => p.registrado_por), 'histórico com 2 pagamentos e quem registrou', pags.json);
  verificar((await req(mec, 'GET', '/api/pagamentos')).status === 403, 'mecânico não vê pagamentos (403)');

  // ---------------------------------------------------------------------------
  titulo('Cancelamento devolve o estoque');
  const antes = await estoquePeca();
  await req(atd, 'POST', '/api/os/2/pecas', { peca_id: pecaId, quantidade: 2 });
  verificar((await estoquePeca()) === antes - 2, 'peças lançadas na OS 2 saem do estoque');
  const canc = await req(atd, 'POST', '/api/os/2/status', { status: 'cancelada' });
  verificar(canc.status === 200 && canc.json?.status === 'cancelada' && (await estoquePeca()) === antes, 'cancelar devolve as peças ao estoque', canc.texto);
  const cancPago = await req(atd, 'POST', '/api/os/1/status', { status: 'cancelada' });
  verificar(cancPago.status === 400 && /possui pagamentos/.test(cancPago.json?.detail ?? ''), 'OS com pagamento (seed) não é cancelada', cancPago.texto);

  // ---------------------------------------------------------------------------
  titulo('Relatórios e auditoria');
  const painel = await req(atd, 'GET', '/api/painel');
  verificar(painel.status === 200 && painel.json?.faturamento_hoje >= 235.5 && painel.json.os_por_status.length === 6, 'painel do balcão com faturamento do dia', painel.json);
  const fat = await req(atd, 'GET', '/api/relatorios/faturamento');
  verificar(fat.status === 200 && fat.json?.total >= 235.5 && fat.json.por_forma.credito >= 35.5, 'faturamento do mês por forma de pagamento', fat.json?.por_forma);
  verificar((await req(atd, 'GET', '/api/relatorios/faturamento?de=2026-12-01&ate=2026-11-01')).status === 400, 'período invertido → 400');
  const mensal = await req(atd, 'GET', '/api/relatorios/faturamento/mensal');
  verificar(mensal.status === 200 && Array.isArray(mensal.json) && mensal.json.length >= 1, 'faturamento mensal');
  const critico = await req(atd, 'GET', '/api/relatorios/estoque-critico');
  verificar(critico.json?.some((p) => p.codigo === 'VELA-IGN-04'), 'estoque crítico inclui a vela do seed', critico.json?.map((p) => p.codigo));
  const alertas = await req(atd, 'GET', '/api/pecas/alertas');
  verificar(alertas.json?.some((a) => a.codigo === 'VELA-IGN-04'), 'alertas de estoque abertos (trigger estoque_baixo)');
  verificar((await req(atd, 'GET', '/api/auditoria')).status === 403, 'atendente não vê auditoria (403)');
  const aud = await req(admin, 'GET', `/api/auditoria?tabela=pagamentos`);
  verificar(aud.status === 200 && aud.json.itens.some((a) => (a.usuario_app ?? '').startsWith('atendente@oficina.local')),
    'auditoria registra o usuário da aplicação (set_config app.usuario)', aud.json?.itens?.map((a) => a.usuario_app));
  // O pagamento do seed foi gravado pelo superusuário na criação do banco
  // (app.usuario = 'seed'); o que interessa aqui são as operações feitas pela API.
  const daApi = aud.json.itens.filter((a) => a.usuario_app && a.usuario_app !== 'seed');
  verificar(daApi.length >= 2 && daApi.every((a) => a.usuario_db === PAPEL_DB), `auditoria registra o papel do banco usado pela API (${PAPEL_DB})`,
    aud.json?.itens?.map((a) => [a.usuario_app, a.usuario_db]));
  const audCli = await req(admin, 'GET', `/api/auditoria?tabela=clientes&registro_id=${cliId}`);
  verificar(audCli.json?.itens?.some((a) => a.operacao === 'U' && a.dados_antigos?.telefone === '11998765432' && a.dados_novos?.telefone === '1133334444'),
    'auditoria guarda antes/depois da alteração do cliente', audCli.json?.itens);

  // ---------------------------------------------------------------------------
  titulo('Controle de ponto');
  const jornada = await req(mec, 'GET', '/api/ponto/jornada');
  verificar(jornada.json?.entrada === '08:00' && jornada.json.saida_almoco === '11:30' && jornada.json.volta_almoco === '12:30'
    && jornada.json.saida === '17:00' && jornada.json.tolerancia_minutos === 5, 'jornada padrão 08:00/11:30/12:30/17:00 (almoço de 1h), tolerância 5 min', jornada.json);
  let pontoHoje = await req(mec, 'GET', '/api/ponto/hoje');
  verificar(pontoHoje.json?.proxima === 'entrada' && pontoHoje.json.marcacoes.length === 0, 'dia começa esperando a entrada', pontoHoje.json);
  const PIN = '1234'; // PIN de demonstração do seed (db/init/10_pin_ponto.sql)
  const semPin = await req(mec, 'POST', '/api/ponto', { tipo: 'entrada' });
  verificar(semPin.status === 400 && semPin.json?.errors?.pin, 'bater ponto sem PIN → 400 no campo pin', semPin.texto);
  const pinErrado = await req(mec, 'POST', '/api/ponto', { tipo: 'entrada', pin: '9999' });
  verificar(pinErrado.status === 400 && /PIN incorreto\. Restam 4/.test(pinErrado.json?.errors?.pin?.[0] ?? ''), 'PIN errado → 400 "Restam 4 tentativas", sem registrar', pinErrado.texto);
  verificar((await req(mec, 'GET', '/api/ponto/hoje')).json?.marcacoes?.length === 0, 'PIN errado não registra marcação');
  const foraDeOrdem = await req(mec, 'POST', '/api/ponto', { tipo: 'saida', pin: PIN });
  verificar(foraDeOrdem.status === 400 && /próxima marcação de hoje é "Entrada"/.test(foraDeOrdem.json?.detail ?? ''), 'saída antes da entrada → 400', foraDeOrdem.texto);
  pontoHoje = await req(mec, 'POST', '/api/ponto', { tipo: 'entrada', origem: 'app', pin: PIN });
  verificar(pontoHoje.status === 200 && pontoHoje.json?.marcacoes?.[0]?.tipo === 'entrada' && /^\d{2}:\d{2}$/.test(pontoHoje.json.marcacoes[0].hora)
    && pontoHoje.json.proxima === 'saida_almoco', 'mecânico bate a entrada com o PIN (horário do servidor)', pontoHoje.json);
  const duplo = await req(mec, 'POST', '/api/ponto', { tipo: 'entrada', pin: PIN });
  verificar(duplo.status === 400 && /já foi registrada às \d{2}:\d{2}/.test(duplo.json?.detail ?? ''), 'toque duplo na entrada → 400 com o horário já registrado', duplo.texto);
  const forjado = await req(mec, 'POST', '/api/ponto', { tipo: 'saida_almoco', pin: PIN, usuario_id: 1 });
  verificar(forjado.status === 400, 'não aceita informar outro usuário no corpo (campo desconhecido)', forjado.status);
  const ajusteFuncionario = await req(mec, 'POST', '/api/ponto', { tipo: 'saida_almoco', origem: 'ajuste', pin: PIN });
  verificar(ajusteFuncionario.status === 400, 'funcionário não cria marcação de ajuste', ajusteFuncionario.texto);
  const atdHoje = await req(atd, 'POST', '/api/ponto', { tipo: 'entrada', origem: 'painel', pin: PIN });
  verificar(atdHoje.status === 200 && atdHoje.json.marcacoes.length === 1, 'atendente bate o ponto pelo painel com o PIN');

  // Bloqueio: 5 PINs errados seguidos bloqueiam por 15 min; PIN novo do admin desbloqueia.
  const tentativas = [];
  for (let i = 0; i < 5; i++) tentativas.push(await req(atd, 'POST', '/api/ponto', { tipo: 'saida_almoco', pin: '0000' }));
  verificar(tentativas.slice(0, 4).every((r) => r.status === 400) && tentativas[4].status === 429 && /bloqueado/.test(tentativas[4].json?.detail ?? ''),
    '5º PIN errado seguido bloqueia (429)', tentativas.map((r) => r.status));
  const bloqueado = await req(atd, 'POST', '/api/ponto', { tipo: 'saida_almoco', pin: PIN });
  verificar(bloqueado.status === 429, 'bloqueado: nem o PIN certo registra', bloqueado.status);
  const listaBloq = await req(admin, 'GET', '/api/usuarios?ativos=false');
  verificar(listaBloq.json?.find((u) => u.email === 'atendente@oficina.local')?.pin_bloqueado_ate, 'admin vê o PIN bloqueado na lista de funcionários');
  verificar(!listaBloq.texto.includes('PBKDF2'), 'lista de funcionários não expõe hashes');
  const idAtd = listaBloq.json.find((u) => u.email === 'atendente@oficina.local').id;
  const novoPin = await req(admin, 'PUT', `/api/usuarios/${idAtd}`, { nome: 'Atendente Recepção', email: 'atendente@oficina.local', perfil: 'atendente', pin: '5827' });
  verificar(novoPin.status === 204, 'admin define PIN novo (204)', novoPin.texto);
  verificar((await req(atd, 'POST', '/api/ponto', { tipo: 'saida_almoco', pin: PIN })).status === 400, 'o PIN antigo deixa de valer');
  const desbloqueado = await req(atd, 'POST', '/api/ponto', { tipo: 'saida_almoco', origem: 'painel', pin: '5827' });
  verificar(desbloqueado.status === 200 && desbloqueado.json.marcacoes.length === 2, 'PIN novo desbloqueia e registra', desbloqueado.texto);
  const audPin = await req(admin, 'GET', `/api/auditoria?tabela=usuarios&registro_id=${idAtd}`);
  verificar(audPin.status === 200 && !audPin.texto.includes('pin_hash') && !audPin.texto.includes('PBKDF2'), 'troca de PIN não grava hash na auditoria');

  verificar((await req(atd, 'GET', '/api/ponto/relatorio')).status === 403, 'atendente não vê o controle de ponto (403)');
  verificar((await req(mec, 'POST', '/api/ponto/ajustes', { usuario_id: mecId, data: pontoHoje.json.data, tipo: 'saida', hora: '08:00', justificativa: 'tentativa' })).status === 403,
    'mecânico não inclui ajuste (403)');
  verificar((await req(mec, 'PUT', '/api/ponto/jornada', { entrada: '09:00', saida_almoco: '12:00', volta_almoco: '13:00', saida: '18:00' })).status === 403,
    'mecânico não altera a jornada (403)');

  // Dia anterior: entrada esquecida incluída pelo admin às 08:17 (17 min de atraso).
  const [a, m, d] = pontoHoje.json.data.split('-').map(Number);
  const ontem = new Date(Date.UTC(a, m - 1, d - 1)).toISOString().slice(0, 10);
  const aj = (tipo, hora, justificativa = 'Esqueceu de bater o ponto') =>
    req(admin, 'POST', '/api/ponto/ajustes', { usuario_id: mecId, data: ontem, tipo, hora, justificativa });
  const aj1 = await aj('entrada', '08:17');
  verificar(aj1.status === 201 && aj1.json?.id > 0, 'admin inclui entrada esquecida de ontem (201)', aj1.texto);
  await aj('saida_almoco', '11:30'); await aj('volta_almoco', '12:34'); await aj('saida', '16:50');
  verificar((await aj('entrada', '08:00')).status === 409, 'marcação repetida no dia → 409');
  verificar((await aj('saida', '17:00', 'ok')).status === 400, 'ajuste sem justificativa suficiente → 400');
  const futuro = await req(admin, 'POST', '/api/ponto/ajustes', { usuario_id: mecId, data: '2099-01-01', tipo: 'entrada', hora: '08:00', justificativa: 'Data futura' });
  verificar(futuro.status === 400, 'ajuste em data futura → 400');

  let relPonto = await req(admin, 'GET', `/api/ponto/relatorio?de=${ontem}&ate=${pontoHoje.json.data}&usuario_id=${mecId}`);
  const diaOntem = relPonto.json?.dias?.find((x) => x.data === ontem);
  verificar(relPonto.status === 200 && diaOntem?.entrada === '08:17' && diaOntem.atraso_entrada_min === 17 && diaOntem.atrasado
    && diaOntem.saida_antecipada_min === 10 && diaOntem.minutos_trabalhados === 449 && diaOntem.minutos_almoco === 64
    && diaOntem.tipos_ajustados.length === 4,
  'relatório do admin: entrada 08:17, 17 min de atraso, saída 10 min antes, 7h29 trabalhadas, almoço de 64 min, 4 ajustes', diaOntem);
  verificar(relPonto.json.dias.some((x) => x.data === pontoHoje.json.data && x.entrada), 'relatório mostra a entrada de hoje com a hora registrada');
  const resumoMec = relPonto.json.resumo?.[0];
  verificar(resumoMec?.dias === 2 && resumoMec.dias_com_atraso >= 1 && resumoMec.minutos_atraso >= 17, 'resumo por funcionário', resumoMec);

  const naoAtraso = await req(admin, 'PUT', '/api/ponto/jornada', { entrada: '08:00', saida_almoco: '13:30', volta_almoco: '12:30', saida: '17:00', tolerancia_minutos: 5 });
  verificar(naoAtraso.status === 400, 'jornada fora de ordem → 400');
  const novaJornada = await req(admin, 'PUT', '/api/ponto/jornada', { entrada: '08:30', saida_almoco: '12:00', volta_almoco: '13:00', saida: '17:30', tolerancia_minutos: 10 });
  verificar(novaJornada.status === 200 && novaJornada.json?.entrada === '08:30' && novaJornada.json.tolerancia_minutos === 10, 'admin muda a jornada', novaJornada.texto);
  relPonto = await req(admin, 'GET', `/api/ponto/relatorio?de=${ontem}&ate=${ontem}&usuario_id=${mecId}`);
  verificar(relPonto.json?.dias?.[0]?.atraso_entrada_min === 17, 'mudar a jornada não altera atrasos já registrados');
  await req(admin, 'PUT', '/api/ponto/jornada', { entrada: '08:00', saida_almoco: '11:30', volta_almoco: '12:30', saida: '17:00', tolerancia_minutos: 5 });
  const irregulares = await req(admin, 'GET', `/api/ponto/relatorio?de=${ontem}&ate=${ontem}&somente_irregulares=true`);
  verificar(irregulares.json?.dias?.length === 1 && irregulares.json.dias[0].usuario_id === mecId, 'filtro "só irregulares" mostra o dia com atraso');
  const audPonto = await req(admin, 'GET', '/api/auditoria?tabela=marcacoes_ponto');
  verificar(audPonto.json?.itens?.some((x) => (x.usuario_app ?? '').startsWith('admin@oficina.local')), 'ajustes de ponto entram na auditoria com o admin');

  // ---------------------------------------------------------------------------
  titulo('Usuários');
  const fraca = await req(admin, 'POST', '/api/usuarios', { nome: 'Nova Atendente', email: 'atendente2@oficina.local', perfil: 'atendente', senha: '123' });
  verificar(fraca.status === 400 && fraca.json?.errors?.senha, 'senha fraca → 400');
  const pinFraco = await req(admin, 'POST', '/api/usuarios', { nome: 'Nova Atendente', email: 'atendente2@oficina.local', perfil: 'atendente', senha: 'outrasenha2026', pin: '1111' });
  verificar(pinFraco.status === 400 && pinFraco.json?.errors?.pin, 'PIN com dígitos todos iguais é recusado no cadastro');
  const novoUsu = await req(admin, 'POST', '/api/usuarios', { nome: 'Nova Atendente', email: 'atendente2@oficina.local', perfil: 'atendente', senha: 'outrasenha2026', pin: '6391' });
  verificar((await req(admin, 'GET', '/api/usuarios?ativos=false')).json?.find((u) => u.email === 'atendente2@oficina.local')?.tem_pin === true,
    'funcionário cadastrado já com PIN de ponto');
  exigir(novoUsu.status === 201, 'admin cria usuário', novoUsu.texto);
  verificar((await req(atd, 'POST', '/api/usuarios', { nome: 'X Y Z', email: 'x@y.com', perfil: 'admin', senha: 'outrasenha2026' })).status === 403,
    'atendente não cria usuários (403)');
  const lNovo = await login('atendente2@oficina.local', 'outrasenha2026');
  exigir(lNovo.status === 200, 'novo usuário entra', lNovo.texto);
  const tokNovo = lNovo.json.token;
  verificar((await req(tokNovo, 'GET', '/api/os')).status === 200, 'novo usuário acessa a API');
  const trocaSenha = await req(admin, 'PUT', `/api/usuarios/${novoUsu.json.id}`, { nome: 'Nova Atendente', email: 'atendente2@oficina.local', perfil: 'atendente', senha: 'senhatrocada2026' });
  verificar(trocaSenha.status === 204, 'admin troca a senha do usuário (204)', trocaSenha.texto);
  verificar((await login('atendente2@oficina.local', 'senhatrocada2026')).status === 200, 'login com a senha nova funciona');
  const desat = await req(admin, 'PUT', `/api/usuarios/${novoUsu.json.id}`, { nome: 'Nova Atendente', email: 'atendente2@oficina.local', perfil: 'atendente', ativo: false });
  verificar(desat.status === 204, 'admin desativa o usuário');
  verificar((await req(tokNovo, 'GET', '/api/os')).status === 401, 'token de usuário desativado é recusado na hora (401)');
  const eu = await req(admin, 'GET', '/api/auth/eu');
  const autoRebaixa = await req(admin, 'PUT', `/api/usuarios/${eu.json.id}`, { nome: 'Administrador', email: 'admin@oficina.local', perfil: 'atendente' });
  verificar(autoRebaixa.status === 400, 'admin não rebaixa a si mesmo');

  // ---------------------------------------------------------------------------
  titulo('Nome social');
  const corpoCli = { nome: 'Carlos Eduardo Souza', tipo_pessoa: 'F', documento: '98765432100', telefone: '1133334444', email: 'carlos@exemplo.com' };
  verificar((await req(atd, 'PUT', `/api/clientes/${cliId}`, { ...corpoCli, nome_social: '  Carla Souza ' })).status === 204, 'atendente informa o nome social do cliente (204)');
  const cliSocial = await req(atd, 'GET', `/api/clientes/${cliId}`);
  verificar(cliSocial.json?.nome === 'Carlos Eduardo Souza' && cliSocial.json?.nome_social === 'Carla Souza',
    'cadastro guarda o nome civil e o nome social (aparado)', cliSocial.json);
  const buscaSocial = await req(atd, 'GET', '/api/clientes?busca=carla');
  const itemSocial = buscaSocial.json?.itens?.find((c) => c.id === cliId);
  verificar(itemSocial?.nome_exibicao === 'Carla Souza', 'busca encontra pelo nome social e a lista traz nome_exibicao', buscaSocial.json);
  const osSocial = await req(atd, 'GET', `/api/os/${osId}`);
  verificar(osSocial.json?.cliente?.nome === 'Carla Souza', 'detalhe da OS mostra o nome social do cliente', osSocial.json?.cliente);
  const listaOsSocial = await req(atd, 'GET', '/api/os?busca=carla');
  verificar(listaOsSocial.json?.itens?.some((o) => o.id === osId && o.cliente_nome === 'Carla Souza'), 'lista de OS: busca e cliente_nome pelo nome social', listaOsSocial.json?.itens);
  const pagsSocial = await req(atd, 'GET', `/api/pagamentos?os_id=${osId}`);
  verificar(pagsSocial.json?.itens?.every((p) => p.cliente_nome === 'Carla Souza'), 'pagamentos mostram o nome social do cliente');
  const longo = await req(atd, 'PUT', `/api/clientes/${cliId}`, { ...corpoCli, nome_social: 'x'.repeat(121) });
  const curto = await req(atd, 'PUT', `/api/clientes/${cliId}`, { ...corpoCli, nome_social: 'X' });
  verificar(longo.status === 400 && longo.json?.errors?.nome_social && curto.status === 400 && curto.json?.errors?.nome_social,
    'nome social com 121 ou 1 caractere → 400 no campo nome_social', [longo.texto, curto.texto]);

  const civilMec = (await req(admin, 'GET', '/api/usuarios?perfil=mecanico')).json?.find((u) => u.id === mecId)?.nome;
  const socialMec = await req(admin, 'PUT', `/api/usuarios/${mecId}`, { nome: civilMec, nome_social: 'Mel Demonstração', email: 'mecanico@oficina.local', perfil: 'mecanico' });
  verificar(socialMec.status === 204, 'admin informa o nome social do mecânico (204)', socialMec.texto);
  const usuSocial = (await req(admin, 'GET', '/api/usuarios?perfil=mecanico')).json?.find((u) => u.id === mecId);
  verificar(usuSocial?.nome === civilMec && usuSocial.nome_social === 'Mel Demonstração' && usuSocial.nome_exibicao === 'Mel Demonstração',
    'lista da equipe: nome civil, nome social e nome de exibição', usuSocial);
  verificar((await req(atd, 'GET', `/api/os/${osId}`)).json?.mecanico?.nome === 'Mel Demonstração', 'OS mostra o nome social do mecânico');
  const relSocial = await req(admin, 'GET', `/api/ponto/relatorio?de=${ontem}&ate=${ontem}&usuario_id=${mecId}`);
  verificar(relSocial.json?.dias?.[0]?.nome === 'Mel Demonstração' && relSocial.json?.resumo?.[0]?.nome === 'Mel Demonstração',
    'controle de ponto mostra o nome social', [relSocial.json?.dias?.[0]?.nome, relSocial.json?.resumo?.[0]?.nome]);
  const lMecSocial = await login('mecanico@oficina.local'); // 8º login do minuto
  verificar(lMecSocial.status === 200 && lMecSocial.json?.usuario?.nome === 'Mel Demonstração', 'login devolve o nome social (saudação e ponto no app)', lMecSocial.json?.usuario);
  const audSocial = await req(admin, 'GET', `/api/auditoria?tabela=usuarios&registro_id=${mecId}`);
  verificar(audSocial.json?.itens?.some((x) => x.dados_novos?.nome_social === 'Mel Demonstração') && !audSocial.texto.includes('PBKDF2'),
    'auditoria registra a mudança do nome social, sem hashes', audSocial.json?.itens?.map((x) => x.dados_novos?.nome_social));
  verificar((await req(atd, 'PUT', `/api/clientes/${cliId}`, { ...corpoCli, nome_social: null })).status === 204
    && (await req(atd, 'GET', `/api/os/${osId}`)).json?.cliente?.nome === 'Carlos Eduardo Souza', 'apagar o nome social volta a exibir o nome civil');

  // ---------------------------------------------------------------------------
  titulo('Cabeçalhos e limites');
  const h = (await req(atd, 'GET', '/api/painel')).headers;
  verificar(h.get('cache-control') === 'no-store' && h.get('x-content-type-options') === 'nosniff' && !h.get('server'),
    'respostas da API: no-store, nosniff e sem cabeçalho Server', [h.get('cache-control'), h.get('server')]);
  verificar((await req(null, 'GET', '/api/painel')).status === 401, 'sem token → 401');
  // 8 logins até aqui no minuto; o limite é 8 por minuto por IP.
  const statusLogin = [];
  for (let i = 0; i < 4; i++) statusLogin.push((await login('admin@oficina.local', 'senhaerrada123')).status);
  verificar(statusLogin.includes(429), 'limite de 8 logins por minuto devolve 429', statusLogin);
}

try {
  await principal();
} catch (e) {
  if (!String(e.message).startsWith('Passo essencial')) falhas.push(`${secao}: exceção ${e.stack ?? e}`);
  console.log(`\nInterrompido: ${e.message}`);
}
console.log(`\nResultado: ${aprovadas} verificações aprovadas, ${falhas.length} falha(s).`);
for (const f of falhas) console.log(`  - ${f}`);
process.exitCode = falhas.length ? 1 : 0;
