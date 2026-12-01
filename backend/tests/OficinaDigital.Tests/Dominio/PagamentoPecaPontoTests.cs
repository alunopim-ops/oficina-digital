using OficinaDigital.Domain;
using OficinaDigital.Domain.Estoque;
using OficinaDigital.Domain.Pagamentos;
using OficinaDigital.Domain.Ponto;

namespace OficinaDigital.Tests.Dominio;

/// <summary>Padrão Strategy: uma bateria por forma de pagamento.</summary>
public class FormaPagamentoTests
{
    [Theory]
    [InlineData("dinheiro")]
    [InlineData("pix")]
    [InlineData("debito")]
    [InlineData("boleto")]
    public void A_vista_aceita_so_uma_parcela(string codigo)
    {
        var forma = FormaPagamento.De(codigo);
        Assert.False(forma.AceitaParcelamento);
        forma.Validar(100m, 1);
        var e = Assert.Throws<RegraDeNegocioException>(() => forma.Validar(100m, 2));
        Assert.Equal("Parcelamento só no cartão de crédito.", e.Message);
        Assert.Equal("parcelas", e.Campo);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(12)]
    public void Credito_aceita_de_1_a_12_parcelas(int parcelas)
    {
        Assert.True(FormaPagamento.Credito.AceitaParcelamento);
        FormaPagamento.Credito.Validar(100m, parcelas);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void Credito_fora_do_intervalo(int parcelas) =>
        Assert.Equal("Parcelas de 1 a 12.", Assert.Throws<RegraDeNegocioException>(() => FormaPagamento.Credito.Validar(100m, parcelas)).Message);

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(10.001)]
    public void Valor_invalido_em_qualquer_forma(double valor)
    {
        foreach (var forma in FormaPagamento.Todas)
            Assert.Equal("valor", Assert.Throws<RegraDeNegocioException>(() => forma.Validar((decimal)valor, 1)).Campo);
    }

    [Fact]
    public void Uma_estrategia_por_forma_e_mesmos_codigos_do_banco()
    {
        Assert.Equal(new[] { "dinheiro", "pix", "debito", "credito", "boleto" }, FormaPagamento.Todas.Select(f => f.Codigo));
        Assert.Equal(5, FormaPagamento.Todas.Select(f => f.GetType()).Distinct().Count());
        var sql = File.ReadAllText(Repositorio.Arquivo("db", "init", "03_tabelas.sql"));
        Assert.Contains("forma IN ('dinheiro', 'pix', 'debito', 'credito', 'boleto')", sql);
        Assert.Throws<RegraDeNegocioException>(() => FormaPagamento.De("cheque"));
    }
}

public class PecaTests
{
    private static Peca Filtro(int estoque = 6, int minimo = 2, bool ativa = true) =>
        Peca.Reconstituir(5, "Filtro de ar", estoque, minimo, ativa);

    [Fact]
    public void Baixar_e_dar_entrada()
    {
        var p = Filtro();
        p.BaixarEstoque(4);
        Assert.Equal(2, p.Estoque);
        Assert.True(p.EstaAbaixoDoMinimo); // no mínimo conta (igual ao trigger estoque_baixo)
        p.DarEntrada(10);
        Assert.Equal(12, p.Estoque);
        Assert.False(p.EstaAbaixoDoMinimo);
    }

    [Fact]
    public void Estoque_insuficiente_tem_a_mensagem_da_procedure()
    {
        var p = Filtro();
        var e = Assert.Throws<RegraDeNegocioException>(() => p.BaixarEstoque(99));
        Assert.Equal("Estoque insuficiente para \"Filtro de ar\": disponível 6, solicitado 99", e.Message);
        Assert.Equal(6, p.Estoque); // nada muda quando recusa
    }

    [Fact]
    public void Peca_inativa_nao_sai_do_estoque() =>
        Assert.Contains("inativa", Assert.Throws<RegraDeNegocioException>(() => Filtro(ativa: false).BaixarEstoque(1)).Message);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Quantidade_invalida_na_baixa(int qtd) => Assert.Throws<RegraDeNegocioException>(() => Filtro().BaixarEstoque(qtd));

