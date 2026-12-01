using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OficinaDigital.Api.Endpoints;
using OficinaDigital.Api.Infra;
using OficinaDigital.Api.Monitoramento;
using OficinaDigital.Api.Seguranca;
using OficinaDigital.Application.Portas;
using OficinaDigital.Infrastructure;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------------
// Logs estruturados em JSON (uma linha por evento), com escopos: o ID de
// correlação de cada requisição aparece em "Scopes". Nada de corpo de requisição,
// senha, PIN, token ou hash é registrado em lugar nenhum.
// ---------------------------------------------------------------------------
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(o =>
{
    o.IncludeScopes = true;
    o.UseUtcTimestamp = true;
    o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    o.JsonWriterOptions = new JsonWriterOptions
    {
        Indented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // acentos legíveis
    };
});

// ---------------------------------------------------------------------------
// Métricas com OpenTelemetry (pacotes estáveis), expostas em /metrics no formato
// do Prometheus por um leitor próprio (Monitoramento/LeitorPrometheus.cs).
// ---------------------------------------------------------------------------
var leitorPrometheus = new LeitorPrometheus();
builder.Services.AddSingleton(leitorPrometheus);
builder.Services.AddSingleton<MetricasOficina>();
builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("oficina-digital-api"))
    .WithMetrics(m => m
        .AddAspNetCoreInstrumentation()   // requisições por rota/status e latência
        .AddRuntimeInstrumentation()      // GC, memória, threads do .NET
        .AddMeter(MetricasOficina.NomeMedidor)
        .AddReader(leitorPrometheus));

builder.WebHost.ConfigureKestrel(o =>
{
    o.AddServerHeader = false;
    o.Limits.MaxRequestBodySize = 512 * 1024; // o maior corpo é o lote do /api/sync
});

// JSON em snake_case; campos desconhecidos no corpo são rejeitados (400).
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    o.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});

// Falhas de binding (JSON malformado, campo desconhecido) viram exceção e passam
// pelo ManipuladorExcecoes, que responde ProblemDetails em português.
builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AdicionarInfraestrutura(builder.Configuration.GetConnectionString("Oficina") ?? string.Empty);

// ---------------------------------------------------------------------------
// Autenticação JWT (HS256) e autorização por perfil
// ---------------------------------------------------------------------------
var jwt = ConfiguracaoJwt.Carregar(builder.Configuration);
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<ServicoToken>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Emissor,
            ValidateAudience = true,
            ValidAudience = jwt.Audiencia,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = jwt.Chave,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = JwtRegisteredClaimNames.Name,
            RoleClaimType = "role",
        };
        o.Events = new JwtBearerEvents
        {
            // Usuário desativado ou com perfil alterado perde o acesso na hora,
            // sem esperar o token expirar (consulta por chave primária).
            OnTokenValidated = async ctx =>
            {
                var usuario = ctx.Principal!.Usuario();
                var repo = ctx.HttpContext.RequestServices.GetRequiredService<IRepositorioUsuarios>();
                var situacao = await repo.SituacaoAsync(usuario.Id, ctx.HttpContext.RequestAborted);
                if (situacao is not { Ativo: true } || situacao.Value.Perfil != usuario.Perfil)
                    ctx.Fail("Usuário inativo ou com perfil alterado.");
            },
        };
    });
builder.Services.AddAuthorization(Politicas.Configurar);

// ---------------------------------------------------------------------------
// Limite de tentativas de login: 8 por minuto por IP (sem fila)
// ---------------------------------------------------------------------------
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(EndpointsAutenticacao.PoliticaLimiteLogin, contexto =>
        RateLimitPartition.GetFixedWindowLimiter(
            contexto.Connection.RemoteIpAddress?.ToString() ?? "desconhecido",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 8,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true,
            }));
    // Bater ponto: até 20 tentativas por minuto por usuário (além do bloqueio do PIN).
    o.AddPolicy(EndpointsPonto.PoliticaLimitePonto, contexto =>
        RateLimitPartition.GetFixedWindowLimiter(
            contexto.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? contexto.Connection.RemoteIpAddress?.ToString() ?? "desconhecido",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.OnRejected = async (contexto, ct) =>
    {
        contexto.HttpContext.Response.Headers.RetryAfter = "60";
        await Results.Problem(statusCode: 429, title: "Muitas tentativas",
                detail: "Muitas tentativas em pouco tempo. Aguarde um minuto e tente novamente.")
            .ExecuteAsync(contexto.HttpContext);
    };
});

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ManipuladorExcecoes>();
builder.Services.AddHealthChecks().AddCheck<VerificacaoBanco>("banco", tags: ["pronto"]);

// Atrás do nginx: o IP real do cliente vem em X-Forwarded-For. Só confiamos no
// cabeçalho vindo das redes configuradas (a rede interna do docker-compose).
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1;
    foreach (var rede in builder.Configuration.GetSection("Proxy:RedesConfiaveis").Get<string[]>() ?? [])
        if (System.Net.IPNetwork.TryParse(rede, out var r))
            o.KnownIPNetworks.Add(r);
});

var app = builder.Build();

app.UseMiddleware<ProtecaoMetricas>();      // antes do UseForwardedHeaders (que remove X-Forwarded-For)
app.UseMiddleware<CorrelacaoRequisicao>();  // envolve tudo: até os logs de erro levam o ID
app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseMiddleware<CabecalhosSeguranca>();
app.UseMiddleware<TraducaoErros>();
if (!app.Environment.IsDevelopment()) app.UseHsts();

app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

// /health: o processo está de pé (liveness). /health/ready: o banco responde (readiness).
app.MapHealthChecks("/health", VerificacaoBanco.Opcoes(_ => false)).AllowAnonymous();
app.MapHealthChecks("/health/ready", VerificacaoBanco.Opcoes(r => r.Tags.Contains("pronto"))).AllowAnonymous();

// /metrics: para o Prometheus na rede interna. Não é publicado pelo nginx nem pelo
// servidor local, e chamadas que passaram por proxy recebem 404 (ProtecaoMetricas).
app.MapGet(ProtecaoMetricas.Caminho, (LeitorPrometheus leitor) =>
        Results.Text(leitor.Coletar(), "text/plain; version=0.0.4; charset=utf-8"))
    .AllowAnonymous()
    .ExcludeFromDescription();

var api = app.MapGroup("/api");
api.MapearAutenticacao();
api.MapearUsuarios();
api.MapearClientes();
api.MapearVeiculos();
api.MapearPecas();
api.MapearOrdens();
api.MapearPagamentos();
api.MapearRelatorios();
api.MapearSincronizacao();
api.MapearPonto();

app.Run();

/// <summary>Exposto para testes de integração (WebApplicationFactory).</summary>
public partial class Program;
