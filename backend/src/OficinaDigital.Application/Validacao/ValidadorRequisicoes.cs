using OficinaDigital.Application.Contratos;
using OficinaDigital.Domain;
using OficinaDigital.Domain.Pagamentos;
using OficinaDigital.Domain.Ponto;
using static OficinaDigital.Application.Validacao.ValidadorCampos;

namespace OficinaDigital.Application.Validacao;

/// <summary>
/// Valida e normaliza os corpos de requisição antes de chegar ao banco.
/// O banco repete as regras essenciais (CHECK/trigger); aqui o objetivo é
/// responder cedo, com mensagens por campo em português.
/// </summary>
public static class ValidadorRequisicoes
{
    private const string Obrigatorio = "Campo obrigatório.";

    public static Resultado<LoginRequisicao> Login(LoginRequisicao? r)
    {
        var e = new ErrosValidacao();
        if (r is null) return Resultado<LoginRequisicao>.Falha("corpo", "Corpo da requisição ausente.");
        var email = NormalizarEmail(r.Email);
        e.Se(email.Length is 0 or > TamanhoMaximoEmail, "email", "Informe o e-mail.");
        e.Se(string.IsNullOrEmpty(r.Senha) || r.Senha.Length > 128, "senha", "Informe a senha.");
        return Resultado<LoginRequisicao>.De(r with { Email = email }, e);
    }

    public static Resultado<ClienteRequisicao> Cliente(ClienteRequisicao? r)
    {
        if (r is null) return Resultado<ClienteRequisicao>.Falha("corpo", "Corpo da requisição ausente.");
        var e = new ErrosValidacao();

        var nome = Limpar(r.Nome);
        e.Se(!TextoValido(nome, 3, 150), "nome", "O nome deve ter entre 3 e 150 caracteres.");

        var tipo = Limpar(r.TipoPessoa)?.ToUpperInvariant();
        e.Se(tipo is not ("F" or "J"), "tipo_pessoa", "Use F (pessoa física) ou J (pessoa jurídica).");

        var documento = ValidadorDocumento.Normalizar(r.Documento);
        if (documento.Length == 0) e.Adicionar("documento", Obrigatorio);
        else if (tipo == "F" && !ValidadorDocumento.CpfValido(documento)) e.Adicionar("documento", "CPF inválido.");
        else if (tipo == "J" && !ValidadorDocumento.CnpjValido(documento)) e.Adicionar("documento", "CNPJ inválido.");

        string? telefone = null;
        if (Limpar(r.Telefone) is not null)
        {
            telefone = NormalizarTelefone(r.Telefone);
            e.Se(!TelefoneValido(telefone), "telefone", "Telefone inválido: use DDD + número (10 ou 11 dígitos).");
        }

        string? email = null;
        if (Limpar(r.Email) is not null)
        {
            email = NormalizarEmail(r.Email);
            e.Se(!EmailValido(email), "email", "E-mail inválido.");
        }

        var endereco = Limpar(r.Endereco);
        e.Se(endereco is not null && !TextoValido(endereco, 3, 250), "endereco", "O endereço deve ter até 250 caracteres.");
        var observacoes = Limpar(r.Observacoes);
        e.Se(observacoes is not null && observacoes.Length > 2000, "observacoes", "Máximo de 2000 caracteres.");
        var nomeSocial = NomeSocial(r.NomeSocial, e);

        return Resultado<ClienteRequisicao>.De(
            new ClienteRequisicao(nome, tipo, documento, telefone, email, endereco, observacoes, nomeSocial), e);
    }

    public const int TamanhoMaximoNomeSocial = 120;

    /// <summary>Nome social opcional: vazio vira null; se informado, de 2 a 120 caracteres.</summary>
    private static string? NomeSocial(string? valor, ErrosValidacao e)
    {
        var nomeSocial = Limpar(valor);
        e.Se(nomeSocial is not null && !TextoValido(nomeSocial, 2, TamanhoMaximoNomeSocial), "nome_social",
            $"O nome social deve ter entre 2 e {TamanhoMaximoNomeSocial} caracteres.");
        return nomeSocial;
    }

