using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Erros;
using OficinaDigital.Application.Portas;
using OficinaDigital.Application.Servicos;
using OficinaDigital.Domain;
using OficinaDigital.Domain.Estoque;
using OficinaDigital.Domain.OrdensServico;

namespace OficinaDigital.Tests.Dominio;

/// <summary>
/// O serviço valida no domínio ANTES de chamar a procedure: quando a regra recusa,
/// a procedure não é chamada (erro cedo e claro); quando aceita, a procedure é
/// chamada e continua sendo a palavra final.
/// </summary>
public class ServicoOrdemServicoTests
{
    private static readonly UsuarioAutenticado Atendente = new(2, "atendente@oficina.local", "Atendente", Perfis.Atendente);

    private sealed class Falsos : IRepositorioOrdens, IRepositorioPecas, IRepositorioPagamentos
    {
        public OrdemServico? Os { get; set; }
        public Peca? Peca { get; set; }
        public List<string> Chamadas { get; } = [];

        public Task<OrdemServico?> ObterParaRegrasAsync(long id, UsuarioAutenticado u, CancellationToken ct) => Task.FromResult(Os);
        public Task<Peca?> ObterParaEstoqueAsync(long id, CancellationToken ct) => Task.FromResult(Peca);
        public Task AtualizarStatusAsync(long id, string status, UsuarioAutenticado autor, CancellationToken ct) { Chamadas.Add($"status:{status}"); return Task.CompletedTask; }
        public Task<bool> AtualizarAsync(long id, OsAtualizacaoRequisicao r, UsuarioAutenticado autor, CancellationToken ct) { Chamadas.Add("atualizar"); return Task.FromResult(true); }
        public Task AdicionarPecaAsync(long id, long pecaId, int quantidade, UsuarioAutenticado autor, CancellationToken ct) { Chamadas.Add($"peca:{quantidade}"); return Task.CompletedTask; }
        public Task<long> RegistrarAsync(PagamentoRequisicao r, UsuarioAutenticado autor, CancellationToken ct) { Chamadas.Add($"pagamento:{r.Valor}"); return Task.FromResult(99L); }

        // Não usados por estes testes.
        public Task<string> ListarAsync(FiltroOs filtro, UsuarioAutenticado u, CancellationToken ct) => throw new NotSupportedException();
        public Task<string?> ObterAsync(long id, UsuarioAutenticado u, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> AcessivelAsync(long id, UsuarioAutenticado u, CancellationToken ct) => throw new NotSupportedException();
        public Task<long> CriarAsync(OsCriacaoRequisicao r, UsuarioAutenticado autor, CancellationToken ct) => throw new NotSupportedException();
        public Task<long> AdicionarServicoAsync(long id, ItemServicoRequisicao r, UsuarioAutenticado autor, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> RemoverServicoAsync(long id, long itemId, UsuarioAutenticado autor, CancellationToken ct) => throw new NotSupportedException();
        public Task RemoverPecaAsync(long id, long pecaId, int? quantidade, UsuarioAutenticado autor, CancellationToken ct) => throw new NotSupportedException();
        public Task<string> ListarAsync(string? busca, bool somenteAtivas, Paginacao p, CancellationToken ct) => throw new NotSupportedException();
        public Task<string?> ObterAsync(long id, CancellationToken ct) => throw new NotSupportedException();
        public Task<long> CriarAsync(PecaRequisicao r, UsuarioAutenticado autor, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> AtualizarAsync(long id, PecaRequisicao r, UsuarioAutenticado autor, CancellationToken ct) => throw new NotSupportedException();
        public Task EntradaEstoqueAsync(long id, int quantidade, UsuarioAutenticado autor, CancellationToken ct) => throw new NotSupportedException();
        public Task<string> AlertasAbertosAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<string> ListarAsync(long? osId, DateOnly? de, DateOnly? ate, Paginacao p, CancellationToken ct) => throw new NotSupportedException();
    }

    private static (ServicoOrdemServico, Falsos) Criar(string status = "em_andamento", decimal pago = 0m)
    {
        var f = new Falsos { Os = OrdemServico.Reconstituir(7, status, 150m, 50m, 0m, pago, 3) };
        return (new ServicoOrdemServico(f, f, f), f);
    }

    [Fact]
    public async Task Transicao_invalida_nao_chama_a_procedure()
    {
        var (s, f) = Criar("aberta");
        await Assert.ThrowsAsync<RegraDeNegocioException>(() => s.AlterarStatusAsync(7, "concluida", Atendente, default));
        Assert.Empty(f.Chamadas);
        await s.AlterarStatusAsync(7, "em_andamento", Atendente, default);
        Assert.Equal(["status:em_andamento"], f.Chamadas);
    }

    [Fact]
    public async Task Os_inexistente_ou_de_outro_mecanico_vira_404()
    {
        var (s, f) = Criar();
        f.Os = null;
        await Assert.ThrowsAsync<RecursoNaoEncontradoException>(() => s.AlterarStatusAsync(7, "concluida", Atendente, default));
    }

    [Fact]
    public async Task Pagamento_acima_do_saldo_nao_chama_a_procedure()
    {
        var (s, f) = Criar(pago: 150m);
        var r = new PagamentoRequisicao(7, 60m, "pix", 1, null);
        var e = await Assert.ThrowsAsync<RegraDeNegocioException>(() => s.RegistrarPagamentoAsync(r, Atendente, default));
        Assert.Contains("ultrapassa o saldo", e.Message);
        Assert.Empty(f.Chamadas);
        Assert.Equal(99, await s.RegistrarPagamentoAsync(r with { Valor = 50m }, Atendente, default));
    }

    [Fact]
    public async Task Peca_sem_estoque_nao_chama_a_procedure()
    {
        var (s, f) = Criar();
        f.Peca = Peca.Reconstituir(5, "Vela", 2, 8, true);
        await Assert.ThrowsAsync<RegraDeNegocioException>(() => s.AdicionarPecaAsync(7, 5, 3, Atendente, default));
        f.Peca = null;
        await Assert.ThrowsAsync<RecursoNaoEncontradoException>(() => s.AdicionarPecaAsync(7, 5, 1, Atendente, default));
        f.Peca = Peca.Reconstituir(5, "Vela", 2, 8, true);
        await s.AdicionarPecaAsync(7, 5, 2, Atendente, default);
        Assert.Equal(["peca:2"], f.Chamadas);
    }

    [Fact]
    public async Task Desconto_invalido_nao_chama_a_procedure()
    {
        var (s, f) = Criar();
        var r = new OsAtualizacaoRequisicao(null, null, null, 500m, null);
        Assert.Equal("O desconto não pode ser maior que o valor da OS.",
            (await Assert.ThrowsAsync<RegraDeNegocioException>(() => s.AtualizarAsync(7, r, Atendente, default))).Message);
        Assert.Empty(f.Chamadas);
    }
}
