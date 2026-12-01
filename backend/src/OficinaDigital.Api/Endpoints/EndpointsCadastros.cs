using Microsoft.AspNetCore.Mvc;
using OficinaDigital.Api.Infra;
using OficinaDigital.Api.Seguranca;
using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Portas;
using OficinaDigital.Application.Validacao;

namespace OficinaDigital.Api.Endpoints;

public static class EndpointsClientes
{
    public static void MapearClientes(this RouteGroupBuilder api)
    {
        var grupo = api.MapGroup("/clientes").WithTags("Clientes").RequireAuthorization(Politicas.Balcao);

        grupo.MapGet("/", async (string? busca, int? pagina, int? tamanho, IRepositorioClientes repo, CancellationToken ct) =>
            Respostas.Json(await repo.ListarAsync(busca, Paginacao.Criar(pagina, tamanho), ct)));

        grupo.MapGet("/{id:long}", async (long id, IRepositorioClientes repo, CancellationToken ct) =>
            Respostas.JsonOuNaoEncontrado(await repo.ObterAsync(id, ct), "Cliente não encontrado."));

        grupo.MapPost("/", async (ClienteRequisicao? corpo, IRepositorioClientes repo, HttpContext http, CancellationToken ct) =>
        {
            var v = ValidadorRequisicoes.Cliente(corpo);
            if (!v.Ok) return Respostas.Invalido(v);
            var id = await repo.CriarAsync(v.Valor!, http.User.Usuario(), ct);
            return Results.Created($"/api/clientes/{id}", new { id });
        });

        grupo.MapPut("/{id:long}", async (long id, ClienteRequisicao? corpo, IRepositorioClientes repo, HttpContext http, CancellationToken ct) =>
        {
            var v = ValidadorRequisicoes.Cliente(corpo);
            if (!v.Ok) return Respostas.Invalido(v);
            return await repo.AtualizarAsync(id, v.Valor!, http.User.Usuario(), ct)
                ? Results.NoContent() : Respostas.NaoEncontrado("Cliente não encontrado.");
        });

        grupo.MapDelete("/{id:long}", async (long id, IRepositorioClientes repo, HttpContext http, CancellationToken ct) =>
                await repo.ExcluirAsync(id, http.User.Usuario(), ct) ? Results.NoContent() : Respostas.NaoEncontrado("Cliente não encontrado."))
            .RequireAuthorization(Politicas.Admin);
    }
}

public static class EndpointsVeiculos
{
    public static void MapearVeiculos(this RouteGroupBuilder api)
    {
        var grupo = api.MapGroup("/veiculos").WithTags("Veículos").RequireAuthorization(Politicas.Balcao);

        grupo.MapGet("/", async ([FromQuery(Name = "cliente_id")] long? clienteId, string? placa, int? pagina, int? tamanho,
                IRepositorioVeiculos repo, CancellationToken ct) =>
            Respostas.Json(await repo.ListarAsync(clienteId, placa, Paginacao.Criar(pagina, tamanho), ct)));

        grupo.MapGet("/{id:long}", async (long id, IRepositorioVeiculos repo, CancellationToken ct) =>
            Respostas.JsonOuNaoEncontrado(await repo.ObterAsync(id, ct), "Veículo não encontrado."));

        grupo.MapPost("/", async (VeiculoRequisicao? corpo, IRepositorioVeiculos repo, HttpContext http, CancellationToken ct) =>
        {
            var v = ValidadorRequisicoes.Veiculo(corpo);
            if (!v.Ok) return Respostas.Invalido(v);
            var id = await repo.CriarAsync(v.Valor!, http.User.Usuario(), ct);
            return Results.Created($"/api/veiculos/{id}", new { id });
        });

        grupo.MapPut("/{id:long}", async (long id, VeiculoRequisicao? corpo, IRepositorioVeiculos repo, HttpContext http, CancellationToken ct) =>
        {
            var v = ValidadorRequisicoes.Veiculo(corpo);
            if (!v.Ok) return Respostas.Invalido(v);
            return await repo.AtualizarAsync(id, v.Valor!, http.User.Usuario(), ct)
                ? Results.NoContent() : Respostas.NaoEncontrado("Veículo não encontrado.");
        });

        grupo.MapDelete("/{id:long}", async (long id, IRepositorioVeiculos repo, HttpContext http, CancellationToken ct) =>
                await repo.ExcluirAsync(id, http.User.Usuario(), ct) ? Results.NoContent() : Respostas.NaoEncontrado("Veículo não encontrado."))
            .RequireAuthorization(Politicas.Admin);
    }
}

public static class EndpointsPecas
{
    public static void MapearPecas(this RouteGroupBuilder api)
    {
        var grupo = api.MapGroup("/pecas").WithTags("Peças");

        // Leitura liberada a todos os perfis: o mecânico consulta peças no app.
        grupo.MapGet("/", async (string? busca, bool? ativas, int? pagina, int? tamanho, IRepositorioPecas repo, CancellationToken ct) =>
            Respostas.Json(await repo.ListarAsync(busca, ativas ?? true, Paginacao.Criar(pagina, tamanho), ct)));

        grupo.MapGet("/{id:long}", async (long id, IRepositorioPecas repo, CancellationToken ct) =>
            Respostas.JsonOuNaoEncontrado(await repo.ObterAsync(id, ct), "Peça não encontrada."));

        grupo.MapGet("/alertas", async (IRepositorioPecas repo, CancellationToken ct) =>
                Respostas.Json(await repo.AlertasAbertosAsync(ct)))
            .RequireAuthorization(Politicas.Balcao);

        grupo.MapPost("/", async (PecaRequisicao? corpo, IRepositorioPecas repo, HttpContext http, CancellationToken ct) =>
            {
                var v = ValidadorRequisicoes.Peca(corpo, criacao: true);
                if (!v.Ok) return Respostas.Invalido(v);
                var id = await repo.CriarAsync(v.Valor!, http.User.Usuario(), ct);
                return Results.Created($"/api/pecas/{id}", new { id });
            })
            .RequireAuthorization(Politicas.Balcao);

        grupo.MapPut("/{id:long}", async (long id, PecaRequisicao? corpo, IRepositorioPecas repo, HttpContext http, CancellationToken ct) =>
            {
                var v = ValidadorRequisicoes.Peca(corpo, criacao: false);
                if (!v.Ok) return Respostas.Invalido(v);
                return await repo.AtualizarAsync(id, v.Valor!, http.User.Usuario(), ct)
                    ? Results.NoContent() : Respostas.NaoEncontrado("Peça não encontrada.");
            })
            .RequireAuthorization(Politicas.Balcao);

        grupo.MapPost("/{id:long}/entrada", async (long id, EntradaEstoqueRequisicao? corpo, IRepositorioPecas repo, HttpContext http, CancellationToken ct) =>
            {
                var v = ValidadorRequisicoes.EntradaEstoque(corpo);
                if (!v.Ok) return Respostas.Invalido(v);
                await repo.EntradaEstoqueAsync(id, v.Valor!.Quantidade!.Value, http.User.Usuario(), ct);
                return Respostas.JsonOuNaoEncontrado(await repo.ObterAsync(id, ct));
            })
            .RequireAuthorization(Politicas.Balcao);
    }
}