    public static Resultado<VeiculoRequisicao> Veiculo(VeiculoRequisicao? r, DateTime? hoje = null)
    {
        if (r is null) return Resultado<VeiculoRequisicao>.Falha("corpo", "Corpo da requisição ausente.");
        var e = new ErrosValidacao();

        e.Se(r.ClienteId is null or <= 0, "cliente_id", "Informe o cliente.");
        var placa = ValidadorPlaca.Normalizar(r.Placa);
        e.Se(!ValidadorPlaca.Valida(placa), "placa", "Placa inválida: use ABC1234 ou ABC1D23.");
        var marca = Limpar(r.Marca);
        e.Se(!TextoValido(marca, 2, 60), "marca", "A marca deve ter entre 2 e 60 caracteres.");
        var modelo = Limpar(r.Modelo);
        e.Se(!TextoValido(modelo, 1, 80), "modelo", "O modelo deve ter até 80 caracteres.");
        e.Se(!AnoValido(r.Ano, hoje), "ano", "Ano inválido (de 1950 até o próximo ano).");
        var cor = Limpar(r.Cor);
        e.Se(cor is not null && !TextoValido(cor, 2, 30), "cor", "A cor deve ter até 30 caracteres.");
        var km = r.Km ?? 0;
        e.Se(!KmValido(km), "km", "Quilometragem inválida.");

        return Resultado<VeiculoRequisicao>.De(new VeiculoRequisicao(r.ClienteId, placa, marca, modelo, r.Ano, cor, km), e);
    }

    /// <param name="criacao">Na criação o estoque inicial é aceito; na edição, estoque só muda por entrada ou OS.</param>
    public static Resultado<PecaRequisicao> Peca(PecaRequisicao? r, bool criacao)
    {
        if (r is null) return Resultado<PecaRequisicao>.Falha("corpo", "Corpo da requisição ausente.");
        var e = new ErrosValidacao();

        var codigo = NormalizarCodigoPeca(r.Codigo);
        e.Se(!CodigoPecaValido(codigo), "codigo", "Código inválido: 2 a 30 caracteres A-Z, 0-9, ponto, hífen ou sublinhado.");
        var nome = Limpar(r.Nome);
        e.Se(!TextoValido(nome, 2, 150), "nome", "O nome deve ter entre 2 e 150 caracteres.");
        var fabricante = Limpar(r.Fabricante);
        e.Se(fabricante is not null && fabricante.Length > 80, "fabricante", "Máximo de 80 caracteres.");
        var unidade = (Limpar(r.Unidade) ?? "UN").ToUpperInvariant();
        e.Se(!UnidadesPeca.Todas.Contains(unidade), "unidade", "Unidade inválida (UN, PC, JG, L, KG ou M).");

        var custo = r.PrecoCusto ?? 0m;
        e.Se(!DinheiroValido(custo), "preco_custo", "Preço de custo inválido.");
        if (r.PrecoVenda is null) e.Adicionar("preco_venda", Obrigatorio);
        else if (!DinheiroValido(r.PrecoVenda)) e.Adicionar("preco_venda", "Preço de venda inválido.");
        else if (r.PrecoVenda < custo) e.Adicionar("preco_venda", "O preço de venda não pode ser menor que o custo.");

        int? estoque = null;
        if (criacao)
        {
            estoque = r.Estoque ?? 0;
            e.Se(estoque is < 0 or > 1_000_000, "estoque", "Estoque inicial inválido.");
        }
        else
        {
            e.Se(r.Estoque is not null, "estoque", "O estoque só muda por entrada de estoque ou pelas ordens de serviço.");
        }

        var minimo = r.EstoqueMinimo ?? 0;
        e.Se(minimo is < 0 or > 1_000_000, "estoque_minimo", "Estoque mínimo inválido.");

        return Resultado<PecaRequisicao>.De(
            new PecaRequisicao(codigo, nome, fabricante, unidade, custo, r.PrecoVenda, estoque, minimo, r.Ativo ?? true), e);
    }

