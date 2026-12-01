using Microsoft.AspNetCore.Authorization;
using OficinaDigital.Domain;

namespace OficinaDigital.Api.Seguranca;

/// <summary>Políticas de autorização por perfil.</summary>
public static class Politicas
{
    public const string Admin = "admin";
    public const string Balcao = "balcao";

    public static void Configurar(AuthorizationOptions opcoes)
    {
        opcoes.AddPolicy(Admin, p => p.RequireAuthenticatedUser().RequireRole(Perfis.Admin));
        opcoes.AddPolicy(Balcao, p => p.RequireAuthenticatedUser().RequireRole(Perfis.Admin, Perfis.Atendente));

        // Padrão: qualquer endpoint exige usuário autenticado com um perfil conhecido,
        // a menos que seja marcado com AllowAnonymous (login e health checks).
        opcoes.FallbackPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireRole(Perfis.Admin, Perfis.Atendente, Perfis.Mecanico)
            .Build();
    }
}
