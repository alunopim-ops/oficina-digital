namespace OficinaDigital.Application.Contratos;

// Corpos de requisição da API. O JSON usa snake_case (ex.: tipo_pessoa, os_id),
// configurado em Program.cs. Todos os campos são anuláveis: a obrigatoriedade é
// verificada pelo ValidadorRequisicoes, que devolve mensagens por campo.

public sealed record LoginRequisicao(string? Email, string? Senha);

/// <param name="Nome">Nome civil (cadastro, documentos).</param>
/// <param name="NomeSocial">Opcional (até 120). Quando informado, é o nome exibido em todo o sistema.</param>
public sealed record ClienteRequisicao(
    string? Nome, string? TipoPessoa, string? Documento, string? Telefone,
    string? Email, string? Endereco, string? Observacoes, string? NomeSocial = null);

public sealed record VeiculoRequisicao(
    long? ClienteId, string? Placa, string? Marca, string? Modelo,
    int? Ano, string? Cor, int? Km);

public sealed record PecaRequisicao(
    string? Codigo, string? Nome, string? Fabricante, string? Unidade,
    decimal? PrecoCusto, decimal? PrecoVenda, int? Estoque, int? EstoqueMinimo, bool? Ativo);

public sealed record EntradaEstoqueRequisicao(int? Quantidade);

public sealed record OsCriacaoRequisicao(
    long? ClienteId, long? VeiculoId, long? MecanicoId, int? KmEntrada,
    string? DescricaoProblema, DateOnly? PrevisaoEntrega);

public sealed record OsAtualizacaoRequisicao(
    long? MecanicoId, string? DescricaoProblema, string? Diagnostico,
    decimal? Desconto, DateOnly? PrevisaoEntrega);

public sealed record StatusRequisicao(string? Status);

public sealed record ItemServicoRequisicao(string? Descricao, decimal? Quantidade, decimal? ValorUnitario);

public sealed record ItemPecaRequisicao(long? PecaId, int? Quantidade);

public sealed record PagamentoRequisicao(long? OsId, decimal? Valor, string? Forma, int? Parcelas, string? Observacao);

/// <param name="Pin">PIN de ponto (4 a 6 dígitos). Na edição, null mantém o atual; informado, troca e desbloqueia.</param>
/// <param name="NomeSocial">Opcional (até 120). Quando informado, é o nome exibido em todo o sistema.</param>
public sealed record UsuarioRequisicao(string? Nome, string? Email, string? Perfil, string? Senha, bool? Ativo,
    string? Pin = null, string? NomeSocial = null);

/// <summary>Bater ponto. Tipo = o que a tela mostrou ao funcionário; origem = "app" ou "painel".</summary>
public sealed record RegistroPontoRequisicao(string? Tipo, string? Origem, string? Pin = null);

/// <summary>Marcação incluída pelo admin (esquecimento). Hora no formato HH:mm.</summary>
public sealed record AjustePontoRequisicao(long? UsuarioId, DateOnly? Data, string? Tipo, string? Hora, string? Justificativa);

/// <summary>Jornada padrão. Horários no formato HH:mm.</summary>
public sealed record JornadaRequisicao(string? Entrada, string? SaidaAlmoco, string? VoltaAlmoco, string? Saida, int? ToleranciaMinutos);

/// <summary>Ajuste de ponto já validado.</summary>
public sealed record AjustePonto(long UsuarioId, DateOnly Data, string Tipo, TimeOnly Hora, string Justificativa);

/// <summary>Jornada já validada.</summary>
public sealed record Jornada(TimeOnly Entrada, TimeOnly SaidaAlmoco, TimeOnly VoltaAlmoco, TimeOnly Saida, int ToleranciaMinutos);

/// <summary>Lote de operações feitas offline no app do mecânico.</summary>
public sealed record SyncRequisicao(IReadOnlyList<OperacaoSync>? Operacoes);

/// <summary>
/// Uma operação offline. <see cref="Id"/> é gerado no aparelho (UUID) e garante
/// idempotência: reenviar a mesma operação não a aplica duas vezes.
/// </summary>
public sealed record OperacaoSync(
    Guid? Id, string? Tipo, long? OsId, string? Status, string? Diagnostico,
    long? PecaId, int? Quantidade, DateTimeOffset? CriadoEm);

/// <summary>
/// Resultado por operação. <see cref="Definitivo"/> = true indica que o aparelho pode
/// remover a operação da fila (aplicada ou rejeitada por regra de negócio); false
/// indica falha temporária e a operação deve ser reenviada.
/// </summary>
public sealed record ResultadoOperacaoSync(Guid? Id, bool Sucesso, bool Definitivo, bool Duplicada, string? Mensagem);