    public static Resultado<EntradaEstoqueRequisicao> EntradaEstoque(EntradaEstoqueRequisicao? r)
    {
        var e = new ErrosValidacao();
        e.Se(r?.Quantidade is null or <= 0 or > 100_000, "quantidade", "A quantidade deve estar entre 1 e 100000.");
        return Resultado<EntradaEstoqueRequisicao>.De(r ?? new EntradaEstoqueRequisicao(null), e);
    }

    public static Resultado<OsCriacaoRequisicao> OsCriacao(OsCriacaoRequisicao? r, DateOnly hoje)
    {
        if (r is null) return Resultado<OsCriacaoRequisicao>.Falha("corpo", "Corpo da requisição ausente.");
        var e = new ErrosValidacao();
        e.Se(r.ClienteId is null or <= 0, "cliente_id", "Informe o cliente.");
        e.Se(r.VeiculoId is null or <= 0, "veiculo_id", "Informe o veículo.");
        e.Se(r.MecanicoId is <= 0, "mecanico_id", "Mecânico inválido.");
        if (r.KmEntrada is null) e.Adicionar("km_entrada", Obrigatorio);
        else e.Se(!KmValido(r.KmEntrada), "km_entrada", "Quilometragem inválida.");
        var descricao = Limpar(r.DescricaoProblema);
        e.Se(!TextoValido(descricao, 3, 2000), "descricao_problema", "Descreva o problema (3 a 2000 caracteres).");
        e.Se(r.PrevisaoEntrega is { } p && p < hoje, "previsao_entrega", "A previsão de entrega não pode estar no passado.");
        return Resultado<OsCriacaoRequisicao>.De(r with { DescricaoProblema = descricao }, e);
    }

    public static Resultado<OsAtualizacaoRequisicao> OsAtualizacao(OsAtualizacaoRequisicao? r, DateOnly hoje)
    {
        if (r is null) return Resultado<OsAtualizacaoRequisicao>.Falha("corpo", "Corpo da requisição ausente.");
        var e = new ErrosValidacao();
        var descricao = Limpar(r.DescricaoProblema);
        var diagnostico = Limpar(r.Diagnostico);
        e.Se(r.MecanicoId is null && descricao is null && diagnostico is null && r.Desconto is null && r.PrevisaoEntrega is null,
             "corpo", "Informe ao menos um campo para alterar.");
        e.Se(r.MecanicoId is <= 0, "mecanico_id", "Mecânico inválido.");
        e.Se(descricao is not null && !TextoValido(descricao, 3, 2000), "descricao_problema", "Entre 3 e 2000 caracteres.");
        e.Se(diagnostico is not null && !TextoValido(diagnostico, 1, 4000), "diagnostico", "Máximo de 4000 caracteres.");
        e.Se(r.Desconto is not null && !DinheiroValido(r.Desconto), "desconto", "Desconto inválido.");
        e.Se(r.PrevisaoEntrega is { } p && p < hoje, "previsao_entrega", "A previsão de entrega não pode estar no passado.");
        return Resultado<OsAtualizacaoRequisicao>.De(r with { DescricaoProblema = descricao, Diagnostico = diagnostico }, e);
    }

    public static Resultado<StatusRequisicao> Status(StatusRequisicao? r)
    {
        var e = new ErrosValidacao();
        var status = Limpar(r?.Status)?.ToLowerInvariant();
        e.Se(!StatusOs.Valido(status), "status", "Status inválido.");
        return Resultado<StatusRequisicao>.De(new StatusRequisicao(status), e);
    }

