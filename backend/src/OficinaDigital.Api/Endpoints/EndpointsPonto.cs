using Microsoft.AspNetCore.Mvc;
using OficinaDigital.Api.Infra;
using OficinaDigital.Api.Seguranca;
using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Portas;
using OficinaDigital.Application.Validacao;

namespace OficinaDigital.Api.Endpoints;

/// <summary>
/// Controle de ponto.
///   Qualquer funcionário: ver o próprio dia e bater o próprio ponto (horário do servidor).
///   Admin: relatório de horas/atrasos, inclusão de marcação esquecida e jornada padrão.
/// </summary>
public static class EndpointsPonto
{
    private const int PeriodoMaximoDias = 93;
    public const string PoliticaLimitePonto = "ponto";

    /// <summary>Erro no campo "pin" (400): o formulário mostra a mensagem junto do campo.</summary>
    private static IResult ErroPin(string mensagem) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["pin"] = [mensagem] },
            title: "PIN de ponto", detail: mensagem);

    private static IResult PinBloqueado(DateTimeOffset ate)
    {
        var hora = ate.ToOffset(TimeSpan.FromHours(-3)).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        return Results.Problem(statusCode: StatusCodes.Status429TooManyRequests, title: "PIN bloqueado",
            detail: $"PIN bloqueado por excesso de tentativas até {hora}. Para liberar antes, peça ao administrador um PIN novo.");
    }

    public static void MapearPonto(this RouteGroupBuilder api)
    {
        var grupo = api.MapGroup("/ponto").WithTags("Ponto");

        grupo.MapGet("/hoje", async (IRepositorioPonto repo, HttpContext http, CancellationToken ct) =>
            Respostas.Json(await repo.HojeAsync(http.User.Usuario().Id, ct)));

        // O usuário vem sempre do token (ninguém bate ponto por outra pessoa) e confirma
        // com o próprio PIN: mesmo num celular aberto por outro, só quem sabe o PIN registra.
        grupo.MapPost("/", async (RegistroPontoRequisicao? corpo, IRepositorioPonto repo, IHashSenha hash,
                HttpContext http, ILoggerFactory logs, CancellationToken ct) =>
            {
                var v = ValidadorRequisicoes.RegistroPonto(corpo);
                if (!v.Ok) return Respostas.Invalido(v);
                var u = http.User.Usuario();

                var credencial = await repo.CredencialPinAsync(u.Id, ct);
                if (credencial is not { HashPin: not null } c)
                    return ErroPin("Você ainda não tem PIN de ponto. Peça ao administrador para cadastrar.");
                if (c.Bloqueio is { } ate)
                    return PinBloqueado(ate);

                if (!hash.Verificar(v.Valor!.Pin!, c.HashPin))
                {
                    var (restantes, bloqueio) = await repo.FalhaPinAsync(u.Id, ct);
                    logs.CreateLogger("Ponto").LogWarning("PIN de ponto incorreto para o usuário {UsuarioId}", u.Id);
                    return bloqueio is { } b
                        ? PinBloqueado(b)
                        : ErroPin($"PIN incorreto. Restam {restantes} tentativa(s) antes do bloqueio.");
                }

                await repo.ZerarFalhasPinAsync(u.Id, ct);
                await repo.RegistrarAsync(u, v.Valor.Tipo!, v.Valor.Origem!, ct);
                return Respostas.Json(await repo.HojeAsync(u.Id, ct));
            })
            .RequireRateLimiting(PoliticaLimitePonto);

        grupo.MapGet("/jornada", async (IRepositorioPonto repo, CancellationToken ct) =>
            Respostas.Json(await repo.JornadaAsync(ct)));

        grupo.MapPut("/jornada", async (JornadaRequisicao? corpo, IRepositorioPonto repo, HttpContext http, CancellationToken ct) =>
            {
                var v = ValidadorRequisicoes.JornadaDeTrabalho(corpo);
                if (!v.Ok) return Respostas.Invalido(v);
                await repo.AtualizarJornadaAsync(v.Valor!, http.User.Usuario(), ct);
                return Respostas.Json(await repo.JornadaAsync(ct));
            })
            .RequireAuthorization(Politicas.Admin);

        grupo.MapGet("/relatorio", async (DateOnly? de, DateOnly? ate, [FromQuery(Name = "usuario_id")] long? usuarioId,
                [FromQuery(Name = "somente_irregulares")] bool? somenteIrregulares,
                IRepositorioPonto repo, TimeProvider relogio, CancellationToken ct) =>
            {
                var hoje = EndpointsOrdens.HojeBrasil(relogio);
                var fim = ate ?? hoje;
                var inicio = de ?? new DateOnly(fim.Year, fim.Month, 1);
                if (inicio > fim) return Respostas.Requisicao("Período inválido: 'de' maior que 'ate'.");
                if (fim.DayNumber - inicio.DayNumber > PeriodoMaximoDias)
                    return Respostas.Requisicao($"Período máximo de {PeriodoMaximoDias} dias.");
                return Respostas.Json(await repo.RelatorioAsync(inicio, fim, usuarioId, somenteIrregulares ?? false, ct));
            })
            .RequireAuthorization(Politicas.Admin);

        grupo.MapPost("/ajustes", async (AjustePontoRequisicao? corpo, IRepositorioPonto repo, HttpContext http,
                TimeProvider relogio, CancellationToken ct) =>
            {
                var v = ValidadorRequisicoes.AjusteDePonto(corpo, EndpointsOrdens.HojeBrasil(relogio));
                if (!v.Ok) return Respostas.Invalido(v);
                var id = await repo.AjustarAsync(v.Valor!, http.User.Usuario(), ct);
                return Results.Created($"/api/ponto/ajustes/{id}", new { id });
            })
            .RequireAuthorization(Politicas.Admin);
    }
}
