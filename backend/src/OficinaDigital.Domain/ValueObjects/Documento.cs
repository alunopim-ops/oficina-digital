namespace OficinaDigital.Domain.ValueObjects;

public enum TipoDocumento
{
    Cpf,
    Cnpj,
}

/// <summary>
/// CPF ou CNPJ validado por dígito verificador (mesmo algoritmo de fn_documento_valido).
/// O CNPJ aceita o formato alfanumérico da IN RFB 2.229/2024 (vigente desde julho
/// de 2026): 12 caracteres [A-Z0-9] e 2 dígitos verificadores, com valor = ASCII − 48.
/// </summary>
public sealed record Documento
{
    private static readonly int[] PesosCnpj1 = [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];
    private static readonly int[] PesosCnpj2 = [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];

    private Documento(TipoDocumento tipo, string numero)
    {
        Tipo = tipo;
        Numero = numero;
    }

    public TipoDocumento Tipo { get; }

    /// <summary>Só dígitos/letras, sem pontuação (como é gravado no banco).</summary>
    public string Numero { get; }

    /// <summary>"529.982.247-25" ou "12.ABC.345/01DE-35".</summary>
    public string Formatado => Tipo == TipoDocumento.Cpf
        ? $"{Numero[..3]}.{Numero[3..6]}.{Numero[6..9]}-{Numero[9..]}"
        : $"{Numero[..2]}.{Numero[2..5]}.{Numero[5..8]}/{Numero[8..12]}-{Numero[12..]}";

    /// <param name="tipoPessoa">"F" (CPF) ou "J" (CNPJ).</param>
    /// <exception cref="RegraDeNegocioException">Tipo ou dígitos verificadores inválidos.</exception>
    public static Documento Criar(string? tipoPessoa, string? texto) =>
        TentarCriar(tipoPessoa, texto, out var doc)
            ? doc!
            : throw new RegraDeNegocioException(tipoPessoa == "J" ? "CNPJ inválido." : "CPF inválido.", "documento");

    public static bool TentarCriar(string? tipoPessoa, string? texto, out Documento? documento)
    {
        var numero = Normalizar(texto);
        documento = tipoPessoa switch
        {
            "F" when CpfValido(numero) => new Documento(TipoDocumento.Cpf, numero),
            "J" when CnpjValido(numero) => new Documento(TipoDocumento.Cnpj, numero),
            _ => null,
        };
        return documento is not null;
    }

    /// <summary>
    /// Remove apenas a pontuação usual (". - / espaço") e passa para maiúsculas.
    /// Qualquer outro caractere é mantido para que a validação o rejeite.
    /// </summary>
    public static string Normalizar(string? documento)
    {
        if (string.IsNullOrWhiteSpace(documento)) return string.Empty;
        Span<char> buffer = documento.Length <= 64 ? stackalloc char[documento.Length] : new char[documento.Length];
        var n = 0;
        foreach (var c in documento)
        {
            if (c is '.' or '-' or '/' or ' ') continue;
            buffer[n++] = char.ToUpperInvariant(c);
        }
        return new string(buffer[..n]);
    }

    public static bool CpfValido(string? cpf)
    {
        var d = Normalizar(cpf);
        if (d.Length != 11 || !SomenteDigitos(d) || TodosIguais(d)) return false;

        var soma = 0;
        for (var i = 0; i < 9; i++) soma += (d[i] - '0') * (10 - i);
        var resto = soma * 10 % 11;
        if (resto == 10) resto = 0;
        if (resto != d[9] - '0') return false;

        soma = 0;
        for (var i = 0; i < 10; i++) soma += (d[i] - '0') * (11 - i);
        resto = soma * 10 % 11;
        if (resto == 10) resto = 0;
        return resto == d[10] - '0';
    }

    public static bool CnpjValido(string? cnpj)
    {
        var d = Normalizar(cnpj);
        if (d.Length != 14 || TodosIguais(d)) return false;
        for (var i = 0; i < 12; i++)
            if (!EhDigito(d[i]) && d[i] is not (>= 'A' and <= 'Z')) return false;
        if (!EhDigito(d[12]) || !EhDigito(d[13])) return false;

        return DigitoCnpj(d.AsSpan(0, 12), PesosCnpj1) == d[12] - '0'
            && DigitoCnpj(d.AsSpan(0, 13), PesosCnpj2) == d[13] - '0';
    }

    public override string ToString() => Formatado;

    private static int DigitoCnpj(ReadOnlySpan<char> base_, int[] pesos)
    {
        var soma = 0;
        for (var i = 0; i < base_.Length; i++) soma += (base_[i] - '0') * pesos[i];
        var resto = soma % 11;
        return resto < 2 ? 0 : 11 - resto;
    }

    private static bool EhDigito(char c) => c is >= '0' and <= '9';

    private static bool SomenteDigitos(string s)
    {
        foreach (var c in s) if (!EhDigito(c)) return false;
        return true;
    }

    private static bool TodosIguais(string s)
    {
        for (var i = 1; i < s.Length; i++) if (s[i] != s[0]) return false;
        return true;
    }
}
