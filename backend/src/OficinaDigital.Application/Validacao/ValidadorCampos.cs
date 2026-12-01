using System.Text.RegularExpressions;

namespace OficinaDigital.Application.Validacao;

/// <summary>
/// Fachada de validação de placa (antiga ABC1234 ou Mercosul ABC1D23). A regra mora
/// no value object <see cref="Domain.ValueObjects.Placa"/>.
/// </summary>
public static class ValidadorPlaca
{
    /// <summary>Remove hífen/espaços e passa para maiúsculas: "abc-1d23" → "ABC1D23".</summary>
    public static string Normalizar(string? placa) => Domain.ValueObjects.Placa.Normalizar(placa);

    public static bool Valida(string? placa) => Domain.ValueObjects.Placa.Valida(placa);

    public static bool Mercosul(string? placa) =>
        Domain.ValueObjects.Placa.TentarCriar(placa, out var p) && p!.Mercosul;
}

/// <summary>Validações genéricas de campos.</summary>
public static partial class ValidadorCampos
{
    public const int TamanhoMaximoEmail = 160;
    public const decimal ValorMaximo = 9_999_999_999.99m;

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoEmail();

    [GeneratedRegex("^[A-Z0-9][A-Z0-9._-]{1,29}$", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoCodigoPeca();

    public static string? Limpar(string? texto)
    {
        if (texto is null) return null;
        var t = texto.Trim();
        return t.Length == 0 ? null : t;
    }

    public static bool TextoValido(string? texto, int minimo, int maximo)
    {
        var t = Limpar(texto);
        return t is not null && t.Length >= minimo && t.Length <= maximo && !TemCaractereDeControle(t);
    }

    public static bool TemCaractereDeControle(string texto)
    {
        foreach (var c in texto)
            if (char.IsControl(c) && c is not ('\n' or '\r' or '\t')) return true;
        return false;
    }

    public static string NormalizarEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    public static bool EmailValido(string? email)
    {
        var e = NormalizarEmail(email);
        return e.Length is > 0 and <= TamanhoMaximoEmail && PadraoEmail().IsMatch(e);
    }

    /// <summary>Mantém só os dígitos: "(11) 98765-4321" → "11987654321".</summary>
    public static string NormalizarTelefone(string? telefone) =>
        new((telefone ?? string.Empty).Where(char.IsAsciiDigit).ToArray());

    /// <summary>DDD (11 a 99) + 8 dígitos (fixo) ou 9 dígitos começando com 9 (celular).</summary>
    public static bool TelefoneValido(string? telefone)
    {
        var t = NormalizarTelefone(telefone);
        if (t.Length is not (10 or 11)) return false;
        if (t[0] == '0' || t[1] == '0') return false;   // DDDs válidos vão de 11 a 99, sem zero
        return t.Length == 10 || t[2] == '9';           // celular: 9 dígitos começando com 9
    }

    public static string NormalizarCodigoPeca(string? codigo) => (codigo ?? string.Empty).Trim().ToUpperInvariant();

    public static bool CodigoPecaValido(string? codigo) => PadraoCodigoPeca().IsMatch(NormalizarCodigoPeca(codigo));

    /// <summary>Valor monetário: não negativo, no máximo 2 casas decimais e dentro do numeric(12,2).</summary>
    public static bool DinheiroValido(decimal? valor, bool permiteZero = true) =>
        valor is { } v
        && (permiteZero ? v >= 0 : v > 0)
        && v <= ValorMaximo
        && decimal.Round(v, 2) == v;

    public static bool AnoValido(int? ano, DateTime? hoje = null)
    {
        if (ano is null) return true;
        var limite = (hoje ?? DateTime.UtcNow).Year + 1;
        return ano >= 1950 && ano <= limite;
    }

    public static bool KmValido(int? km) => km is >= 0 and <= 3_000_000;

    /// <summary>PIN de ponto: 4 a 6 dígitos, sem todos os dígitos iguais (0000, 1111…).</summary>
    public static bool PinValido(string? pin) =>
        pin is { Length: >= 4 and <= 6 } && pin.All(char.IsAsciiDigit) && pin.Distinct().Count() > 1;

    /// <summary>Senha: 10 a 128 caracteres, com pelo menos uma letra e um dígito.</summary>
    public static bool SenhaForte(string? senha) =>
        senha is { Length: >= 10 and <= 128 } && senha.Any(char.IsLetter) && senha.Any(char.IsDigit);
}
