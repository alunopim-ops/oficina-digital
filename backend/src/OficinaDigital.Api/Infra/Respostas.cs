using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using OficinaDigital.Application.Validacao;

namespace OficinaDigital.Api.Infra;

/// <summary>Atalhos para respostas padronizadas.</summary>
public static class Respostas
{
    /// <summary>Devolve JSON já serializado pelo PostgreSQL.</summary>
    public static IResult Json(string json) => Results.Text(json, "application/json; charset=utf-8");

    public static IResult JsonOuNaoEncontrado(string? json, string mensagem = "Registro não encontrado.") =>
        json is null ? NaoEncontrado(mensagem) : Json(json);

    public static IResult Invalido<T>(Resultado<T> resultado) =>
        Results.ValidationProblem(resultado.Erros.ToDictionary(kv => kv.Key, kv => kv.Value),
            title: "Dados inválidos", detail: "Corrija os campos destacados.");

    public static IResult NaoEncontrado(string mensagem = "Registro não encontrado.") =>
        Results.Problem(statusCode: 404, title: "Registro não encontrado", detail: mensagem);

    public static IResult Proibido(string mensagem) =>
        Results.Problem(statusCode: 403, title: "Acesso negado", detail: mensagem);

    public static IResult Requisicao(string mensagem) =>
        Results.Problem(statusCode: 400, title: "Requisição inválida", detail: mensagem);
}

/// <summary>Prontidão: o banco responde a um SELECT 1 em até 3 segundos.</summary>
public sealed class VerificacaoBanco(NpgsqlDataSource fonte) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(TimeSpan.FromSeconds(3));
            await using var cmd = fonte.CreateCommand("SELECT 1");
            await cmd.ExecuteScalarAsync(limite.Token);
            return HealthCheckResult.Healthy();
        }
        catch (Exception e)
        {
            return HealthCheckResult.Unhealthy("Banco de dados indisponível.", e);
        }
    }

    /// <summary>Resposta JSON enxuta, sem detalhes de exceção.</summary>
    public static Task EscreverResposta(HttpContext contexto, HealthReport relatorio)
    {
        contexto.Response.ContentType = "application/json; charset=utf-8";
        var status = relatorio.Status == HealthStatus.Healthy ? "ok" : "indisponivel";
        var verificacoes = relatorio.Entries.ToDictionary(e => e.Key, e => e.Value.Status == HealthStatus.Healthy ? "ok" : "indisponivel");
        return contexto.Response.WriteAsJsonAsync(new { status, verificacoes });
    }

    public static HealthCheckOptions Opcoes(Func<HealthCheckRegistration, bool> filtro) => new()
    {
        Predicate = filtro,
        ResponseWriter = EscreverResposta,
        ResultStatusCodes =
        {
            [HealthStatus.Healthy] = StatusCodes.Status200OK,
            [HealthStatus.Degraded] = StatusCodes.Status200OK,
            [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable,
        },
    };
}
