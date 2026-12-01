namespace OficinaDigital.Application.Erros;

/// <summary>Erro do banco já traduzido para HTTP.</summary>
/// <param name="Status">Código HTTP.</param>
/// <param name="Titulo">Título curto (ProblemDetails.title).</param>
/// <param name="Detalhe">Mensagem segura para o usuário (ProblemDetails.detail).</param>
public sealed record ErroTraduzido(int Status, string Titulo, string Detalhe);

/// <summary>
/// Tradução de SQLSTATE do PostgreSQL para respostas HTTP.
///   P0001 (raise_exception)  → 400   regra de negócio (mensagem própria, em português)
///   P0002 (no_data_found)    → 404
///   23505 (unique_violation) → 409
///   23503 (foreign_key)      → 409
///   23514 (check_violation)  → 400
/// Mensagens internas do PostgreSQL não são expostas: para 23xxx usa-se o nome da
/// restrição para escolher um texto amigável.
/// </summary>
public static class TradutorErroBanco
{
    private static readonly Dictionary<string, string> MensagensRestricao = new(StringComparer.Ordinal)
    {
        ["uq_clientes_documento"] = "Já existe um cliente com este CPF/CNPJ.",
        ["uq_veiculos_placa"] = "Já existe um veículo com esta placa.",
        ["uq_pecas_codigo"] = "Já existe uma peça com este código.",
        ["uq_usuarios_email"] = "Já existe um usuário com este e-mail.",
        ["pk_sincronizacoes"] = "Operação já sincronizada.",
        ["fk_veiculos_cliente"] = "Cliente inexistente ou com veículos vinculados.",
        ["fk_os_cliente"] = "Cliente inexistente ou com ordens de serviço vinculadas.",
        ["fk_os_veiculo"] = "Veículo inexistente ou com ordens de serviço vinculadas.",
        ["fk_os_mecanico"] = "Mecânico inexistente ou com ordens de serviço vinculadas.",
        ["fk_itens_peca_peca"] = "Peça inexistente ou já utilizada em ordens de serviço.",
        ["fk_itens_servico_os"] = "Ordem de serviço inexistente.",
        ["fk_pagamentos_os"] = "Ordem de serviço inexistente.",
        ["ck_clientes_documento"] = "CPF/CNPJ inválido.",
        ["ck_clientes_telefone"] = "Telefone inválido.",
        ["ck_veiculos_placa"] = "Placa inválida.",
        ["ck_os_desconto"] = "O desconto não pode ser maior que o valor da OS.",
        ["ck_pecas_preco_venda"] = "O preço de venda não pode ser menor que o custo.",
        ["ck_pecas_estoque"] = "Estoque insuficiente.",
        ["ck_pagamentos_parcelas"] = "Parcelamento inválido para a forma de pagamento.",
        ["uq_ponto_dia_tipo"] = "Esse funcionário já tem essa marcação nesse dia.",
        ["ck_jornada_ordem"] = "Os horários precisam estar em ordem: entrada, saída para almoço, volta e saída.",
        ["ck_jornada_tolerancia"] = "Tolerância de 0 a 30 minutos.",
        ["ck_ponto_ajuste"] = "Informe a justificativa do ajuste.",
    };

    public static ErroTraduzido Traduzir(string? sqlState, string? mensagem, string? restricao)
    {
        string? amigavel = restricao is not null && MensagensRestricao.TryGetValue(restricao, out var m) ? m : null;

        return sqlState switch
        {
            "P0001" => new(400, "Regra de negócio violada", Seguro(mensagem, "Operação não permitida.")),
            "P0002" => new(404, "Registro não encontrado", Seguro(mensagem, "Registro não encontrado.")),
            "23505" => new(409, "Registro duplicado", amigavel ?? "Já existe um registro com estes dados."),
            "23503" => new(409, "Conflito de referência", amigavel ?? "O registro está vinculado a outros dados ou referencia um registro inexistente."),
            "23514" => new(400, "Dados inválidos", amigavel ?? "Um ou mais campos violam as regras de validação."),
            "23502" => new(400, "Dados inválidos", "Campo obrigatório não informado."),
            "22001" or "22003" or "22P02" or "22007" or "22008" => new(400, "Dados inválidos", "Valor fora do formato ou do limite permitido."),
            "40001" or "40P01" or "55P03" => new(409, "Conflito de concorrência", "O registro está sendo alterado por outra operação. Tente novamente."),
            "57014" => new(503, "Tempo esgotado", "A operação demorou demais. Tente novamente."),
            _ => new(500, "Erro interno", "Ocorreu um erro inesperado. Tente novamente mais tarde."),
        };
    }

    /// <summary>Indica se o erro é de regra de negócio/dados (definitivo) e não temporário.</summary>
    public static bool Definitivo(string? sqlState) =>
        sqlState is "P0001" or "P0002" or "23505" or "23503" or "23514" or "23502" or "22001" or "22003" or "22P02";

    // Mensagens de RAISE (P0001/P0002) são escritas por nós, em português; mesmo assim,
    // limitamos o tamanho e removemos quebras de linha.
    private static string Seguro(string? mensagem, string padrao)
    {
        if (string.IsNullOrWhiteSpace(mensagem)) return padrao;
        var m = mensagem.ReplaceLineEndings(" ").Trim();
        return m.Length > 300 ? m[..300] : m;
    }
}
