using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Validacao;

namespace OficinaDigital.Tests;

public class ValidadorRequisicoesTests
{
    private static readonly DateOnly Hoje = new(2026, 11, 26);

    [Fact]
    public void Cliente_valido_e_normalizado()
    {
        var r = ValidadorRequisicoes.Cliente(new ClienteRequisicao(
            "  Maria da Silva ", "f", "529.982.247-25", "(11) 98765-4321", " Maria@Exemplo.com ", null, ""));

        Assert.True(r.Ok);
        Assert.Equal("Maria da Silva", r.Valor!.Nome);
        Assert.Equal("F", r.Valor.TipoPessoa);
        Assert.Equal("52998224725", r.Valor.Documento);
        Assert.Equal("11987654321", r.Valor.Telefone);
        Assert.Equal("maria@exemplo.com", r.Valor.Email);
        Assert.Null(r.Valor.Observacoes);
    }

    [Fact]
    public void Cliente_invalido_retorna_erros_por_campo()
    {
        var r = ValidadorRequisicoes.Cliente(new ClienteRequisicao("Al", "X", "123", "abc", "x@", null, null));

        Assert.False(r.Ok);
        Assert.Contains("nome", r.Erros.Keys);
        Assert.Contains("tipo_pessoa", r.Erros.Keys);
        Assert.Contains("telefone", r.Erros.Keys);
        Assert.Contains("email", r.Erros.Keys);
    }

    [Fact]
    public void Cliente_pj_com_cpf_e_rejeitado()
    {
        var r = ValidadorRequisicoes.Cliente(new ClienteRequisicao("Empresa X", "J", "52998224725", null, null, null, null));
        Assert.Equal("CNPJ inválido.", Assert.Single(r.Erros["documento"]));
    }

    [Fact]
    public void Corpo_ausente_e_rejeitado()
    {
        Assert.Contains("corpo", ValidadorRequisicoes.Cliente(null).Erros.Keys);
        Assert.Contains("corpo", ValidadorRequisicoes.Pagamento(null).Erros.Keys);
    }

    [Fact]
    public void Veiculo_normaliza_placa_e_aplica_km_padrao()
    {
        var r = ValidadorRequisicoes.Veiculo(new VeiculoRequisicao(1, "bra-2e19", "VW", "Gol", 2019, null, null), new DateTime(2026, 11, 26));
        Assert.True(r.Ok);
        Assert.Equal("BRA2E19", r.Valor!.Placa);
        Assert.Equal(0, r.Valor.Km);
    }

    [Fact]
    public void Veiculo_sem_cliente_e_com_placa_invalida()
    {
        var r = ValidadorRequisicoes.Veiculo(new VeiculoRequisicao(null, "XX-99", "VW", "Gol", 1900, null, -5));
        Assert.Contains("cliente_id", r.Erros.Keys);
        Assert.Contains("placa", r.Erros.Keys);
        Assert.Contains("ano", r.Erros.Keys);
        Assert.Contains("km", r.Erros.Keys);
    }

    [Fact]
    public void Peca_com_venda_abaixo_do_custo_e_rejeitada()
    {
        var r = ValidadorRequisicoes.Peca(new PecaRequisicao("p-1", "Pastilha", null, null, 50m, 40m, 5, 1, null), criacao: true);
        Assert.Contains("preco_venda", r.Erros.Keys);
    }

    [Fact]
    public void Peca_na_edicao_nao_aceita_estoque()
    {
        var r = ValidadorRequisicoes.Peca(new PecaRequisicao("P-1", "Pastilha", null, "un", 10m, 20m, 99, 1, true), criacao: false);
        Assert.Contains("estoque", r.Erros.Keys);
    }

    [Fact]
    public void Peca_valida_normaliza_codigo_e_unidade()
    {
        var r = ValidadorRequisicoes.Peca(new PecaRequisicao("oleo-5w30", "Óleo 5W30", "Lubrax", "l", 30m, 50m, null, null, null), criacao: true);
        Assert.True(r.Ok);
        Assert.Equal("OLEO-5W30", r.Valor!.Codigo);
        Assert.Equal("L", r.Valor.Unidade);
        Assert.Equal(0, r.Valor.Estoque);
    }

    [Fact]
    public void Os_exige_cliente_veiculo_km_e_descricao()
    {
        var r = ValidadorRequisicoes.OsCriacao(new OsCriacaoRequisicao(null, null, null, null, "x", null), Hoje);
        Assert.Contains("cliente_id", r.Erros.Keys);
        Assert.Contains("veiculo_id", r.Erros.Keys);
        Assert.Contains("km_entrada", r.Erros.Keys);
        Assert.Contains("descricao_problema", r.Erros.Keys);
    }

