using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using OficinaDigital.Api.Monitoramento;
using OficinaDigital.Application.Contratos;
using OpenTelemetry;
using OpenTelemetry.Metrics;

namespace OficinaDigital.Tests.Monitoramento;

/// <summary>Captura todos os logs (mensagem, exceção e escopos) para inspeção.</summary>
public sealed class LogsCapturados : ILoggerProvider, ISupportExternalScope
{
    private IExternalScopeProvider _escopos = new LoggerExternalScopeProvider();
    public ConcurrentQueue<string> Linhas { get; } = new();
    public string Tudo => string.Join('\n', Linhas);

    public ILogger CreateLogger(string categoria) => new Registrador(this, categoria);
    public void SetScopeProvider(IExternalScopeProvider escopos) => _escopos = escopos;
    public void Dispose() { }

    private sealed class Registrador(LogsCapturados dono, string categoria) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => dono._escopos.Push(state);
        public bool IsEnabled(LogLevel nivel) => true;

        public void Log<TState>(LogLevel nivel, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> formatar)
        {
            var sb = new StringBuilder($"{nivel} {categoria}: {formatar(state, ex)} {ex}");
            dono._escopos.ForEachScope((escopo, s) =>
            {
                if (escopo is IEnumerable<KeyValuePair<string, object>> pares)
                    foreach (var (k, v) in pares) s.Append($" [{k}={v}]");
                else s.Append($" [{escopo}]");
            }, sb);
            dono.Linhas.Enqueue(sb.ToString());
        }
    }
}

/// <summary>API em memória, sem banco (a conexão aponta para uma porta fechada).</summary>
public sealed class FabricaApi : WebApplicationFactory<Program>
{
    public const string SenhaDoBanco = "SenhaDoBancoQueNaoPodeVazar";
    public LogsCapturados Logs { get; } = new();

    public FabricaApi()
    {
        // Variáveis de ambiente: lidas já no CreateBuilder do Program (a chave JWT é exigida na partida).
        Environment.SetEnvironmentVariable("Jwt__Chave", "chave-somente-para-os-testes-de-integracao-0123456789");
        Environment.SetEnvironmentVariable("ConnectionStrings__Oficina",
            $"Host=127.0.0.1;Port=1;Database=x;Username=x;Password={SenhaDoBanco};Timeout=1");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureLogging(l => l.AddProvider(Logs).SetMinimumLevel(LogLevel.Trace));
    }
}

public class MonitoramentoIntegracaoTests(FabricaApi fabrica) : IClassFixture<FabricaApi>
{
    private const string Cabecalho = CorrelacaoRequisicao.Cabecalho;

    [Fact]
    public async Task Gera_id_de_correlacao_quando_falta()
    {
        var r = await fabrica.CreateClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Matches("^[0-9a-f]{32}$", r.Headers.GetValues(Cabecalho).Single());
    }

