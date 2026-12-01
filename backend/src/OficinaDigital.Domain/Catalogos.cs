namespace OficinaDigital.Domain;

/// <summary>
/// Códigos das formas de pagamento (espelha ck_pagamentos_forma). As regras de cada
/// forma estão nas estratégias de <see cref="Pagamentos.FormaPagamento"/>.
/// </summary>
public static class FormasPagamento
{
    public const string Credito = "credito";

    public static readonly IReadOnlySet<string> Todas =
        Pagamentos.FormaPagamento.Todas.Select(f => f.Codigo).ToHashSet(StringComparer.Ordinal);

    public const int MaximoParcelas = Pagamentos.FormaPagamento.MaximoParcelas;
}

/// <summary>Unidades de medida de peças (espelha ck_pecas_unidade).</summary>
public static class UnidadesPeca
{
    public static readonly IReadOnlySet<string> Todas =
        new HashSet<string>(StringComparer.Ordinal) { "UN", "PC", "JG", "L", "KG", "M" };
}

/// <summary>Marcações de ponto, na ordem do dia (espelha fn_ordem_tipo_ponto).</summary>
public static class TiposMarcacao
{
    public const string Entrada = "entrada";
    public const string SaidaAlmoco = "saida_almoco";
    public const string VoltaAlmoco = "volta_almoco";
    public const string Saida = "saida";

    public static readonly IReadOnlyList<string> Ordem = [Entrada, SaidaAlmoco, VoltaAlmoco, Saida];

    public static bool Valido(string? tipo) => tipo is not null && Ordem.Contains(tipo);

    /// <summary>Origens que o próprio funcionário pode informar (o "ajuste" é só do admin).</summary>
    public static readonly IReadOnlySet<string> OrigensFuncionario =
        new HashSet<string>(StringComparer.Ordinal) { "app", "painel" };
}

/// <summary>Tipos de operação aceitos pelo /api/sync (espelha ck_sincronizacoes_tipo).</summary>
public static class TiposOperacaoSync
{
    public const string Status = "status";
    public const string Diagnostico = "diagnostico";
    public const string Peca = "peca";

    public static readonly IReadOnlySet<string> Todos =
        new HashSet<string>(StringComparer.Ordinal) { Status, Diagnostico, Peca };
}