    public static Resultado<ItemServicoRequisicao> ItemServico(ItemServicoRequisicao? r)
    {
        if (r is null) return Resultado<ItemServicoRequisicao>.Falha("corpo", "Corpo da requisição ausente.");
        var e = new ErrosValidacao();
        var descricao = Limpar(r.Descricao);
        e.Se(!TextoValido(descricao, 3, 200), "descricao", "A descrição deve ter entre 3 e 200 caracteres.");
        var quantidade = r.Quantidade ?? 1m;
        e.Se(quantidade <= 0 || quantidade > 999_999.99m || decimal.Round(quantidade, 2) != quantidade,
             "quantidade", "Quantidade inválida.");
        if (r.ValorUnitario is null) e.Adicionar("valor_unitario", Obrigatorio);
        else e.Se(!DinheiroValido(r.ValorUnitario), "valor_unitario", "Valor inválido.");
        return Resultado<ItemServicoRequisicao>.De(new ItemServicoRequisicao(descricao, quantidade, r.ValorUnitario), e);
    }

    public static Resultado<ItemPecaRequisicao> ItemPeca(ItemPecaRequisicao? r)
    {
        var e = new ErrosValidacao();
        e.Se(r?.PecaId is null or <= 0, "peca_id", "Informe a peça.");
        e.Se(r?.Quantidade is null or <= 0 or > 10_000, "quantidade", "A quantidade deve estar entre 1 e 10000.");
        return Resultado<ItemPecaRequisicao>.De(r ?? new ItemPecaRequisicao(null, null), e);
    }

    public static Resultado<PagamentoRequisicao> Pagamento(PagamentoRequisicao? r)
    {
        if (r is null) return Resultado<PagamentoRequisicao>.Falha("corpo", "Corpo da requisição ausente.");
        var e = new ErrosValidacao();
        e.Se(r.OsId is null or <= 0, "os_id", "Informe a ordem de serviço.");
        e.Se(!DinheiroValido(r.Valor, permiteZero: false), "valor", "O valor deve ser maior que zero, com até 2 casas decimais.");
        var forma = Limpar(r.Forma)?.ToLowerInvariant();
        var parcelas = r.Parcelas ?? 1;
        // Strategy: cada forma de pagamento valida o próprio parcelamento.
        if (FormaPagamento.TentarObter(forma, out var estrategia))
            Capturar(e, () => estrategia!.ValidarParcelamento(parcelas));
        else
        {
            e.Adicionar("forma", "Forma de pagamento inválida.");
            e.Se(parcelas < 1 || parcelas > FormaPagamento.MaximoParcelas, "parcelas", $"Parcelas de 1 a {FormaPagamento.MaximoParcelas}.");
        }
        var observacao = Limpar(r.Observacao);
        e.Se(observacao is not null && observacao.Length > 250, "observacao", "Máximo de 250 caracteres.");
        return Resultado<PagamentoRequisicao>.De(new PagamentoRequisicao(r.OsId, r.Valor, forma, parcelas, observacao), e);
    }

    /// <param name="criacao">Na criação a senha é obrigatória; na edição, opcional.</param>
    public static Resultado<UsuarioRequisicao> Usuario(UsuarioRequisicao? r, bool criacao)
    {
        if (r is null) return Resultado<UsuarioRequisicao>.Falha("corpo", "Corpo da requisição ausente.");
        var e = new ErrosValidacao();
        var nome = Limpar(r.Nome);
        e.Se(!TextoValido(nome, 3, 120), "nome", "O nome deve ter entre 3 e 120 caracteres.");
        var email = NormalizarEmail(r.Email);
        e.Se(!EmailValido(email), "email", "E-mail inválido.");
        var perfil = Limpar(r.Perfil)?.ToLowerInvariant();
        e.Se(!Perfis.Valido(perfil), "perfil", "Perfil inválido (admin, atendente ou mecanico).");
        if (criacao || r.Senha is not null)
            e.Se(!SenhaForte(r.Senha), "senha", "A senha deve ter de 10 a 128 caracteres, com letras e números.");
        var pin = Limpar(r.Pin);
        e.Se(pin is not null && !PinValido(pin), "pin", "O PIN deve ter de 4 a 6 dígitos, sem todos iguais.");
        var nomeSocial = NomeSocial(r.NomeSocial, e);
        return Resultado<UsuarioRequisicao>.De(new UsuarioRequisicao(nome, email, perfil, r.Senha, r.Ativo ?? true, pin, nomeSocial), e);
    }

