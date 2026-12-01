// =============================================================================
// Cliente HTTP do app do mecânico. O token fica em chave própria ("mtoken"),
// separada da chave do painel ("token"): sair de um não derruba o outro.
// =============================================================================

export const CHAVE_TOKEN = 'mtoken';
export const CHAVE_USUARIO = 'mtoken_usuario';

export class ErroApi extends Error {
  constructor(status, mensagem, semConexao = false, campos = null) {
    super(mensagem);
    this.name = 'ErroApi';
    this.status = status;
    this.semConexao = semConexao;
    this.campos = campos; // erros por campo (ProblemDetails.errors), ex.: { pin: ['PIN incorreto…'] }
  }
}

export function criarApi({ armazenamento, fetchFn = (...a) => globalThis.fetch(...a), aoNaoAutorizado = () => {} }) {
  const token = () => armazenamento.ler(CHAVE_TOKEN);

  async function requisitar(metodo, caminho, corpo) {
    const headers = { Accept: 'application/json' };
    if (corpo !== undefined) headers['Content-Type'] = 'application/json';
    const t = token();
    if (t) headers.Authorization = `Bearer ${t}`;

    let r;
    try {
      r = await fetchFn(caminho, {
        method: metodo, headers, credentials: 'same-origin', cache: 'no-store',
        body: corpo === undefined ? undefined : JSON.stringify(corpo),
      });
    } catch {
      throw new ErroApi(0, 'Sem conexão.', true);
    }

    if (r.status === 401 && caminho !== '/api/auth/login') aoNaoAutorizado();
    const tipo = r.headers.get('content-type') ?? '';
    const dados = tipo.includes('json') ? await r.json().catch(() => null) : null;
    if (!r.ok) throw new ErroApi(r.status, dados?.detail || dados?.title || `Erro ${r.status}`, false, dados?.errors ?? null);
    return dados;
  }

  return {
    token,
    usuario: () => armazenamento.lerJson(CHAVE_USUARIO, null),
    async login(email, senha) {
      const r = await requisitar('POST', '/api/auth/login', { email, senha });
      if (r.usuario?.perfil !== 'mecanico') {
        throw new ErroApi(403, 'Este aplicativo é exclusivo para a equipe de mecânica. Use o painel web.');
      }
      armazenamento.gravar(CHAVE_TOKEN, r.token);
      armazenamento.gravarJson(CHAVE_USUARIO, r.usuario);
      return r.usuario;
    },
    sair() {
      armazenamento.remover(CHAVE_TOKEN);
      armazenamento.remover(CHAVE_USUARIO);
    },
    get: (c) => requisitar('GET', c),
    post: (c, corpo) => requisitar('POST', c, corpo),
  };
}
