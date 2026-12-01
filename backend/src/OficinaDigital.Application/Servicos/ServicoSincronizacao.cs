using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Portas;
using OficinaDigital.Application.Validacao;

namespace OficinaDigital.Application.Servicos;

/// <summary>
/// Processa o lote do modo offline (/api/sync) na ordem em que as operações foram
/// feitas no aparelho. Regras:
///  * operação inválida → falha definitiva (o app descarta e avisa o mecânico);
///  * operação já processada (mesmo id) → devolve o resultado anterior, sem reaplicar;
///  * falha temporária (ex.: banco indisponível) → interrompe o lote; as restantes
///    voltam como não definitivas para preservar a ordem no próximo envio.
/// </summary>
public sealed class ServicoSincronizacao(IRepositorioSincronizacao repositorio)
{
    public async Task<IReadOnlyList<ResultadoOperacaoSync>> ProcessarAsync(
        IReadOnlyList<OperacaoSync?> operacoes, UsuarioAutenticado usuario, CancellationToken ct)
    {
        var resultados = new List<ResultadoOperacaoSync>(operacoes.Count);
        var interrompido = false;

        foreach (var op in operacoes)
        {
            if (interrompido)
            {
                resultados.Add(new(op?.Id, false, false, false, "Não processada: falha temporária em operação anterior."));
                continue;
            }

            var erro = ValidadorRequisicoes.OperacaoSync(op, usuario.Perfil);
            if (erro is not null)
            {
                resultados.Add(new(op?.Id, false, true, false, erro));
                continue;
            }

            var resultado = await repositorio.AplicarAsync(op!, usuario, ct);
            resultados.Add(resultado);
            if (!resultado.Sucesso && !resultado.Definitivo) interrompido = true;
        }

        return resultados;
    }
}
