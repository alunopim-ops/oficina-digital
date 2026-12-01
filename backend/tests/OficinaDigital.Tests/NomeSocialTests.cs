using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Validacao;

namespace OficinaDigital.Tests;

public class NomeSocialTests
{
    private static ClienteRequisicao Cliente(string? nomeSocial) =>
        new("Nome Civil Completo", "F", "529.982.247-25", null, null, null, null, nomeSocial);

    private static UsuarioRequisicao Usuario(string? nomeSocial) =>
        new("Nome Civil Completo", "pessoa@oficina.local", "mecanico", null, true, null, nomeSocial);

    [Fact]
    public void E_opcional_e_vazio_vira_nulo()
    {
        Assert.Null(ValidadorRequisicoes.Cliente(Cliente(null)).Valor!.NomeSocial);
        Assert.Null(ValidadorRequisicoes.Cliente(Cliente("   ")).Valor!.NomeSocial);
        Assert.Null(ValidadorRequisicoes.Usuario(Usuario(""), criacao: false).Valor!.NomeSocial);
    }

    [Fact]
    public void E_normalizado_sem_espacos_nas_pontas()
    {
        Assert.Equal("Alex Souza", ValidadorRequisicoes.Cliente(Cliente("  Alex Souza ")).Valor!.NomeSocial);
        Assert.Equal("Sam", ValidadorRequisicoes.Usuario(Usuario(" Sam "), criacao: false).Valor!.NomeSocial);
    }

    [Theory]
    [InlineData("A")]                      // menos de 2 caracteres
    [InlineData("Nome\u0000Oculto")]       // caractere de controle
    public void Valores_invalidos(string nomeSocial)
    {
        Assert.Contains("nome_social", ValidadorRequisicoes.Cliente(Cliente(nomeSocial)).Erros.Keys);
        Assert.Contains("nome_social", ValidadorRequisicoes.Usuario(Usuario(nomeSocial), criacao: false).Erros.Keys);
    }

    [Fact]
    public void Limite_de_120_caracteres()
    {
        Assert.True(ValidadorRequisicoes.Cliente(Cliente(new string('a', 120))).Ok);
        var r = ValidadorRequisicoes.Cliente(Cliente(new string('a', 121)));
        Assert.Equal("O nome social deve ter entre 2 e 120 caracteres.", Assert.Single(r.Erros["nome_social"]));
    }

    [Fact]
    public void Nome_civil_continua_obrigatorio() =>
        Assert.Contains("nome", ValidadorRequisicoes.Cliente(Cliente("Alex") with { Nome = null }).Erros.Keys);
}
