using System.Diagnostics.Metrics;
using OficinaDigital.Application.Contratos;
using OficinaDigital.Domain;

namespace OficinaDigital.Api.Monitoramento;

/// <summary>
/// Métricas de negócio da oficina (System.Diagnostics.Metrics, coletadas pelo
/// OpenTelemetry e expostas em /metrics). Nomes no Prometheus:
///   oficina_os_abertas_total
///   oficina_pagamentos_registrados_total{forma}
///   oficina_pagamentos_valor_reais_total{forma}
///   oficina_sync_operacoes_total{tipo, resultado}
/// Os rótulos têm valores fechados (sem dados do cliente), para não explodir a
/// cardinalidade nem vazar informação.
/// </summary>
public sealed class MetricasOficina
{
    public const string NomeMedidor = "OficinaDigital";

    private readonly Counter<long> _osAbertas;
    private readonly Counter<long> _pagamentos;
    private readonly Counter<double> _valorPago;
    private readonly Counter<long> _sync;

    public MetricasOficina(IMeterFactory fabrica)
    {
        var medidor = fabrica.Create(NomeMedidor);
        _osAbertas = medidor.CreateCounter<long>("oficina.os.abertas", "{os}", "Ordens de serviço abertas");
        _pagamentos = medidor.CreateCounter<long>("oficina.pagamentos.registrados", "{pagamento}", "Pagamentos registrados");
        _valorPago = medidor.CreateCounter<double>("oficina.pagamentos.valor_reais", "{real}", "Valor recebido em pagamentos (R$)");
        _sync = medidor.CreateCounter<long>("oficina.sync.operacoes", "{operacao}", "Operações do modo offline processadas no /api/sync");
    }

    public void OsAberta() => _osAbertas.Add(1);

    public void PagamentoRegistrado(string forma, decimal valor)
    {
        var rotulo = new KeyValuePair<string, object?>("forma", FormasPagamento.Todas.Contains(forma) ? forma : "outra");
        _pagamentos.Add(1, rotulo);
        _valorPago.Add((double)valor, rotulo);
    }

    /// <summary>resultado: aplicada, duplicada, rejeitada ou pendente (falha temporária).</summary>
    public void OperacaoSync(string? tipo, ResultadoOperacaoSync resultado)
    {
        var tipoRotulo = tipo is not null && TiposOperacaoSync.Todos.Contains(tipo) ? tipo : "invalido";
        var situacao = resultado switch
        {
            { Duplicada: true } => "duplicada",
            { Sucesso: true } => "aplicada",
            { Definitivo: true } => "rejeitada",
            _ => "pendente",
        };
        _sync.Add(1, new KeyValuePair<string, object?>("tipo", tipoRotulo), new KeyValuePair<string, object?>("resultado", situacao));
    }
}