    // -------------------------------------------------------------------------
    // Ponto
    // -------------------------------------------------------------------------
    private static readonly string[] FormatosHora = ["HH:mm", "HH:mm:ss"];

    /// <summary>Lê "08:00" ou "08:00:00" (24 h).</summary>
    public static bool TentarLerHora(string? texto, out TimeOnly hora) =>
        TimeOnly.TryParseExact(texto?.Trim(), FormatosHora, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out hora);

    public static Resultado<RegistroPontoRequisicao> RegistroPonto(RegistroPontoRequisicao? r)
    {
        var e = new ErrosValidacao();
        var tipo = Limpar(r?.Tipo)?.ToLowerInvariant();
        e.Se(!TiposMarcacao.Valido(tipo), "tipo", "Tipo de marcação inválido.");
        var origem = Limpar(r?.Origem)?.ToLowerInvariant() ?? "app";
        e.Se(!TiposMarcacao.OrigensFuncionario.Contains(origem), "origem", "Origem inválida (app ou painel).");
        var pin = Limpar(r?.Pin);
        e.Se(pin is null || !pin.All(char.IsAsciiDigit) || pin.Length is < 4 or > 6, "pin", "Informe o seu PIN de ponto (4 a 6 dígitos).");
        return Resultado<RegistroPontoRequisicao>.De(new RegistroPontoRequisicao(tipo, origem, pin), e);
    }

    /// <param name="hoje">Data de hoje em Brasília: não se inclui marcação em dia futuro.</param>
    public static Resultado<AjustePonto> AjusteDePonto(AjustePontoRequisicao? r, DateOnly hoje)
    {
        if (r is null) return Resultado<AjustePonto>.Falha("corpo", "Corpo da requisição ausente.");
        var e = new ErrosValidacao();
        e.Se(r.UsuarioId is null or <= 0, "usuario_id", "Informe o funcionário.");
        if (r.Data is null) e.Adicionar("data", Obrigatorio);
        else if (r.Data > hoje) e.Adicionar("data", "Não é possível incluir marcação em dia futuro.");
        else e.Se(r.Data < hoje.AddDays(-366), "data", "Ajustes são aceitos para até 1 ano atrás.");
        var tipo = Limpar(r.Tipo)?.ToLowerInvariant();
        e.Se(!TiposMarcacao.Valido(tipo), "tipo", "Tipo de marcação inválido.");
        e.Se(!TentarLerHora(r.Hora, out var hora), "hora", "Hora inválida: use HH:mm.");
        var justificativa = Limpar(r.Justificativa);
        e.Se(!TextoValido(justificativa, 5, 300), "justificativa", "Informe a justificativa (5 a 300 caracteres).");
        return e.Vazio
            ? Resultado<AjustePonto>.De(new AjustePonto(r.UsuarioId!.Value, r.Data!.Value, tipo!, hora, justificativa!), e)
            : Resultado<AjustePonto>.De(null!, e);
    }

