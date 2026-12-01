using OficinaDigital.Application.Contratos;
using OficinaDigital.Domain;
using OficinaDigital.Domain.Estoque;
using OficinaDigital.Domain.OrdensServico;

namespace OficinaDigital.Application.Portas;

// Portas (interfaces) implementadas pela camada Infrastructure. As consultas de
// leitura devolvem JSON já montado pelo PostgreSQL (json_agg/json_build_object),
// o que evita mapeamento manual e mantém o SQL parametrizado e sem ORM.

/// <summary>Usuário extraído do token JWT.</summary>
public sealed record UsuarioAutenticado(long Id, string Email, string Nome, string Perfil)
{
    public bool EhMecanico => Perfil == Perfis.Mecanico;
    public bool EhAdmin => Perfil == Perfis.Admin;
}

public sealed record Credenciais(long Id, string Nome, string Email, string Perfil, bool Ativo, string SenhaHash);

public sealed record Paginacao(int Pagina, int Tamanho)
{
    public const int TamanhoMaximo = 100;
    public int Deslocamento => (Pagina - 1) * Tamanho;

    public static Paginacao Criar(int? pagina, int? tamanho) =>
        new(Math.Clamp(pagina ?? 1, 1, 100_000), Math.Clamp(tamanho ?? 25, 1, TamanhoMaximo));
}

public sealed record FiltroOs(string? Status, long? ClienteId, long? VeiculoId, string? Busca, Paginacao Paginacao, bool SemMecanico = false);

public interface IHashSenha
{
    string Gerar(string senha);
    bool Verificar(string senha, string hashArmazenado);
    /// <summary>Indica se o hash foi gerado com parâmetros mais fracos que os atuais.</summary>
    bool PrecisaAtualizar(string hashArmazenado);
}

public interface IRepositorioUsuarios
{
    Task<Credenciais?> ObterCredenciaisAsync(string email, CancellationToken ct);
    /// <summary>Situação atual do usuário (para invalidar tokens de quem foi desativado ou mudou de perfil).</summary>
    Task<(bool Ativo, string Perfil)?> SituacaoAsync(long id, CancellationToken ct);
    Task AtualizarHashAsync(long id, string hash, string autor, CancellationToken ct);
    Task<string> ListarAsync(string? perfil, bool somenteAtivos, CancellationToken ct);
    Task<long> CriarAsync(UsuarioRequisicao r, string hash, string? hashPin, UsuarioAutenticado autor, CancellationToken ct);
    /// <summary>hash/hashPin null mantêm os atuais; um PIN novo também desbloqueia o ponto.</summary>
    Task<bool> AtualizarAsync(long id, UsuarioRequisicao r, string? hash, string? hashPin, UsuarioAutenticado autor, CancellationToken ct);
}

public interface IRepositorioClientes
{
    Task<string> ListarAsync(string? busca, Paginacao p, CancellationToken ct);
    Task<string?> ObterAsync(long id, CancellationToken ct);
    Task<long> CriarAsync(ClienteRequisicao r, UsuarioAutenticado autor, CancellationToken ct);
    Task<bool> AtualizarAsync(long id, ClienteRequisicao r, UsuarioAutenticado autor, CancellationToken ct);
    Task<bool> ExcluirAsync(long id, UsuarioAutenticado autor, CancellationToken ct);
}

public interface IRepositorioVeiculos
{
    Task<string> ListarAsync(long? clienteId, string? placa, Paginacao p, CancellationToken ct);
    Task<string?> ObterAsync(long id, CancellationToken ct);
    Task<long> CriarAsync(VeiculoRequisicao r, UsuarioAutenticado autor, CancellationToken ct);
    Task<bool> AtualizarAsync(long id, VeiculoRequisicao r, UsuarioAutenticado autor, CancellationToken ct);
    Task<bool> ExcluirAsync(long id, UsuarioAutenticado autor, CancellationToken ct);
}

public interface IRepositorioPecas
{
    Task<string> ListarAsync(string? busca, bool somenteAtivas, Paginacao p, CancellationToken ct);
    Task<string?> ObterAsync(long id, CancellationToken ct);
    /// <summary>Peça como entidade de domínio (estoque), para validar antes da procedure.</summary>
    Task<Peca?> ObterParaEstoqueAsync(long id, CancellationToken ct);
    Task<long> CriarAsync(PecaRequisicao r, UsuarioAutenticado autor, CancellationToken ct);
    Task<bool> AtualizarAsync(long id, PecaRequisicao r, UsuarioAutenticado autor, CancellationToken ct);
    Task EntradaEstoqueAsync(long id, int quantidade, UsuarioAutenticado autor, CancellationToken ct);
    Task<string> AlertasAbertosAsync(CancellationToken ct);
}

