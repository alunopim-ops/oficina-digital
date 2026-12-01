using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OficinaDigital.Application.Portas;

namespace OficinaDigital.Api.Seguranca;

/// <summary>Configuração do JWT (seção "Jwt"). A chave vem do ambiente, nunca do repositório.</summary>
public sealed class ConfiguracaoJwt
{
    public required string Emissor { get; init; }
    public required string Audiencia { get; init; }
    public required SymmetricSecurityKey Chave { get; init; }
    public required TimeSpan Validade { get; init; }

    public static ConfiguracaoJwt Carregar(IConfiguration configuracao)
    {
        var secao = configuracao.GetSection("Jwt");
        var chave = secao["Chave"];
        if (string.IsNullOrWhiteSpace(chave) || Encoding.UTF8.GetByteCount(chave) < 32)
            throw new InvalidOperationException(
                "Defina Jwt:Chave (variável Jwt__Chave) com pelo menos 32 bytes. Ex.: openssl rand -base64 48");

        var horas = secao.GetValue("ValidadeHoras", 8.0);
        return new ConfiguracaoJwt
        {
            Emissor = secao["Emissor"] ?? "oficina-digital",
            Audiencia = secao["Audiencia"] ?? "oficina-digital",
            Chave = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(chave)),
            Validade = TimeSpan.FromHours(Math.Clamp(horas, 0.25, 12)),
        };
    }
}

public sealed class ServicoToken(ConfiguracaoJwt configuracao, TimeProvider relogio)
{
    private readonly JsonWebTokenHandler _manipulador = new();

    public (string Token, DateTimeOffset ExpiraEm) Gerar(Credenciais usuario)
    {
        var agora = relogio.GetUtcNow();
        var expira = agora.Add(configuracao.Validade);
        var descritor = new SecurityTokenDescriptor
        {
            Issuer = configuracao.Emissor,
            Audience = configuracao.Audiencia,
            IssuedAt = agora.UtcDateTime,
            NotBefore = agora.UtcDateTime,
            Expires = expira.UtcDateTime,
            SigningCredentials = new SigningCredentials(configuracao.Chave, SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = usuario.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                [JwtRegisteredClaimNames.Email] = usuario.Email,
                [JwtRegisteredClaimNames.Name] = usuario.Nome,
                ["role"] = usuario.Perfil,
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N"),
            },
        };
        return (_manipulador.CreateToken(descritor), expira);
    }
}

public static class ExtensoesUsuario
{
    /// <summary>Lê o usuário autenticado das claims do JWT (sub, email, name, role).</summary>
    public static UsuarioAutenticado Usuario(this ClaimsPrincipal principal)
    {
        var sub = principal.FindFirstValue(JwtRegisteredClaimNames.Sub);
        if (!long.TryParse(sub, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id))
            throw new UnauthorizedAccessException("Token sem identificação do usuário.");
        return new UsuarioAutenticado(
            id,
            principal.FindFirstValue(JwtRegisteredClaimNames.Email) ?? string.Empty,
            principal.FindFirstValue(JwtRegisteredClaimNames.Name) ?? string.Empty,
            principal.FindFirstValue("role") ?? string.Empty);
    }
}
