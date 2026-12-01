using OficinaDigital.Application.Validacao;

namespace OficinaDigital.Tests;

public class ValidadorPlacaTests
{
    [Theory]
    [InlineData("ABC1234")]   // padrão antigo
    [InlineData("ABC-1234")]
    [InlineData("abc1d23")]   // Mercosul, minúsculas
    [InlineData("BRA2E19")]
    [InlineData(" RTS 4F56 ")]
    public void Placa_valida_e_aceita(string placa) => Assert.True(ValidadorPlaca.Valida(placa));

    [Theory]
    [InlineData("AB12345")]
    [InlineData("ABCD123")]
    [InlineData("ABC12D3")]
    [InlineData("ABC123")]
    [InlineData("ABC12345")]
    [InlineData("ÁBC1234")]
    [InlineData("")]
    [InlineData(null)]
    public void Placa_invalida_e_rejeitada(string? placa) => Assert.False(ValidadorPlaca.Valida(placa));

    [Fact]
    public void Normaliza_e_identifica_mercosul()
    {
        Assert.Equal("ABC1D23", ValidadorPlaca.Normalizar("abc-1d23"));
        Assert.True(ValidadorPlaca.Mercosul("ABC1D23"));
        Assert.False(ValidadorPlaca.Mercosul("ABC1234"));
    }
}

public class ValidadorCamposTests
{
    [Theory]
    [InlineData("maria@exemplo.com.br", true)]
    [InlineData("  Maria@Exemplo.COM ", true)]
    [InlineData("maria@exemplo", false)]
    [InlineData("maria exemplo@x.com", false)]
    [InlineData("@exemplo.com", false)]
    [InlineData("", false)]
    public void Email(string email, bool esperado) => Assert.Equal(esperado, ValidadorCampos.EmailValido(email));

    [Theory]
    [InlineData("(11) 98765-4321", true)]   // celular
    [InlineData("1133224455", true)]        // fixo
    [InlineData("11 8765-4321", true)]
    [InlineData("11887654321", false)]      // 11 dígitos sem o 9 inicial
    [InlineData("0133224455", false)]       // DDD começando com 0
    [InlineData("1033224455", false)]       // DDD terminando em 0
    [InlineData("123456789", false)]
    [InlineData("119876543210", false)]
    public void Telefone(string telefone, bool esperado) => Assert.Equal(esperado, ValidadorCampos.TelefoneValido(telefone));

    [Theory]
    [InlineData(0, true, true)]
    [InlineData(0, false, false)]
    [InlineData(10.5, true, true)]
    [InlineData(10.555, true, false)]
    [InlineData(-1, true, false)]
    [InlineData(10000000000, true, false)]
    public void Dinheiro(double valor, bool permiteZero, bool esperado) =>
        Assert.Equal(esperado, ValidadorCampos.DinheiroValido((decimal)valor, permiteZero));

    [Fact]
    public void Dinheiro_nulo_e_invalido() => Assert.False(ValidadorCampos.DinheiroValido(null));

    [Theory]
    [InlineData(null, true)]
    [InlineData(1950, true)]
    [InlineData(2027, true)]   // próximo ano em relação a 2026
    [InlineData(2028, false)]
    [InlineData(1949, false)]
    public void Ano(int? ano, bool esperado) =>
        Assert.Equal(esperado, ValidadorCampos.AnoValido(ano, new DateTime(2026, 11, 26)));

    [Theory]
    [InlineData("senhaforte123", true)]
    [InlineData("curta1", false)]
    [InlineData("semnumerosaqui", false)]
    [InlineData("1234567890", false)]
    public void Senha(string senha, bool esperado) => Assert.Equal(esperado, ValidadorCampos.SenhaForte(senha));

    [Theory]
    [InlineData("oleo-5w30", true)]
    [InlineData("FILT.OLEO_01", true)]
    [InlineData("X", false)]
    [InlineData("-COMECA-COM-HIFEN", false)]
    [InlineData("TEM ESPACO", false)]
    public void Codigo_de_peca(string codigo, bool esperado) => Assert.Equal(esperado, ValidadorCampos.CodigoPecaValido(codigo));

    [Fact]
    public void Texto_com_caractere_de_controle_e_rejeitado()
    {
        Assert.False(ValidadorCampos.TextoValido("Nome\u0000Oculto", 3, 50));
        Assert.True(ValidadorCampos.TextoValido("Linha 1\nLinha 2", 3, 50));
        Assert.False(ValidadorCampos.TextoValido("  ", 1, 50));
    }
}