    [Fact]
    public async Task Devolve_o_id_de_correlacao_recebido()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/health");
        req.Headers.Add(Cabecalho, "teste-correlacao.123");
        var r = await fabrica.CreateClient().SendAsync(req);
        Assert.Equal("teste-correlacao.123", r.Headers.GetValues(Cabecalho).Single());
    }

    [Theory]
    [InlineData("com espaco")]
    [InlineData("<script>")]
    public async Task Id_fora_do_formato_e_substituido(string recebido)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/health");
        req.Headers.TryAddWithoutValidation(Cabecalho, recebido);
        var r = await fabrica.CreateClient().SendAsync(req);
        Assert.Matches("^[0-9a-f]{32}$", r.Headers.GetValues(Cabecalho).Single());
    }

    [Fact]
    public void Id_longo_demais_e_substituido() =>
        Assert.Matches("^[0-9a-f]{32}$", CorrelacaoRequisicao.Resolver(new string('a', 65)));

    [Fact]
    public async Task Metrics_expoe_requisicoes_por_rota_status_e_runtime()
    {
        var cliente = fabrica.CreateClient();
        await cliente.GetAsync("/health");
        var r = await cliente.GetAsync("/metrics");
        var texto = await r.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.StartsWith("text/plain", r.Content.Headers.ContentType!.MediaType);
        Assert.Contains("# TYPE http_server_request_duration_seconds histogram", texto);
        // Rótulos em qualquer ordem (o SDK os ordena alfabeticamente).
        Assert.Matches(new Regex("http_server_request_duration_seconds_count\\{(?=[^}]*http_route=\"/health\")(?=[^}]*http_response_status_code=\"200\")[^}]*\\} \\d+"), texto);
        Assert.Contains("dotnet_", texto); // métricas do runtime .NET
    }

    [Theory]
    [InlineData("X-Forwarded-For")]
    [InlineData("X-Real-IP")]
    public async Task Metrics_nao_responde_a_chamada_que_veio_por_proxy(string cabecalhoProxy)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/metrics");
        req.Headers.Add(cabecalhoProxy, "203.0.113.9");
        var r = await fabrica.CreateClient().SendAsync(req);
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.DoesNotContain("http_server", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public void Logs_saem_em_json_com_escopos()
    {
        var opcoes = fabrica.Services.GetRequiredService<IOptionsMonitor<ConsoleLoggerOptions>>().CurrentValue;
        Assert.Equal(ConsoleFormatterNames.Json, opcoes.FormatterName);
        var json = fabrica.Services.GetRequiredService<IOptionsMonitor<JsonConsoleFormatterOptions>>().CurrentValue;
        Assert.True(json.IncludeScopes);
        Assert.True(json.UseUtcTimestamp);
    }

    [Fact]
    public async Task Logs_nunca_contem_senha_pin_token_ou_hash()
    {
        const string senha = "SenhaSecreta-Teste-987";
        const string pin = "4831";
        const string token = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.assinatura-falsa-do-teste";
        var cliente = fabrica.CreateClient();

        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { email = "admin@oficina.local", senha }) };
        req.Headers.Add(Cabecalho, "corr-logs-sem-segredo");
        var login = await cliente.SendAsync(req);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, login.StatusCode); // sem banco: falha controlada

        var ponto = new HttpRequestMessage(HttpMethod.Post, "/api/ponto") { Content = JsonContent.Create(new { tipo = "entrada", pin }) };
        ponto.Headers.Add("Authorization", $"Bearer {token}");
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.SendAsync(ponto)).StatusCode);

        var logs = fabrica.Logs.Tudo;
        Assert.NotEmpty(logs);
        Assert.Contains("[CorrelationId=corr-logs-sem-segredo]", logs); // o erro do login foi registrado com a correlação
        foreach (var segredo in new[] { senha, pin, token, "assinatura-falsa-do-teste", FabricaApi.SenhaDoBanco, "PBKDF2" })
            Assert.DoesNotContain(segredo, logs);
    }
}

/// <summary>Formato de texto do Prometheus gerado pelo leitor próprio.</summary>
public class FormatoPrometheusTests
{
    [Theory]
    [InlineData("http.server.request.duration", "s", false, "http_server_request_duration_seconds")]
    [InlineData("oficina.os.abertas", "{os}", true, "oficina_os_abertas_total")]
    [InlineData("process.memory.usage", "By", false, "process_memory_usage_bytes")]
    [InlineData("fila.tamanho", null, false, "fila_tamanho")]
    [InlineData("ja.tem_total", "{x}", true, "ja_tem_total")]
    public void Nomes_seguem_a_convencao(string nome, string? unidade, bool contador, string esperado) =>
        Assert.Equal(esperado, FormatoPrometheus.Nome(nome, unidade, contador));

