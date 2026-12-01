using System.Diagnostics;
using System.Text.RegularExpressions;

namespace OficinaDigital.Api.Monitoramento;

/// <summary>
/// ID de correlação por requisição. Aceita o cabeçalho X-Correlation-Id (até 64
/// caracteres de [A-Za-z0-9._-]); se faltar ou vier fora do formato, gera um novo.
/// O ID volta no cabeçalho da resposta, entra em todos os logs da requisição (escopo
/// "CorrelationId" no JSON) e na atividade do OpenTelemetry.
/// </summary>
public sealed partial class CorrelacaoRequisicao(RequestDelegate proximo, ILogger<CorrelacaoRequisicao> log)
{
    public const string Cabecalho = "X-Correlation-Id";

    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Formato();

    public static string Resolver(string? recebido) =>
        recebido is not null && Formato().IsMatch(recebido) ? recebido : Guid.NewGuid().ToString("N");

    public async Task InvokeAsync(HttpContext contexto)
    {
        var id = Resolver(contexto.Request.Headers[Cabecalho].ToString());
        contexto.TraceIdentifier = id;
        Activity.Current?.SetTag("correlation.id", id);
        contexto.Response.OnStarting(() =>
        {
            contexto.Response.Headers[Cabecalho] = id;
            return Task.CompletedTask;
        });

        using (log.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id }))
            await proximo(contexto);
    }
}

/// <summary>
/// /metrics só para a rede interna: requisição que chegou por proxy (nginx ou o
/// servidor local, que sempre mandam X-Forwarded-For) recebe 404. Roda antes do
/// UseForwardedHeaders, que removeria o cabeçalho.
/// </summary>
public sealed class ProtecaoMetricas(RequestDelegate proximo)
{
    public const string Caminho = "/metrics";

    public Task InvokeAsync(HttpContext contexto)
    {
        if (contexto.Request.Path.StartsWithSegments(Caminho)
            && (contexto.Request.Headers.ContainsKey("X-Forwarded-For") || contexto.Request.Headers.ContainsKey("X-Real-IP")))
        {
            contexto.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }
        return proximo(contexto);
    }
}