    [Theory]
    [InlineData(0)]
    [InlineData(100001)]
    public void Entrada_fora_do_limite(int qtd) => Assert.Throws<RegraDeNegocioException>(() => Filtro().DarEntrada(qtd));

    [Fact]
    public void Inativa_nao_conta_como_abaixo_do_minimo() => Assert.False(Filtro(estoque: 0, ativa: false).EstaAbaixoDoMinimo);
}

public class PontoDominioTests
{
    private static readonly JornadaTrabalho Jornada = JornadaTrabalho.Padrao();

    [Fact]
    public void Jornada_padrao_tem_8h_e_almoco_de_1h()
    {
        Assert.Equal(TimeSpan.FromHours(8), Jornada.CargaDiaria);
        Assert.Equal(TimeSpan.FromHours(1), Jornada.Almoco);
        Assert.Equal(new TimeOnly(12, 30), Jornada.HorarioPrevisto(TiposMarcacao.VoltaAlmoco));
    }

    [Fact]
    public void Jornada_invalida()
    {
        Assert.Equal("corpo", Assert.Throws<RegraDeNegocioException>(
            () => JornadaTrabalho.Criar(new(8, 0), new(13, 30), new(12, 30), new(17, 0))).Campo);
        Assert.Equal("tolerancia_minutos", Assert.Throws<RegraDeNegocioException>(
            () => JornadaTrabalho.Criar(new(8, 0), new(11, 30), new(12, 30), new(17, 0), 31)).Campo);
    }

    // Mesmos casos de db/tests/06_ponto.sql (tolerância de 5 min, diferença truncada).
    [Theory]
    [InlineData("entrada", 8, 5, SituacaoMarcacao.NoHorario, 0)]
    [InlineData("entrada", 8, 6, SituacaoMarcacao.Atrasado, 6)]
    [InlineData("entrada", 8, 17, SituacaoMarcacao.Atrasado, 17)]
    [InlineData("entrada", 7, 50, SituacaoMarcacao.NoHorario, 0)]
    [InlineData("volta_almoco", 12, 34, SituacaoMarcacao.NoHorario, 0)]
    [InlineData("volta_almoco", 12, 40, SituacaoMarcacao.Atrasado, 10)]
    [InlineData("saida", 16, 50, SituacaoMarcacao.Antecipado, 0)]
    [InlineData("saida", 16, 56, SituacaoMarcacao.NoHorario, 0)]
    [InlineData("saida_almoco", 11, 20, SituacaoMarcacao.Antecipado, 0)]
    public void Calculo_de_atraso_com_tolerancia(string tipo, int h, int m, SituacaoMarcacao situacao, int atraso)
    {
        var marcacao = MarcacaoPonto.Registrar(tipo, new TimeOnly(h, m), Jornada);
        Assert.Equal(situacao, marcacao.Situacao);
        Assert.Equal(atraso, marcacao.MinutosAtraso);
    }

    [Fact]
    public void Diferenca_e_truncada_como_no_sql()
    {
        Assert.Equal(5, MarcacaoPonto.Registrar("entrada", new TimeOnly(8, 5, 59), Jornada).DiferencaMinutos);
        Assert.Equal(-10, MarcacaoPonto.Registrar("saida", new TimeOnly(16, 50), Jornada).DiferencaMinutos);
    }

    [Fact]
    public void Marcacao_guarda_o_previsto_da_epoca()
    {
        // Gravada quando a entrada prevista era 08:00; a jornada mudar depois não altera o atraso.
        var antiga = MarcacaoPonto.Reconstituir("entrada", new TimeOnly(8, 17), new TimeOnly(8, 0), 5);
        Assert.Equal(17, antiga.MinutosAtraso);
        Assert.Throws<RegraDeNegocioException>(() => MarcacaoPonto.Reconstituir("cafe", new(8, 0), new(8, 0), 5));
    }
}