    [Fact]
    public void Escapa_valores_de_rotulo() =>
        Assert.Equal("a\\\"b\\\\c\\nd", FormatoPrometheus.EscaparValor("a\"b\\c\nd"));

    private static (MeterProvider, LeitorPrometheus, Meter) Provedor(string nomeMedidor, Action<MeterProviderBuilder>? extra = null)
    {
        var leitor = new LeitorPrometheus();
        var b = Sdk.CreateMeterProviderBuilder().AddMeter(nomeMedidor).AddReader(leitor);
        extra?.Invoke(b);
        return (b.Build()!, leitor, new Meter(nomeMedidor));
    }

    [Fact]
    public void Histograma_tem_baldes_acumulados_soma_e_contagem()
    {
        var (provedor, leitor, medidor) = Provedor("Teste.Histograma", b =>
            b.AddView("tempo", new ExplicitBucketHistogramConfiguration { Boundaries = [1, 5] }));
        using (provedor) using (medidor)
        {
            var h = medidor.CreateHistogram<double>("tempo", "s", "Tempo de teste");
            foreach (var v in new[] { 0.5, 3, 10 }) h.Record(v, new KeyValuePair<string, object?>("rota", "/x"));
            var texto = leitor.Coletar();

            Assert.Contains("# HELP tempo_seconds Tempo de teste", texto);
            Assert.Contains("# TYPE tempo_seconds histogram", texto);
            Assert.Contains("tempo_seconds_bucket{rota=\"/x\",le=\"1\"} 1", texto);
            Assert.Contains("tempo_seconds_bucket{rota=\"/x\",le=\"5\"} 2", texto);
            Assert.Contains("tempo_seconds_bucket{rota=\"/x\",le=\"+Inf\"} 3", texto);
            Assert.Contains("tempo_seconds_sum{rota=\"/x\"} 13.5", texto);
            Assert.Contains("tempo_seconds_count{rota=\"/x\"} 3", texto);
        }
    }

    [Fact]
    public void Contadores_de_negocio_da_oficina()
    {
        var servicos = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var (provedor, leitor, medidor) = Provedor(MetricasOficina.NomeMedidor);
        using (provedor) using (medidor) using (servicos)
        {
            var m = new MetricasOficina(servicos.GetRequiredService<IMeterFactory>());
            m.OsAberta();
            m.OsAberta();
            m.PagamentoRegistrado("pix", 150.5m);
            m.OperacaoSync("status", new ResultadoOperacaoSync(Guid.NewGuid(), true, true, false, null));
            m.OperacaoSync("peca", new ResultadoOperacaoSync(Guid.NewGuid(), false, true, false, "Estoque insuficiente"));
            m.OperacaoSync("apagar_tudo", new ResultadoOperacaoSync(Guid.NewGuid(), false, false, false, null));
            var texto = leitor.Coletar();

            Assert.Contains("# TYPE oficina_os_abertas_total counter", texto);
            Assert.Contains("oficina_os_abertas_total 2", texto);
            Assert.Contains("oficina_pagamentos_registrados_total{forma=\"pix\"} 1", texto);
            Assert.Contains("oficina_pagamentos_valor_reais_total{forma=\"pix\"} 150.5", texto);
            Assert.Matches("oficina_sync_operacoes_total\\{(?=[^}]*tipo=\"status\")(?=[^}]*resultado=\"aplicada\")[^}]*\\} 1", texto);
            Assert.Matches("oficina_sync_operacoes_total\\{(?=[^}]*tipo=\"peca\")(?=[^}]*resultado=\"rejeitada\")[^}]*\\} 1", texto);
            // Tipo vindo do aparelho fora da lista não vira rótulo (cardinalidade controlada).
            Assert.Matches("oficina_sync_operacoes_total\\{(?=[^}]*tipo=\"invalido\")(?=[^}]*resultado=\"pendente\")[^}]*\\} 1", texto);
            Assert.DoesNotContain("apagar_tudo", texto);
        }
    }
}
