using OficinaDigital.Application.Validacao;

namespace OficinaDigital.Tests;

public class ValidadorDocumentoTests
{
    [Theory]
    [InlineData("52998224725")]
    [InlineData("529.982.247-25")]
    [InlineData("111.444.777-35")]
    [InlineData("390.533.447-05")]
    [InlineData(" 123.456.789-09 ")]
    public void Cpf_valido_e_aceito(string cpf) => Assert.True(ValidadorDocumento.CpfValido(cpf));

    [Theory]
    [InlineData("52998224724")]      // 2º dígito errado
    [InlineData("52998224715")]      // 1º dígito errado
    [InlineData("11111111111")]      // dígitos repetidos (passa no cálculo, mas é inválido)
    [InlineData("00000000000")]
    [InlineData("5299822472")]       // 10 dígitos
    [InlineData("529982247250")]     // 12 dígitos
    [InlineData("5299822472A")]      // letra
    [InlineData("５２９９８２２４７２５")] // dígitos de largura total (não ASCII)
    [InlineData("")]
    [InlineData(null)]
    public void Cpf_invalido_e_rejeitado(string? cpf) => Assert.False(ValidadorDocumento.CpfValido(cpf));

    [Theory]
    [InlineData("11222333000181")]
    [InlineData("11.222.333/0001-81")]
    [InlineData("45.781.055/0001-14")]
    [InlineData("12.ABC.345/01DE-35")]   // exemplo oficial do CNPJ alfanumérico (Receita Federal)
    [InlineData("12abc34501de35")]       // normalizado para maiúsculas
    public void Cnpj_valido_e_aceito(string cnpj) => Assert.True(ValidadorDocumento.CnpjValido(cnpj));

    [Theory]
    [InlineData("11222333000182")]
    [InlineData("11222333000191")]
    [InlineData("12ABC34501DE36")]
    [InlineData("12ABC34501DEA5")]       // DV com letra
    [InlineData("11111111111111")]
    [InlineData("AAAAAAAAAAAAAA")]
    [InlineData("1122233300018")]        // 13 caracteres
    [InlineData("12ABC34501DÉ35")]       // letra acentuada
    [InlineData("")]
    [InlineData(null)]
    public void Cnpj_invalido_e_rejeitado(string? cnpj) => Assert.False(ValidadorDocumento.CnpjValido(cnpj));

    [Fact]
    public void Tipo_de_pessoa_define_o_documento_esperado()
    {
        Assert.True(ValidadorDocumento.Valido("F", "52998224725"));
        Assert.False(ValidadorDocumento.Valido("J", "52998224725"));
        Assert.True(ValidadorDocumento.Valido("J", "11222333000181"));
        Assert.False(ValidadorDocumento.Valido("F", "11222333000181"));
        Assert.False(ValidadorDocumento.Valido("X", "52998224725"));
    }

    [Fact]
    public void Normalizar_remove_apenas_pontuacao_usual()
    {
        Assert.Equal("12ABC34501DE35", ValidadorDocumento.Normalizar("12.abc.345/01de-35"));
        Assert.Equal("529982247#25", ValidadorDocumento.Normalizar("529.982.247#25"));
        Assert.Equal(string.Empty, ValidadorDocumento.Normalizar("   "));
    }
}
