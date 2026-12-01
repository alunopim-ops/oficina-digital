using OficinaDigital.Api.Infra;
using OficinaDigital.Api.Seguranca;
using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Portas;
using OficinaDigital.Application.Validacao;
using OficinaDigital.Domain;

namespace OficinaDigital.Api.Endpoints;

public static class EndpointsAutenticacao
{
    public const string PoliticaLimiteLogin = "login";

    // Hash fictício usado quando o e-mail não existe: o tempo de resposta fica
    // parecido com o de uma senha errada (dificulta descobrir e-mails válidos).
    private static readonly Lazy<string> HashFicticio =
        new(() => new Infrastructure.Seguranca.HashSenhaPbkdf2().Gerar(Guid.NewGuid().ToString()));

    public static void MapearAutenticacao(this RouteGroupBuilder api)
    {
        var grupo = api.MapGroup("/auth").WithTags("Autenticação");

        grupo.MapPost("/login", async (LoginRequisicao? corpo, IRepositorioUsuarios usuarios, IHashSenha hash,
                ServicoToken tokens, ILoggerFactory logs, CancellationToken ct) =>
            {
                var v = ValidadorRequisicoes.Login(corpo);
                if (!v.Ok) return Respostas.Invalido(v);
                var email = v.Valor!.Email!;
                var log = logs.CreateLogger("Login");

                var credenciais = await usuarios.ObterCredenciaisAsync(email, ct);
                if (credenciais is null || !credenciais.Ativo)
                {
                    hash.Verificar(v.Valor.Senha!, HashFicticio.Value);
                    log.LogWarning("Login recusado (usuário inexistente ou inativo)");
                    return Results.Problem(statusCode: 401, title: "Não autenticado", detail: "E-mail ou senha inválidos.");
                }

                if (!hash.Verificar(v.Valor.Senha!, credenciais.SenhaHash))
                {
                    log.LogWarning("Login recusado para o usuário {UsuarioId}", credenciais.Id);
                    return Results.Problem(statusCode: 401, title: "Não autenticado", detail: "E-mail ou senha inválidos.");
                }

                // Atualiza hashes antigos (menos iterações) de forma transparente.
                if (hash.PrecisaAtualizar(credenciais.SenhaHash))
                    await usuarios.AtualizarHashAsync(credenciais.Id, hash.Gerar(v.Valor.Senha!), $"{credenciais.Email} (#{credenciais.Id})", ct);

                var (token, expira) = tokens.Gerar(credenciais);
                log.LogInformation("Login do usuário {UsuarioId}", credenciais.Id);
                return Results.Ok(new
                {
                    token,
                    expira_em = expira,
                    usuario = new { id = credenciais.Id, nome = credenciais.Nome, email = credenciais.Email, perfil = credenciais.Perfil },
                });
            })
            .AllowAnonymous()
            .RequireRateLimiting(PoliticaLimiteLogin);

        grupo.MapGet("/eu", (HttpContext http) =>
        {
            var u = http.User.Usuario();
            return Results.Ok(new { id = u.Id, nome = u.Nome, email = u.Email, perfil = u.Perfil });
        });
    }
}

public static class EndpointsUsuarios
{
    public static void MapearUsuarios(this RouteGroupBuilder api)
    {
        var grupo = api.MapGroup("/usuarios").WithTags("Usuários");

        // Atendente precisa listar mecânicos para atribuir OS.
        grupo.MapGet("/", async (string? perfil, bool? ativos, IRepositorioUsuarios repo, CancellationToken ct) =>
                Respostas.Json(await repo.ListarAsync(Perfis.Valido(perfil) ? perfil : null, ativos ?? true, ct)))
            .RequireAuthorization(Politicas.Balcao);

        grupo.MapPost("/", async (UsuarioRequisicao? corpo, IRepositorioUsuarios repo, IHashSenha hash, HttpContext http, CancellationToken ct) =>
            {
                var v = ValidadorRequisicoes.Usuario(corpo, criacao: true);
                if (!v.Ok) return Respostas.Invalido(v);
                var pin = v.Valor!.Pin is null ? null : hash.Gerar(v.Valor.Pin);
                var id = await repo.CriarAsync(v.Valor, hash.Gerar(v.Valor.Senha!), pin, http.User.Usuario(), ct);
                return Results.Created($"/api/usuarios/{id}", new { id });
            })
            .RequireAuthorization(Politicas.Admin);

        grupo.MapPut("/{id:long}", async (long id, UsuarioRequisicao? corpo, IRepositorioUsuarios repo, IHashSenha hash, HttpContext http, CancellationToken ct) =>
            {
                var v = ValidadorRequisicoes.Usuario(corpo, criacao: false);
                if (!v.Ok) return Respostas.Invalido(v);
                var autor = http.User.Usuario();
                if (id == autor.Id && (v.Valor!.Ativo == false || v.Valor.Perfil != Perfis.Admin))
                    return Respostas.Requisicao("Você não pode desativar nem rebaixar o próprio usuário.");
                var novoHash = v.Valor!.Senha is null ? null : hash.Gerar(v.Valor.Senha);
                var novoPin = v.Valor.Pin is null ? null : hash.Gerar(v.Valor.Pin);
                return await repo.AtualizarAsync(id, v.Valor, novoHash, novoPin, autor, ct) ? Results.NoContent() : Respostas.NaoEncontrado();
            })
            .RequireAuthorization(Politicas.Admin);
    }
}
