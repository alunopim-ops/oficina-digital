using Microsoft.AspNetCore.Mvc;
using OficinaDigital.Api.Infra;
using OficinaDigital.Api.Monitoramento;
using OficinaDigital.Application.Servicos;
using OficinaDigital.Api.Seguranca;
using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Portas;
using OficinaDigital.Application.Validacao;
using OficinaDigital.Domain;

namespace OficinaDigital.Api.Endpoints;

public static class EndpointsOrdens
{
    private const string OsNaoEncontrada = "Ordem de serviço não encontrada.";

    /// <summary>
    /// Data de hoje em Brasília. O Brasil não tem horário de verão desde 2019, então
    /// UTC-3 fixo é exato e não depende do banco de fusos do sistema operacional.
    /// </summary>
    internal static DateOnly HojeBrasil(TimeProvider relogio) =>
        DateOnly.FromDateTime(relogio.GetUtcNow().ToOffset(TimeSpan.FromHours(-3)).DateTime);

    public static void MapearOrdens(this RouteGroupBuilder api)
    {
        // Todos os perfis acessam; para o mecânico o filtro "só as minhas" é aplicado no SQL.
        var grupo = api.MapGroup("/os").WithTags("Ordens de serviço");

        grupo.MapGet("/", async (string? status, [FromQuery(Name = "cliente_id")] long? clienteId,
                [FromQuery(Name = "veiculo_id")] long? veiculoId, string? busca, int? pagina, int? tamanho,
                [FromQuery(Name = "sem_mecanico")] bool? semMecanico,
                IRepositorioOrdens repo, HttpContext http, CancellationToken ct) =>
        {
            if (status is not null && status.Split(',', StringSplitOptions.TrimEntries).Any(s => !StatusOs.Valido(s)))
                return Respostas.Requisicao("Filtro de status inválido.");
            var filtro = new FiltroOs(status, clienteId, veiculoId, busca, Paginacao.Criar(pagina, tamanho), semMecanico ?? false);
            return Respostas.Json(await repo.ListarAsync(filtro, http.User.Usuario(), ct));
        });

        grupo.MapGet("/{id:long}", async (long id, IRepositorioOrdens repo, HttpContext http, CancellationToken ct) =>
            Respostas.JsonOuNaoEncontrado(await repo.ObterAsync(id, http.User.Usuario(), ct), OsNaoEncontrada));

        grupo.MapPost("/", async (OsCriacaoRequisicao? corpo, IRepositorioOrdens repo, HttpContext http, TimeProvider relogio,
                MetricasOficina metricas, CancellationToken ct) =>
            {
                var v = ValidadorRequisicoes.OsCriacao(corpo, HojeBrasil(relogio));
                if (!v.Ok) return Respostas.Invalido(v);
                var u = http.User.Usuario();
                var id = await repo.CriarAsync(v.Valor!, u, ct);
                metricas.OsAberta();
                return Results.Created($"/api/os/{id}", JsonDocumentoOuId(await repo.ObterAsync(id, u, ct), id));
            })
            .RequireAuthorization(Politicas.Balcao);

        // Desconto e mecânico passam pela entidade OrdemServico antes de ir ao banco.
        grupo.MapPatch("/{id:long}", async (long id, OsAtualizacaoRequisicao? corpo, IRepositorioOrdens repo, ServicoOrdemServico servico,
                HttpContext http, TimeProvider relogio, CancellationToken ct) =>
        {
            var v = ValidadorRequisicoes.OsAtualizacao(corpo, HojeBrasil(relogio));
            if (!v.Ok) return Respostas.Invalido(v);
            var u = http.User.Usuario();
            if (u.EhMecanico && (v.Valor!.MecanicoId is not null || v.Valor.DescricaoProblema is not null
                                 || v.Valor.Desconto is not null || v.Valor.PrevisaoEntrega is not null))
                return Respostas.Proibido("O mecânico pode alterar apenas o diagnóstico.");
            await servico.AtualizarAsync(id, v.Valor!, u, ct);
            return Respostas.JsonOuNaoEncontrado(await repo.ObterAsync(id, u, ct), OsNaoEncontrada);
        });

        // Transição validada pelo padrão State (EstadoOs) antes de sp_atualizar_status_os.
        grupo.MapPost("/{id:long}/status", async (long id, StatusRequisicao? corpo, IRepositorioOrdens repo, ServicoOrdemServico servico,
                HttpContext http, CancellationToken ct) =>
        {
            var v = ValidadorRequisicoes.Status(corpo);
            if (!v.Ok) return Respostas.Invalido(v);
            var u = http.User.Usuario();
            if (u.EhMecanico && !StatusOs.PermitidosAoMecanico.Contains(v.Valor!.Status!))
                return Respostas.Proibido("O mecânico pode definir apenas: em andamento, aguardando peça ou concluída.");
            await servico.AlterarStatusAsync(id, v.Valor!.Status!, u, ct);
            return Respostas.JsonOuNaoEncontrado(await repo.ObterAsync(id, u, ct), OsNaoEncontrada);
        });

        grupo.MapPost("/{id:long}/servicos", async (long id, ItemServicoRequisicao? corpo, IRepositorioOrdens repo, HttpContext http, CancellationToken ct) =>
            {
                var v = ValidadorRequisicoes.ItemServico(corpo);
                if (!v.Ok) return Respostas.Invalido(v);
                var u = http.User.Usuario();
                await repo.AdicionarServicoAsync(id, v.Valor!, u, ct);
                return Respostas.JsonOuNaoEncontrado(await repo.ObterAsync(id, u, ct), OsNaoEncontrada);
            })
            .RequireAuthorization(Politicas.Balcao);

        grupo.MapDelete("/{id:long}/servicos/{itemId:long}", async (long id, long itemId, IRepositorioOrdens repo, HttpContext http, CancellationToken ct) =>
            {
                var u = http.User.Usuario();
                if (!await repo.RemoverServicoAsync(id, itemId, u, ct)) return Respostas.NaoEncontrado("Item de serviço não encontrado.");
                return Respostas.JsonOuNaoEncontrado(await repo.ObterAsync(id, u, ct), OsNaoEncontrada);
            })
            .RequireAuthorization(Politicas.Balcao);

        // Mecânico também lança peças (nas próprias OS). OS e Peca (domínio) validam antes da procedure.
        grupo.MapPost("/{id:long}/pecas", async (long id, ItemPecaRequisicao? corpo, IRepositorioOrdens repo, ServicoOrdemServico servico,
                HttpContext http, CancellationToken ct) =>
        {
            var v = ValidadorRequisicoes.ItemPeca(corpo);
            if (!v.Ok) return Respostas.Invalido(v);
            var u = http.User.Usuario();
            await servico.AdicionarPecaAsync(id, v.Valor!.PecaId!.Value, v.Valor.Quantidade!.Value, u, ct);
            return Respostas.JsonOuNaoEncontrado(await repo.ObterAsync(id, u, ct), OsNaoEncontrada);
        });

        grupo.MapDelete("/{id:long}/pecas/{pecaId:long}", async (long id, long pecaId, int? quantidade, IRepositorioOrdens repo,
                HttpContext http, CancellationToken ct) =>
            {
                if (quantidade is <= 0) return Respostas.Requisicao("A quantidade deve ser maior que zero.");
                var u = http.User.Usuario();
                await repo.RemoverPecaAsync(id, pecaId, quantidade, u, ct);
                return Respostas.JsonOuNaoEncontrado(await repo.ObterAsync(id, u, ct), OsNaoEncontrada);
            })
            .RequireAuthorization(Politicas.Balcao);
    }

