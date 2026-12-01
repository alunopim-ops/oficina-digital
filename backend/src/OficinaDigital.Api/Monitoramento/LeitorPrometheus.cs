using System.Globalization;
using System.Text;
using OpenTelemetry;
using OpenTelemetry.Metrics;

namespace OficinaDigital.Api.Monitoramento;

/// <summary>
/// Leitor de métricas do OpenTelemetry no modelo "pull": cada GET /metrics pede uma
/// coleta ao SDK e devolve o resultado no formato de texto do Prometheus (0.0.4).
///
/// Por que não o pacote OpenTelemetry.Exporter.Prometheus.AspNetCore: até hoje ele
/// só existe em versão beta, e o projeto usa apenas pacotes estáveis. Este leitor
/// usa a API pública e estável do SDK (BaseExportingMetricReader + BaseExporter).
/// </summary>
public sealed class LeitorPrometheus : BaseExportingMetricReader
{
    private readonly ExportadorTextoPrometheus _exportador;
    private readonly object _trava = new();

    public LeitorPrometheus() : this(new ExportadorTextoPrometheus()) { }

    private LeitorPrometheus(ExportadorTextoPrometheus exportador) : base(exportador) => _exportador = exportador;

    /// <summary>Coleta agora e devolve o texto no formato do Prometheus.</summary>
    public string Coletar(int limiteMs = 5000)
    {
        lock (_trava)
        {
            _exportador.Iniciar();
            Collect(limiteMs);
            return _exportador.Texto;
        }
    }

    private sealed class ExportadorTextoPrometheus : BaseExporter<Metric>
    {
        private StringBuilder _texto = new();

        public string Texto => _texto.ToString();

        public void Iniciar() => _texto = new StringBuilder();

        public override ExportResult Export(in Batch<Metric> lote)
        {
            foreach (var metrica in lote) FormatoPrometheus.Escrever(_texto, metrica);
            return ExportResult.Success;
        }
    }
}

/// <summary>
/// Conversão de métricas do OpenTelemetry para o formato de texto do Prometheus,
/// seguindo a convenção de nomes da especificação OpenTelemetry → Prometheus:
/// pontos viram "_", a unidade vira sufixo (s → _seconds, By → _bytes; anotações
/// entre chaves, como {os}, são omitidas) e contadores ganham "_total".
/// </summary>
public static class FormatoPrometheus
{
    public static void Escrever(StringBuilder sb, Metric metrica)
    {
        var tipo = metrica.MetricType switch
        {
            MetricType.LongSum or MetricType.DoubleSum => "counter",
            MetricType.LongSumNonMonotonic or MetricType.DoubleSumNonMonotonic or MetricType.LongGauge or MetricType.DoubleGauge => "gauge",
            MetricType.Histogram => "histogram",
            _ => null, // histograma exponencial: não usado neste projeto
        };
        if (tipo is null) return;

        var nome = Nome(metrica.Name, metrica.Unit, contador: tipo == "counter");
        if (!string.IsNullOrWhiteSpace(metrica.Description))
            sb.Append("# HELP ").Append(nome).Append(' ').Append(EscaparAjuda(metrica.Description)).Append('\n');
        sb.Append("# TYPE ").Append(nome).Append(' ').Append(tipo).Append('\n');

        foreach (ref readonly var ponto in metrica.GetMetricPoints())
        {
            var rotulos = Rotulos(ponto.Tags);
            switch (metrica.MetricType)
            {
                case MetricType.LongSum or MetricType.LongSumNonMonotonic:
                    Linha(sb, nome, rotulos, null, ponto.GetSumLong().ToString(CultureInfo.InvariantCulture));
                    break;
                case MetricType.DoubleSum or MetricType.DoubleSumNonMonotonic:
                    Linha(sb, nome, rotulos, null, Numero(ponto.GetSumDouble()));
                    break;
                case MetricType.LongGauge:
                    Linha(sb, nome, rotulos, null, ponto.GetGaugeLastValueLong().ToString(CultureInfo.InvariantCulture));
                    break;
                case MetricType.DoubleGauge:
                    Linha(sb, nome, rotulos, null, Numero(ponto.GetGaugeLastValueDouble()));
                    break;
                case MetricType.Histogram:
                    long acumulado = 0;
                    foreach (var balde in ponto.GetHistogramBuckets())
                    {
                        acumulado += balde.BucketCount; // Prometheus usa contagem acumulada por limite
                        var le = double.IsPositiveInfinity(balde.ExplicitBound) ? "+Inf" : Numero(balde.ExplicitBound);
                        Linha(sb, nome + "_bucket", rotulos, le, acumulado.ToString(CultureInfo.InvariantCulture));
                    }
                    Linha(sb, nome + "_sum", rotulos, null, Numero(ponto.GetHistogramSum()));
                    Linha(sb, nome + "_count", rotulos, null, ponto.GetHistogramCount().ToString(CultureInfo.InvariantCulture));
                    break;
            }
        }
    }

    /// <summary>"http.server.request.duration" + "s" → "http_server_request_duration_seconds".</summary>
    public static string Nome(string nomeOtel, string? unidade, bool contador)
    {
        var nome = Sanitizar(nomeOtel);
        var sufixo = SufixoUnidade(unidade);
        if (sufixo is not null && !nome.EndsWith("_" + sufixo, StringComparison.Ordinal)) nome += "_" + sufixo;
        if (contador && !nome.EndsWith("_total", StringComparison.Ordinal)) nome += "_total";
        return nome;
    }

    private static string? SufixoUnidade(string? unidade) => unidade switch
    {
        null or "" or "1" => null,
        "s" => "seconds",
        "ms" => "milliseconds",
        "By" => "bytes",
        _ when unidade.StartsWith('{') => null, // anotação (ex.: {os}) não vira sufixo
        _ => Sanitizar(unidade),
    };

    public static string Sanitizar(string texto)
    {
        var sb = new StringBuilder(texto.Length);
        foreach (var c in texto)
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '_' or ':' ? c : '_');
        while (sb.ToString().Contains("__", StringComparison.Ordinal)) sb.Replace("__", "_");
        if (sb.Length > 0 && char.IsAsciiDigit(sb[0])) sb.Insert(0, '_');
        return sb.ToString();
    }

    private static string Rotulos(ReadOnlyTagCollection tags)
    {
        var sb = new StringBuilder();
        foreach (var tag in tags)
        {
            if (sb.Length > 0) sb.Append(',');
            sb.Append(Sanitizar(tag.Key)).Append("=\"").Append(EscaparValor(Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? "")).Append('"');
        }
        return sb.ToString();
    }

    private static void Linha(StringBuilder sb, string nome, string rotulos, string? le, string valor)
    {
        sb.Append(nome);
        if (rotulos.Length > 0 || le is not null)
        {
            sb.Append('{').Append(rotulos);
            if (le is not null) sb.Append(rotulos.Length > 0 ? "," : "").Append("le=\"").Append(le).Append('"');
            sb.Append('}');
        }
        sb.Append(' ').Append(valor).Append('\n');
    }

    private static string Numero(double v) =>
        double.IsNaN(v) ? "NaN"
        : double.IsPositiveInfinity(v) ? "+Inf"
        : double.IsNegativeInfinity(v) ? "-Inf"
        : v.ToString(CultureInfo.InvariantCulture);

    public static string EscaparValor(string v) => v.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");

    private static string EscaparAjuda(string v) => v.Replace("\\", "\\\\").Replace("\n", "\\n");
}
