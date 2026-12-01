using System.Security.Cryptography;
using OficinaDigital.Application.Portas;

namespace OficinaDigital.Infrastructure.Seguranca;

/// <summary>
/// Hash de senha com PBKDF2-HMAC-SHA256, 210.000 iterações (recomendação OWASP),
/// salt aleatório de 16 bytes e chave de 32 bytes.
/// Formato: PBKDF2-SHA256$&lt;iterações&gt;$&lt;salt base64&gt;$&lt;hash base64&gt;
/// (o mesmo validado por ck_usuarios_senha_hash no banco).
/// </summary>
public sealed class HashSenhaPbkdf2 : IHashSenha
{
    public const string Prefixo = "PBKDF2-SHA256";
    public const int Iteracoes = 210_000;
    public const int TamanhoSalt = 16;
    public const int TamanhoHash = 32;

    // Limites ao ler hashes armazenados: evita aceitar parâmetros fracos ou um
    // número de iterações absurdo (DoS) vindo de dado adulterado.
    private const int IteracoesMinimas = 100_000;
    private const int IteracoesMaximas = 5_000_000;

    public string Gerar(string senha)
    {
        ArgumentNullException.ThrowIfNull(senha);
        var salt = RandomNumberGenerator.GetBytes(TamanhoSalt);
        var hash = Rfc2898DeriveBytes.Pbkdf2(senha, salt, Iteracoes, HashAlgorithmName.SHA256, TamanhoHash);
        return $"{Prefixo}${Iteracoes}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public bool Verificar(string senha, string hashArmazenado)
    {
        if (senha is null || !TentarLer(hashArmazenado, out var iteracoes, out var salt, out var esperado))
            return false;

        var calculado = Rfc2898DeriveBytes.Pbkdf2(senha, salt, iteracoes, HashAlgorithmName.SHA256, esperado.Length);
        return CryptographicOperations.FixedTimeEquals(calculado, esperado);
    }

    public bool PrecisaAtualizar(string hashArmazenado) =>
        !TentarLer(hashArmazenado, out var iteracoes, out var salt, out var hash)
        || iteracoes < Iteracoes || salt.Length < TamanhoSalt || hash.Length < TamanhoHash;

    private static bool TentarLer(string? valor, out int iteracoes, out byte[] salt, out byte[] hash)
    {
        iteracoes = 0;
        salt = hash = [];
        if (string.IsNullOrEmpty(valor)) return false;

        var partes = valor.Split('$');
        if (partes.Length != 4 || partes[0] != Prefixo) return false;
        if (!int.TryParse(partes[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out iteracoes)
            || iteracoes < IteracoesMinimas || iteracoes > IteracoesMaximas)
            return false;

        try
        {
            salt = Convert.FromBase64String(partes[2]);
            hash = Convert.FromBase64String(partes[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        return salt.Length >= TamanhoSalt && hash.Length >= TamanhoHash;
    }
}
