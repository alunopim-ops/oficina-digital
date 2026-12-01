namespace OficinaDigital.Domain.Pagamentos;

/// <summary>
/// Padrão Strategy para as formas de pagamento. Cada forma valida o próprio
/// pagamento; as regras são as mesmas do banco (ck_pagamentos_forma e
/// ck_pagamentos_parcelas: parcelas de 1 a 12, parcelamento só no crédito).
/// </summary>
public abstract class FormaPagamento
{
    public const int MaximoParcelas = 12;

    public static readonly FormaPagamento Dinheiro = new PagamentoEmDinheiro();
    public static readonly FormaPagamento Pix = new PagamentoPix();
    public static readonly FormaPagamento Debito = new PagamentoDebito();
    public static readonly FormaPagamento Credito = new PagamentoCredito();
    public static readonly FormaPagamento Boleto = new PagamentoBoleto();

    public static IReadOnlyList<FormaPagamento> Todas { get; } = [Dinheiro, Pix, Debito, Credito, Boleto];

    /// <summary>Código gravado no banco (ex.: "credito").</summary>
    public abstract string Codigo { get; }

    public abstract string Descricao { get; }

    public virtual bool AceitaParcelamento => false;

    /// <summary>
    /// Template: valida o valor (comum a todas) e as parcelas (cada forma decide).
    /// </summary>
    /// <exception cref="RegraDeNegocioException">Valor ou parcelas inválidos.</exception>
    public void Validar(decimal valor, int parcelas)
    {
        if (valor <= 0 || !ValueObjects.Dinheiro.Valido(valor))
            throw new RegraDeNegocioException("O valor deve ser maior que zero, com até 2 casas decimais.", "valor");
        ValidarParcelamento(parcelas);
    }

    /// <summary>Parcelas de 1 a 12 (comum) e a regra específica da forma.</summary>
    /// <exception cref="RegraDeNegocioException">Parcelamento inválido para a forma.</exception>
    public void ValidarParcelamento(int parcelas)
    {
        if (parcelas < 1 || parcelas > MaximoParcelas)
            throw new RegraDeNegocioException($"Parcelas de 1 a {MaximoParcelas}.", "parcelas");
        ValidarParcelas(parcelas);
    }

    /// <summary>Padrão: à vista (uma parcela). O crédito sobrescreve.</summary>
    protected virtual void ValidarParcelas(int parcelas)
    {
        if (parcelas != 1)
            throw new RegraDeNegocioException("Parcelamento só no cartão de crédito.", "parcelas");
    }

    /// <exception cref="RegraDeNegocioException">Código desconhecido.</exception>
    public static FormaPagamento De(string? codigo) =>
        TentarObter(codigo, out var forma) ? forma! : throw new RegraDeNegocioException("Forma de pagamento inválida.", "forma");

    public static bool TentarObter(string? codigo, out FormaPagamento? forma)
    {
        forma = Todas.FirstOrDefault(f => f.Codigo == codigo);
        return forma is not null;
    }

    public override string ToString() => Codigo;
}

public sealed class PagamentoEmDinheiro : FormaPagamento
{
    internal PagamentoEmDinheiro() { }
    public override string Codigo => "dinheiro";
    public override string Descricao => "Dinheiro";
}

public sealed class PagamentoPix : FormaPagamento
{
    internal PagamentoPix() { }
    public override string Codigo => "pix";
    public override string Descricao => "Pix";
}

public sealed class PagamentoDebito : FormaPagamento
{
    internal PagamentoDebito() { }
    public override string Codigo => "debito";
    public override string Descricao => "Cartão de débito";
}

public sealed class PagamentoCredito : FormaPagamento
{
    internal PagamentoCredito() { }
    public override string Codigo => "credito";
    public override string Descricao => "Cartão de crédito";
    public override bool AceitaParcelamento => true;

    /// <summary>Crédito aceita de 1 a 12 parcelas (o intervalo já foi conferido no Validar).</summary>
    protected override void ValidarParcelas(int parcelas) { }
}

public sealed class PagamentoBoleto : FormaPagamento
{
    internal PagamentoBoleto() { }
    public override string Codigo => "boleto";
    public override string Descricao => "Boleto";
}
