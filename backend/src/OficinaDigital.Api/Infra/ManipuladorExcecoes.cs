using Microsoft.AspNetCore.Diagnostics;
using Npgsql;
using OficinaDigital.Application.Erros;
using OficinaDigital.Domain;

namespace OficinaDigital.Api.Infra;

/// <summary>
/// Trata as exceções antes do ExceptionHandlerMiddleware do ASP.NET Core 8, que
/// registra toda exceção como erro (com stack trace), inclusive as esperadas e já
/// traduzidas (CPF duplicado, estoque insuficiente…). Assim o log de erro fica só
/// com o que é erro de verdade; o UseExceptionHandler continua como última defesa.
/// </summary>
public sealed class TraducaoErros(RequestDelegate proximo)
{
    public async Task InvokeAsync(HttpContext contexto, IEnumerable<IExceptionHandler> manipuladores)
    {
        try
        {
            await proximo(contexto);
        }
        catch (Exception excecao) when (!contexto.Response.HasStarted)
        {
            contexto.Response.Clear();
            foreach (var manipulador in manipuladores)
                if (await manipulador.TryHandleAsync(contexto, excecao, contexto.RequestAborted)) return;
            throw;
        }
    }
}

/// <summary>
/// Converte exceções em ProblemDetails (RFC 9457). Erros do PostgreSQL são
/// traduzidos pelo TradutorErroBanco (P0001→400, P0002→404, 23505/23503→409,
/// 23514→400). Detalhes internos nunca vão para o cliente; ficam no log.
/// </summary>
public sealed class ManipuladorExcecoes(ILogger<ManipuladorExcecoes> log, IProblemDetailsService problemas) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext contexto, Exception excecao, CancellationToken ct)
    {
        ErroTraduzido erro;
        switch (excecao)
        {
            // Regra de negócio barrada pelo domínio, antes de ir ao banco: mesmo 400 do P0001.
            case RegraDeNegocioException regra:
                log.LogInformation("Regra de negócio (domínio) em {Caminho}: {Campo}", contexto.Request.Path, regra.Campo);
                erro = new(400, "Regra de negócio violada", regra.Message);
                break;
            case RecursoNaoEncontradoException naoEncontrado:
                erro = new(404, "Registro não encontrado", naoEncontrado.Message);
                break;
            case PostgresException pg:
                erro = TradutorErroBanco.Traduzir(pg.SqlState, pg.MessageText, pg.ConstraintName);
                if (erro.Status >= 500)
                    log.LogError(pg, "Erro do PostgreSQL {SqlState} em {Caminho}", pg.SqlState, contexto.Request.Path);
                else
                    log.LogInformation("Regra do banco {SqlState} ({Restricao}) em {Caminho}", pg.SqlState, pg.ConstraintName, contexto.Request.Path);
                break;
            case NpgsqlException or TimeoutException:
                log.LogError(excecao, "Banco indisponível em {Caminho}", contexto.Request.Path);
                erro = new(503, "Serviço indisponível", "Banco de dados indisponível no momento. Tente novamente.");
                break;
            case BadHttpRequestException bad:
                erro = new(bad.StatusCode, "Requisição inválida", "Corpo da requisição inválido (JSON malformado, tipo incorreto ou campo desconhecido).");
                break;
            case UnauthorizedAccessException:
                erro = new(401, "Não autenticado", "Sessão inválida. Faça login novamente.");
                break;
            case OperationCanceledException when contexto.RequestAborted.IsCancellationRequested:
                return true; // cliente desistiu; nada a responder
            default:
                log.LogError(excecao, "Erro não tratado em {Metodo} {Caminho}", contexto.Request.Method, contexto.Request.Path);
                erro = new(500, "Erro interno", "Ocorreu um erro inesperado. Tente novamente mais tarde.");
                break;
        }

        contexto.Response.StatusCode = erro.Status;
        return await problemas.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = contexto,
            Exception = excecao,
            ProblemDetails =
            {
                Status = erro.Status,
                Title = erro.Titulo,
                Detail = erro.Detalhe,
            },
        });
    }
}
