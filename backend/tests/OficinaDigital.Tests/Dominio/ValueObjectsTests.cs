using OficinaDigital.Domain;
using OficinaDigital.Domain.ValueObjects;

namespace OficinaDigital.Tests.Dominio;

public class DinheiroTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(10.5)]
    [InlineData(9999999999.99)]
    public void Valores_validos(double valor) => Assert.Equal((decimal)valor, Dinheiro.De((decimal)valor).Valor);

    [Theory]
    [InlineData(-0.01)]
    [InlineData(10.555)]
    [InlineData(10000000000)]
    public void Valores_invalidos_lancam_regra_de_negocio(double valor) =>
        Assert.Throws<RegraDeNegocioException>(() => Dinheiro.De((decimal)valor));

    [Fact]
    public void Soma_subtracao_e_comparacao()
    {
        var a = Dinheiro.De(100m);
        var b = Dinheiro.De(35.5m);
        Assert.Equal(135.5m, (a + b).Valor);
        Assert.Equal(64.5m, (a - b).Valor);
        var outroA = Dinheiro.De(100m);
        Assert.True(a > b && b < a && a >= outroA && outroA <= a);
        Assert.Throws<RegraDeNegocioException>(() => b - a);
    }

    [Fact]
    public void E_imutavel_e_comparado_por_valor()
    {
        Assert.Equal(Dinheiro.De(10m), Dinheiro.De(10.00m));
        Assert.True(Dinheiro.Zero.EhZero);
        Assert.Null(typeof(Dinheiro).GetProperty(nameof(Dinheiro.Valor))!.SetMethod);
    }

    [Fact]
    public void Formata_em_reais_sem_depender_da_cultura() =>
        Assert.Equal("R$ 1.234,50", Dinheiro.De(1234.5m).ToString());
}

public class PlacaTests
{
    [Theory]
    [InlineData("abc-1234", "ABC1234", false)]
    [InlineData(" bra 2e19 ", "BRA2E19", true)]
    public void Cria_normalizada(string texto, string esperado, bool mercosul)
    {
        var placa = Placa.Criar(texto);
        Assert.Equal(esperado, placa.Valor);
        Assert.Equal(mercosul, placa.Mercosul);
    }

    [Theory]
    [InlineData("AB12345")]
    [InlineData("ABC12D3")]
    [InlineData("")]
    [InlineData(null)]
    public void Placa_invalida_lanca_com_campo(string? texto)
    {
        var e = Assert.Throws<RegraDeNegocioException>(() => Placa.Criar(texto));
        Assert.Equal("placa", e.Campo);
    }

    [Fact]
    public void Igualdade_por_valor() => Assert.Equal(Placa.Criar("abc1234"), Placa.Criar("ABC-1234"));
}

public class DocumentoTests
{
    [Fact]
    public void Cpf_valido_e_formatado()
    {
        var doc = Documento.Criar("F", "529.982.247-25");
        Assert.Equal(TipoDocumento.Cpf, doc.Tipo);
        Assert.Equal("52998224725", doc.Numero);
        Assert.Equal("529.982.247-25", doc.Formatado);
    }

    [Fact]
    public void Cnpj_alfanumerico_valido_e_formatado()
    {
        var doc = Documento.Criar("J", "12abc34501de35");
        Assert.Equal(TipoDocumento.Cnpj, doc.Tipo);
        Assert.Equal("12.ABC.345/01DE-35", doc.Formatado);
    }

    [Theory]
    [InlineData("F", "52998224724", "CPF inválido.")]
    [InlineData("J", "11222333000182", "CNPJ inválido.")]
    [InlineData("F", "11222333000181", "CPF inválido.")]   // CNPJ não passa como CPF
    [InlineData("X", "52998224725", "CPF inválido.")]
    public void Documento_invalido_lanca(string tipo, string numero, string mensagem)
    {
        var e = Assert.Throws<RegraDeNegocioException>(() => Documento.Criar(tipo, numero));
        Assert.Equal(mensagem, e.Message);
        Assert.Equal("documento", e.Campo);
    }

    [Fact]
    public void Validador_da_aplicacao_usa_o_value_object() =>
        Assert.Equal(Documento.CpfValido("52998224725"), Application.Validacao.ValidadorDocumento.CpfValido("52998224725"));
}