    private static object JsonDocumentoOuId(string? json, long id) =>
        json is null ? new { id } : System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();
}

public static class EndpointsPagamentos
{
    public static void MapearPagamentos(this RouteGroupBuilder api)
    {
        var grupo = api.MapGroup("/pagamentos").WithTags("Pagamentos").RequireAuthorization(Politicas.Balcao);

        grupo.MapGet("/", async ([FromQuery(Name = "os_id")] long? osId, DateOnly? de, DateOnly? ate, int? pagina, int? tamanho,
                IRepositorioPagamentos repo, CancellationToken ct) =>
        {
            if (de is not null && ate is not null && de > ate) return Respostas.Requisicao("Período inválido: 'de' maior que 'ate'.");
            return Respostas.Json(await repo.ListarAsync(osId, de, ate, Paginacao.Criar(pagina, tamanho), ct));
        });

        // Strategy (forma de pagamento) e OrdemServico (saldo) validam antes de sp_registrar_pagamento.
        grupo.MapPost("/", async (PagamentoRequisicao? corpo, ServicoOrdemServico servico, HttpContext http,
            MetricasOficina metricas, CancellationToken ct) =>
        {
            var v = ValidadorRequisicoes.Pagamento(corpo);
            if (!v.Ok) return Respostas.Invalido(v);
            var id = await servico.RegistrarPagamentoAsync(v.Valor!, http.User.Usuario(), ct);
            metricas.PagamentoRegistrado(v.Valor!.Forma!, v.Valor.Valor!.Value);
            return Results.Created($"/api/pagamentos/{id}", new { id });
        });
    }
}

