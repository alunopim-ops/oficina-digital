namespace OficinaDigital.Domain;

/// <summary>
/// Violação de regra de negócio detectada pelo domínio (antes de ir ao banco).
/// A API responde 400, como faz com o P0001 vindo das procedures.
/// </summary>
/// <param name="mensagem">Texto para o usuário, em português.</param>
/// <param name="campo">Campo do JSON relacionado (snake_case), quando houver.</param>
public sealed class RegraDeNegocioException(string mensagem, string? campo = null) : Exception(mensagem)
{
    public string? Campo { get; } = campo;
}

/// <summary>Formatação de valores para mensagens (independe da cultura do sistema).</summary>
internal static class Formato
{
    private static readonly System.Globalization.NumberFormatInfo Real = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = ".",
        NumberDecimalDigits = 2,
    };

    public static string Moeda(decimal valor) => "R$ " + valor.ToString("N2", Real);
}