    public static Resultado<Jornada> JornadaDeTrabalho(JornadaRequisicao? r)
    {
        if (r is null) return Resultado<Jornada>.Falha("corpo", "Corpo da requisição ausente.");
        var e = new ErrosValidacao();
        e.Se(!TentarLerHora(r.Entrada, out var entrada), "entrada", "Hora inválida: use HH:mm.");
        e.Se(!TentarLerHora(r.SaidaAlmoco, out var saidaAlmoco), "saida_almoco", "Hora inválida: use HH:mm.");
        e.Se(!TentarLerHora(r.VoltaAlmoco, out var voltaAlmoco), "volta_almoco", "Hora inválida: use HH:mm.");
        e.Se(!TentarLerHora(r.Saida, out var saida), "saida", "Hora inválida: use HH:mm.");
        var tolerancia = r.ToleranciaMinutos ?? 5;
        if (!e.Vazio) return Resultado<Jornada>.De(null!, e);

        // A regra (ordem dos horários e tolerância) é da entidade de domínio.
        JornadaTrabalho? jornada = null;
        Capturar(e, () => jornada = JornadaTrabalho.Criar(entrada, saidaAlmoco, voltaAlmoco, saida, tolerancia));
        return jornada is null
            ? Resultado<Jornada>.De(null!, e)
            : Resultado<Jornada>.De(new Jornada(jornada.Entrada, jornada.SaidaAlmoco, jornada.VoltaAlmoco, jornada.Saida, jornada.ToleranciaMinutos), e);
    }

    /// <summary>Executa uma regra do domínio e converte a violação em erro de campo.</summary>
    private static void Capturar(ErrosValidacao e, Action regra)
    {
        try { regra(); }
        catch (RegraDeNegocioException ex) { e.Adicionar(ex.Campo ?? "corpo", ex.Message); }
    }

    public const int MaximoOperacoesSync = 100;

    /// <summary>Valida o envelope do lote (tamanho e ids únicos).</summary>
    public static Resultado<SyncRequisicao> Sync(SyncRequisicao? r)
    {
        var e = new ErrosValidacao();
        var ops = r?.Operacoes;
        if (ops is null || ops.Count == 0)
            e.Adicionar("operacoes", "Envie ao menos uma operação.");
        else if (ops.Count > MaximoOperacoesSync)
            e.Adicionar("operacoes", $"Máximo de {MaximoOperacoesSync} operações por lote.");
        else
        {
            var ids = ops.Where(o => o?.Id is not null).Select(o => o!.Id!.Value).ToList();
            e.Se(ids.Count != ids.Distinct().Count(), "operacoes", "Há operações com id repetido no lote.");
        }
        return Resultado<SyncRequisicao>.De(r ?? new SyncRequisicao(null), e);
    }

    /// <summary>
    /// Valida uma operação do lote. Retorna a mensagem de erro (definitivo) ou null se válida.
    /// O mecânico só pode definir os status permitidos ao app.
    /// </summary>
    public static string? OperacaoSync(OperacaoSync? op, string perfil)
    {
        if (op is null) return "Operação vazia.";
        if (op.Id is null || op.Id == Guid.Empty) return "Operação sem id.";
        if (op.Tipo is null || !TiposOperacaoSync.Todos.Contains(op.Tipo)) return "Tipo de operação inválido.";
        if (op.OsId is null or <= 0) return "Ordem de serviço não informada.";

        switch (op.Tipo)
        {
            case TiposOperacaoSync.Status:
                if (!StatusOs.Valido(op.Status)) return "Status inválido.";
                if (perfil == Perfis.Mecanico && !StatusOs.PermitidosAoMecanico.Contains(op.Status!))
                    return "O mecânico não pode definir este status.";
                break;
            case TiposOperacaoSync.Diagnostico:
                if (!TextoValido(op.Diagnostico, 1, 4000)) return "Diagnóstico vazio ou acima de 4000 caracteres.";
                break;
            case TiposOperacaoSync.Peca:
                if (op.PecaId is null or <= 0) return "Peça não informada.";
                if (op.Quantidade is null or <= 0 or > 100) return "Quantidade da peça deve estar entre 1 e 100.";
                break;
        }
        return null;
    }
}
