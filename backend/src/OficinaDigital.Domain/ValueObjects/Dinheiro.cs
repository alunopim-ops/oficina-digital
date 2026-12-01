namespace OficinaDigital.Domain.ValueObjects;

/// <summary>
/// Valor monetário em reais: imutável, nunca negativo, com no máximo 2 casas e
/// dentro do numeric(12,2) do banco.
/// </summary>
public readonly record struct Dinheiro : IComparable<Dinheiro>
{
    public const decimal Maximo = 9_999_999_999.99m;

    private Dinheiro(decimal valor) => Valor = valor;

    public decimal Valor { get; }

    public static Dinheiro Zero => default;

    public static bool Valido(decimal valor) => valor >= 0 && valor <= Maximo && decimal.Round(valor, 2) == valor;

    /// <exception cref="RegraDeNegocioException">Valor negativo, com mais de 2 casas ou acima do limite.</exception>
    public static Dinheiro De(decimal valor, string? campo = null) =>
        Valido(valor)
            ? new Dinheiro(valor)
            : throw new RegraDeNegocioException("Valor inválido: use um valor não negativo, com até 2 casas decimais.", campo);

    public static bool TentarCriar(decimal valor, out Dinheiro dinheiro)
    {
        dinheiro = Valido(valor) ? new Dinheiro(valor) : default;
        return Valido(valor);
    }

    public bool EhZero => Valor == 0m;

    public static Dinheiro operator +(Dinheiro a, Dinheiro b) => De(a.Valor + b.Valor);

    /// <exception cref="RegraDeNegocioException">Quando o resultado seria negativo.</exception>
    public static Dinheiro operator -(Dinheiro a, Dinheiro b) =>
        a.Valor >= b.Valor ? new Dinheiro(a.Valor - b.Valor)
                           : throw new RegraDeNegocioException($"Operação resultaria em valor negativo ({Formato.Moeda(a.Valor - b.Valor)}).");

    public static bool operator <(Dinheiro a, Dinheiro b) => a.Valor < b.Valor;
    public static bool operator >(Dinheiro a, Dinheiro b) => a.Valor > b.Valor;
    public static bool operator <=(Dinheiro a, Dinheiro b) => a.Valor <= b.Valor;
    public static bool operator >=(Dinheiro a, Dinheiro b) => a.Valor >= b.Valor;

    public int CompareTo(Dinheiro other) => Valor.CompareTo(other.Valor);

    /// <summary>"R$ 1.234,50" (independente da cultura do servidor).</summary>
    public override string ToString() => Formato.Moeda(Valor);
}