public interface IRepositorioOrdens
{
    /// <summary>Mecânico recebe apenas as OS em que é o responsável.</summary>
    Task<string> ListarAsync(FiltroOs filtro, UsuarioAutenticado u, CancellationToken ct);
    Task<string?> ObterAsync(long id, UsuarioAutenticado u, CancellationToken ct);
    /// <summary>OS como entidade de domínio, para validar regras antes da procedure (mecânico: só as suas).</summary>
    Task<OrdemServico?> ObterParaRegrasAsync(long id, UsuarioAutenticado u, CancellationToken ct);
    /// <summary>Verifica se o usuário pode ver/alterar a OS (mecânico: só as suas).</summary>
    Task<bool> AcessivelAsync(long id, UsuarioAutenticado u, CancellationToken ct);
    Task<long> CriarAsync(OsCriacaoRequisicao r, UsuarioAutenticado autor, CancellationToken ct);
    Task<bool> AtualizarAsync(long id, OsAtualizacaoRequisicao r, UsuarioAutenticado autor, CancellationToken ct);
    Task AtualizarStatusAsync(long id, string status, UsuarioAutenticado autor, CancellationToken ct);
    Task<long> AdicionarServicoAsync(long id, ItemServicoRequisicao r, UsuarioAutenticado autor, CancellationToken ct);
    Task<bool> RemoverServicoAsync(long id, long itemId, UsuarioAutenticado autor, CancellationToken ct);
    Task AdicionarPecaAsync(long id, long pecaId, int quantidade, UsuarioAutenticado autor, CancellationToken ct);
    Task RemoverPecaAsync(long id, long pecaId, int? quantidade, UsuarioAutenticado autor, CancellationToken ct);
}

public interface IRepositorioPagamentos
{
    Task<string> ListarAsync(long? osId, DateOnly? de, DateOnly? ate, Paginacao p, CancellationToken ct);
    Task<long> RegistrarAsync(PagamentoRequisicao r, UsuarioAutenticado autor, CancellationToken ct);
}

public interface IRepositorioRelatorios
{
    Task<string> PainelAsync(UsuarioAutenticado u, CancellationToken ct);
    Task<string> FaturamentoDiarioAsync(DateOnly de, DateOnly ate, CancellationToken ct);
    Task<string> FaturamentoMensalAsync(int meses, CancellationToken ct);
    Task<string> EstoqueCriticoAsync(CancellationToken ct);
    Task<string> OsPorStatusAsync(CancellationToken ct);
    Task<string> AuditoriaAsync(string? tabela, long? registroId, Paginacao p, CancellationToken ct);
}

public interface IRepositorioPonto
{
    /// <summary>Jornada, marcações de hoje do usuário e a próxima marcação esperada.</summary>
    Task<string> HojeAsync(long usuarioId, CancellationToken ct);
    /// <summary>Registra a marcação com o horário do servidor (o próprio usuário).</summary>
    Task RegistrarAsync(UsuarioAutenticado usuario, string tipo, string origem, CancellationToken ct);
    Task<long> AjustarAsync(AjustePonto ajuste, UsuarioAutenticado admin, CancellationToken ct);
    Task<string> RelatorioAsync(DateOnly de, DateOnly ate, long? usuarioId, bool somenteIrregulares, CancellationToken ct);
    Task<string> JornadaAsync(CancellationToken ct);
    Task AtualizarJornadaAsync(Jornada jornada, UsuarioAutenticado autor, CancellationToken ct);

    /// <summary>Hash do PIN e bloqueio vigente (null se o usuário não existe ou está inativo).</summary>
    Task<(string? HashPin, DateTimeOffset? Bloqueio)?> CredencialPinAsync(long usuarioId, CancellationToken ct);
    /// <summary>Registra PIN errado; na 5ª falha seguida, bloqueia por 15 minutos.</summary>
    Task<(int Restantes, DateTimeOffset? Bloqueio)> FalhaPinAsync(long usuarioId, CancellationToken ct);
    Task ZerarFalhasPinAsync(long usuarioId, CancellationToken ct);
}

public interface IRepositorioSincronizacao
{
    /// <summary>
    /// Aplica uma operação offline de forma idempotente e atômica (operação + registro
    /// em sincronizacoes na mesma transação).
    /// </summary>
    Task<ResultadoOperacaoSync> AplicarAsync(OperacaoSync op, UsuarioAutenticado u, CancellationToken ct);
}
