// =============================================================================
// Cliente HTTP da API. O token do painel fica na chave "token" do localStorage;
// o app do mecânico usa outra chave ("mtoken"), então uma sessão não interfere
// na outra mesmo estando na mesma origem.
// =============================================================================

export const CHAVE_TOKEN = 'token';

export class ErroApi extends Error {
  constructor(status, mensagem, campos = null, semConexao = false) {
    super(mensagem);
    this.name = 'ErroApi';
    this.status = status;
    this.campos = campos;
    this.semConexao = semConexao;
  }
}

export function criarApi({
  base = '',
  chaveToken = CHAVE_TOKEN,
  armazenamento = globalThis.localStorage,
  fetchFn = (...a) => globalThis.fetch(...a),
  aoNaoAutorizado = () => {},
} = {}) {
  const chaveUsuario = `${chaveToken}_usuario`;

  const ler = (k) => { try { return armazenamento?.getItem(k) ?? null; } catch { return null; } };
  const gravar = (k, v) => { try { armazenamento?.setItem(k, v); } catch { /* sem armazenamento: sessão só em memória */ } };
  const remover = (k) => { try { armazenamento?.removeItem(k); } catch { /* ignora */ } };

  let tokenMemoria = null;

  function token() { return ler(chaveToken) ?? tokenMemoria; }

  function usuario() {
    try { return JSON.parse(ler(chaveUsuario) ?? 'null'); } catch { return null; }
  }

  function salvarSessao(novoToken, dadosUsuario) {
    tokenMemoria = novoToken;
    gravar(chaveToken, novoToken);
    gravar(chaveUsuario, JSON.stringify(dadosUsuario));
  }

  function limparSessao() {
    tokenMemoria = null;
    remover(chaveToken);
    remover(chaveUsuario);
  }

  async function requisitar(metodo, caminho, corpo) {
    const headers = { Accept: 'application/json' };
    if (corpo !== undefined) headers['Content-Type'] = 'application/json';
    const t = token();
    if (t) headers.Authorization = `Bearer ${t}`;

    let resposta;
    try {
      resposta = await fetchFn(base + caminho, {
        method: metodo,
        headers,
        body: corpo === undefined ? undefined : JSON.stringify(corpo),
        credentials: 'same-origin',
        cache: 'no-store',
      });
    } catch {
      throw new ErroApi(0, 'Sem conexão com o servidor. Verifique a rede e tente novamente.', null, true);
    }

    if (resposta.status === 401 && !caminho.startsWith('/api/auth/login')) {
      limparSessao();
      aoNaoAutorizado();
    }
    if (resposta.status === 204) return null;

    const tipo = resposta.headers.get('content-type') ?? '';
    const dados = tipo.includes('json') ? await resposta.json().catch(() => null) : null;

    if (!resposta.ok) {
      const mensagem = dados?.detail || dados?.title || `Erro ${resposta.status}`;
      throw new ErroApi(resposta.status, mensagem, dados?.errors ?? null);
    }
    return dados;
  }

  async function login(email, senha) {
    const r = await requisitar('POST', '/api/auth/login', { email, senha });
    salvarSessao(r.token, r.usuario);
    return r.usuario;
  }

  /** Monta query string ignorando valores vazios. */
  function qs(parametros = {}) {
    const p = new URLSearchParams();
    for (const [k, v] of Object.entries(parametros)) {
      if (v !== null && v !== undefined && v !== '') p.set(k, String(v));
    }
    const s = p.toString();
    return s ? `?${s}` : '';
  }

  return {
    token, usuario, salvarSessao, limparSessao, login, qs,
    get: (c) => requisitar('GET', c),
    post: (c, corpo) => requisitar('POST', c, corpo ?? {}),
    put: (c, corpo) => requisitar('PUT', c, corpo ?? {}),
    patch: (c, corpo) => requisitar('PATCH', c, corpo ?? {}),
    del: (c) => requisitar('DELETE', c),
  };
}