    [Fact]
    public void Os_com_previsao_no_passado_e_rejeitada()
    {
        var r = ValidadorRequisicoes.OsCriacao(new OsCriacaoRequisicao(1, 1, null, 1000, "Ruído no freio", Hoje.AddDays(-1)), Hoje);
        Assert.Contains("previsao_entrega", r.Erros.Keys);
    }

    [Fact]
    public void Atualizacao_de_os_vazia_e_rejeitada()
    {
        var r = ValidadorRequisicoes.OsAtualizacao(new OsAtualizacaoRequisicao(null, null, "   ", null, null), Hoje);
        Assert.Contains("corpo", r.Erros.Keys);
    }

    [Theory]
    [InlineData("pix", 1, true)]
    [InlineData("credito", 6, true)]
    [InlineData("pix", 3, false)]       // parcelamento só no crédito
    [InlineData("credito", 13, false)]
    [InlineData("cheque", 1, false)]
    public void Pagamento_forma_e_parcelas(string forma, int parcelas, bool esperado)
    {
        var r = ValidadorRequisicoes.Pagamento(new PagamentoRequisicao(1, 100m, forma, parcelas, null));
        Assert.Equal(esperado, r.Ok);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(10.001)]
    public void Pagamento_com_valor_invalido(double valor)
    {
        var r = ValidadorRequisicoes.Pagamento(new PagamentoRequisicao(1, (decimal)valor, "pix", 1, null));
        Assert.Contains("valor", r.Erros.Keys);
    }

    [Fact]
    public void Status_e_normalizado_e_validado()
    {
        Assert.Equal("em_andamento", ValidadorRequisicoes.Status(new StatusRequisicao(" EM_ANDAMENTO ")).Valor!.Status);
        Assert.False(ValidadorRequisicoes.Status(new StatusRequisicao("voando")).Ok);
        Assert.False(ValidadorRequisicoes.Status(null).Ok);
    }

    [Fact]
    public void Usuario_exige_senha_forte_na_criacao()
    {
        var fraca = ValidadorRequisicoes.Usuario(new UsuarioRequisicao("Fulano", "f@x.com", "atendente", "123", null), criacao: true);
        Assert.Contains("senha", fraca.Erros.Keys);
        var semSenhaNaEdicao = ValidadorRequisicoes.Usuario(new UsuarioRequisicao("Fulano", "F@X.com", "atendente", null, null), criacao: false);
        Assert.True(semSenhaNaEdicao.Ok);
        Assert.Equal("f@x.com", semSenhaNaEdicao.Valor!.Email);
    }

    [Fact]
    public void Sync_rejeita_lote_vazio_grande_ou_com_ids_repetidos()
    {
        Assert.False(ValidadorRequisicoes.Sync(new SyncRequisicao([])).Ok);
        Assert.False(ValidadorRequisicoes.Sync(null).Ok);

        var muitas = Enumerable.Range(0, 101).Select(_ => Operacao("status", status: "em_andamento")).ToList();
        Assert.False(ValidadorRequisicoes.Sync(new SyncRequisicao(muitas)).Ok);

        var repetida = Operacao("status", status: "em_andamento");
        Assert.False(ValidadorRequisicoes.Sync(new SyncRequisicao([repetida, repetida])).Ok);
    }

    [Fact]
    public void Operacao_sync_do_mecanico_respeita_status_permitidos()
    {
        Assert.Null(ValidadorRequisicoes.OperacaoSync(Operacao("status", status: "concluida"), "mecanico"));
        Assert.NotNull(ValidadorRequisicoes.OperacaoSync(Operacao("status", status: "entregue"), "mecanico"));
        Assert.NotNull(ValidadorRequisicoes.OperacaoSync(Operacao("status", status: "cancelada"), "mecanico"));
        Assert.Null(ValidadorRequisicoes.OperacaoSync(Operacao("status", status: "entregue"), "atendente"));
    }

    [Fact]
    public void Operacao_sync_valida_campos_por_tipo()
    {
        Assert.NotNull(ValidadorRequisicoes.OperacaoSync(Operacao("peca", pecaId: 1, quantidade: 0), "mecanico"));
        Assert.Null(ValidadorRequisicoes.OperacaoSync(Operacao("peca", pecaId: 1, quantidade: 2), "mecanico"));
        Assert.NotNull(ValidadorRequisicoes.OperacaoSync(Operacao("diagnostico", diagnostico: " "), "mecanico"));
        Assert.NotNull(ValidadorRequisicoes.OperacaoSync(Operacao("apagar_tudo"), "mecanico"));
        Assert.NotNull(ValidadorRequisicoes.OperacaoSync(Operacao("status", status: "concluida") with { Id = Guid.Empty }, "mecanico"));
    }

    private static OperacaoSync Operacao(string tipo, string? status = null, string? diagnostico = null, long? pecaId = null, int? quantidade = null) =>
        new(Guid.NewGuid(), tipo, 10, status, diagnostico, pecaId, quantidade, DateTimeOffset.UtcNow);
}
