using System.Text.RegularExpressions;

namespace OficinaDigital.Domain.ValueObjects;

/// <summary>
/// Placa de veículo no padrão antigo (ABC1234) ou Mercosul (ABC1D23), sempre
/// normalizada (maiúsculas, sem hífen). Mesma regra do CHECK ck_veiculos_placa.
/// </summary>
public sealed partial record Placa
{
    [GeneratedRegex("^[A-Z]{3}[0-9][A-Z0-9][0-9]{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex Padrao();

    private Placa(string valor) => Valor = valor;

    public string Valor { get; }

    public bool Mercosul => char.IsAsciiLetterUpper(Valor[4]);

    /// <summary>Remove hífen/espaços e passa para maiúsculas: "abc-1d23" → "ABC1D23".</summary>
    public static string Normalizar(string? texto) =>
        string.IsNullOrWhiteSpace(texto)
            ? string.Empty
            : texto.Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();

    public static bool Valida(string? texto) => Padrao().IsMatch(Normalizar(texto));

    /// <exception cref="RegraDeNegocioException">Placa fora dos dois padrões.</exception>
    public static Placa Criar(string? texto) =>
        TentarCriar(texto, out var placa)
            ? placa!
            : throw new RegraDeNegocioException("Placa inválida: use ABC1234 ou ABC1D23.", "placa");

    public static bool TentarCriar(string? texto, out Placa? placa)
    {
        var normalizada = Normalizar(texto);
        placa = Padrao().IsMatch(normalizada) ? new Placa(normalizada) : null;
        return placa is not null;
    }

    public override string ToString() => Valor;
}
