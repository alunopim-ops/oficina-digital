using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Erros;
using OficinaDigital.Application.Portas;
using OficinaDigital.Domain;
using OficinaDigital.Domain.OrdensServico;
using OficinaDigital.Domain.Pagamentos;

namespace OficinaDigital.Application.Servicos;

/// <summary>
/// Casos de uso da OS que têm regra de negócio. Cada um carrega a OS como entidade,
/// aplica a regra no domínio (erro cedo e claro, sem ida à procedure) e, se passar,
/// chama a procedure, que revalida com as linhas travadas: o banco continua sendo a
/// palavra final (concorrência entre requisições).
/// </summary>
public sealed class ServicoOrdemServico(IRepositorioOrdens ordens, IRepositorioPecas pecas, IRepositorioPagamentos pagamentos)
{
    private const string OsNaoEncontrada = "Ordem de serviço não encontrada.";

    /// <exception cref="RegraDeNegocioException">Transição inválida, cancelamento com pagamento ou entrega sem quitação.</exception>
    /// <exception cref="RecursoNaoEncontradoException">OS inexistente ou de outro mecânico.</exception>
    public async Task AlterarStatusAsync(long id, string status, UsuarioAutenticado u, CancellationToken ct)
    {
        var os = await CarregarAsync(id, u, ct);
        os.AlterarStatus(status);
        await ordens.AtualizarStatusAsync(id, status, u, ct);
    }

    /// <summary>Atualiza dados da OS; o desconto passa pela regra do domínio.</summary>
    public async Task AtualizarAsync(long id, OsAtualizacaoRequisicao r, UsuarioAutenticado u, CancellationToken ct)
    {
        var os = await CarregarAsync(id, u, ct);
        if (r.Desconto is { } desconto) os.AplicarDesconto(desconto);
        if (r.MecanicoId is { } mecanico) os.AtribuirMecanico(mecanico);
        await ordens.AtualizarAsync(id, r, u, ct);
    }

    /// <summary>Lança peça na OS: a OS precisa aceitar itens e a peça precisa ter estoque.</summary>
    public async Task AdicionarPecaAsync(long id, long pecaId, int quantidade, UsuarioAutenticado u, CancellationToken ct)
    {
        var os = await CarregarAsync(id, u, ct);
        os.GarantirQueAceitaItens();
        var peca = await pecas.ObterParaEstoqueAsync(pecaId, ct) ?? throw new RecursoNaoEncontradoException("Peça não encontrada.");
        peca.BaixarEstoque(quantidade);
        await ordens.AdicionarPecaAsync(id, pecaId, quantidade, u, ct);
    }

    /// <summary>Registra pagamento: a forma (Strategy) valida o parcelamento e a OS, o saldo.</summary>
    public async Task<long> RegistrarPagamentoAsync(PagamentoRequisicao r, UsuarioAutenticado u, CancellationToken ct)
    {
        var os = await CarregarAsync(r.OsId!.Value, u, ct);
        os.RegistrarPagamento(r.Valor!.Value, FormaPagamento.De(r.Forma), r.Parcelas ?? 1);
        return await pagamentos.RegistrarAsync(r, u, ct);
    }

    private async Task<OrdemServico> CarregarAsync(long id, UsuarioAutenticado u, CancellationToken ct) =>
        await ordens.ObterParaRegrasAsync(id, u, ct) ?? throw new RecursoNaoEncontradoException(OsNaoEncontrada);
}