public static class EndpointsRelatorios
{
    public static void MapearRelatorios(this RouteGroupBuilder api)
    {
        api.MapGet("/painel", async (IRepositorioRelatorios repo, HttpContext http, CancellationToken ct) =>
            Respostas.Json(await repo.PainelAsync(http.User.Usuario(), ct))).WithTags("Relatórios");

        var grupo = api.MapGroup("/relatorios").WithTags("Relatórios").RequireAuthorization(Politicas.Balcao);

        grupo.MapGet("/faturamento", async (DateOnly? de, DateOnly? ate, IRepositorioRelatorios repo, TimeProvider relogio, CancellationToken ct) =>
        {
            var hoje = EndpointsOrdens.HojeBrasil(relogio);
            var fim = ate ?? hoje;
            var inicio = de ?? new DateOnly(fim.Year, fim.Month, 1);
            if (inicio > fim) return Respostas.Requisicao("Período inválido: 'de' maior que 'ate'.");
            if (fim.DayNumber - inicio.DayNumber > 366) return Respostas.Requisicao("Período máximo de 366 dias.");
            return Respostas.Json(await repo.FaturamentoDiarioAsync(inicio, fim, ct));
        });

        grupo.MapGet("/faturamento/mensal", async (int? meses, IRepositorioRelatorios repo, CancellationToken ct) =>
            Respostas.Json(await repo.FaturamentoMensalAsync(Math.Clamp(meses ?? 12, 1, 36), ct)));

        grupo.MapGet("/estoque-critico", async (IRepositorioRelatorios repo, CancellationToken ct) =>
            Respostas.Json(await repo.EstoqueCriticoAsync(ct)));

        grupo.MapGet("/os-por-status", async (IRepositorioRelatorios repo, CancellationToken ct) =>
            Respostas.Json(await repo.OsPorStatusAsync(ct)));

        api.MapGet("/auditoria", async (string? tabela, [FromQuery(Name = "registro_id")] long? registroId, int? pagina, int? tamanho,
                IRepositorioRelatorios repo, CancellationToken ct) =>
                Respostas.Json(await repo.AuditoriaAsync(tabela, registroId, Paginacao.Criar(pagina, tamanho), ct)))
            .WithTags("Auditoria")
            .RequireAuthorization(Politicas.Admin);
    }
}

public static class EndpointsSincronizacao
{
    public static void MapearSincronizacao(this RouteGroupBuilder api)
    {
        api.MapPost("/sync", async (SyncRequisicao? corpo, Application.Servicos.ServicoSincronizacao servico, HttpContext http,
                MetricasOficina metricas, CancellationToken ct) =>
            {
                var v = ValidadorRequisicoes.Sync(corpo);
                if (!v.Ok) return Respostas.Invalido(v);
                var operacoes = v.Valor!.Operacoes!;
                var resultados = await servico.ProcessarAsync(operacoes, http.User.Usuario(), ct);
                for (var i = 0; i < resultados.Count; i++)
                    metricas.OperacaoSync(operacoes[i]?.Tipo, resultados[i]);
                return Results.Ok(new
                {
                    processadas = resultados.Count(r => r.Definitivo),
                    pendentes = resultados.Count(r => !r.Definitivo),
                    resultados,
                });
            })
            .WithTags("Sincronização offline");
    }
}
