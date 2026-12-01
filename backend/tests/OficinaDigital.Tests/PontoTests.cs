using System.Text.RegularExpressions;
using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Validacao;
using OficinaDigital.Domain;

namespace OficinaDigital.Tests;

public class PontoTests
{
    private static readonly DateOnly Hoje = new(2026, 11, 28);

    [Theory]
    [InlineData("entrada", null, true)]
    [InlineData(" SAIDA_ALMOCO ", "painel", true)]
    [InlineData("saida", "app", true)]
    [InlineData("cafe", null, false)]
    [InlineData(null, null, false)]
    [InlineData("entrada", "ajuste", false)]   // ajuste é só do admin, por outra rota
    public void Registro_de_ponto(string? tipo, string? origem, bool esperado) =>
        Assert.Equal(esperado, ValidadorRequisicoes.RegistroPonto(new RegistroPontoRequisicao(tipo, origem, "1234")).Ok);

    [Fact]
    public void Registro_normaliza_tipo_e_usa_app_como_origem_padrao()
    {
        var r = ValidadorRequisicoes.RegistroPonto(new RegistroPontoRequisicao(" Entrada ", null, " 1234 "));
        Assert.Equal("entrada", r.Valor!.Tipo);
        Assert.Equal("app", r.Valor.Origem);
        Assert.Equal("1234", r.Valor.Pin);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("123")]
    [InlineData("1234567")]
    [InlineData("12a4")]
    [InlineData("１２３４")]   // dígitos de largura total
    public void Registro_de_ponto_exige_pin(string? pin) =>
        Assert.Contains("pin", ValidadorRequisicoes.RegistroPonto(new RegistroPontoRequisicao("entrada", "app", pin)).Erros.Keys);

    [Theory]
    [InlineData("1234", true)]
    [InlineData("908172", true)]
    [InlineData("0000", false)]
    [InlineData("111111", false)]
    [InlineData("123", false)]
    [InlineData("1234567", false)]
    [InlineData("12 34", false)]
    public void Formato_do_pin_no_cadastro(string pin, bool esperado) =>
        Assert.Equal(esperado, ValidadorCampos.PinValido(pin));

    [Fact]
    public void Cadastro_de_funcionario_valida_o_pin_quando_informado()
    {
        var semPin = ValidadorRequisicoes.Usuario(new UsuarioRequisicao("João Mecânico", "joao@oficina.local", "mecanico", "senhaforte2026", true), criacao: true);
        Assert.True(semPin.Ok);
        Assert.Null(semPin.Valor!.Pin);
        var pinFraco = ValidadorRequisicoes.Usuario(new UsuarioRequisicao("João Mecânico", "joao@oficina.local", "mecanico", "senhaforte2026", true, "0000"), criacao: true);
        Assert.Contains("pin", pinFraco.Erros.Keys);
        var comPin = ValidadorRequisicoes.Usuario(new UsuarioRequisicao("João Mecânico", "joao@oficina.local", "mecanico", null, true, " 4821 "), criacao: false);
        Assert.Equal("4821", comPin.Valor!.Pin);
    }

    /// <summary>Os hashes do PIN de demonstração (gerados com Node.js) conferem com "1234" no C#.</summary>
    [Fact]
    public void Hashes_do_pin_de_demonstracao_conferem()
    {
        var sql = File.ReadAllText(Repositorio.Arquivo("db", "init", "10_pin_ponto.sql"));
        var hashes = Regex.Matches(sql, @"'(PBKDF2-SHA256\$[^']+)'").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(3, hashes.Count);
        var hasher = new Infrastructure.Seguranca.HashSenhaPbkdf2();
        Assert.All(hashes, h => Assert.True(hasher.Verificar("1234", h)));
        Assert.All(hashes, h => Assert.False(hasher.Verificar("4321", h)));
    }

    [Theory]
    [InlineData("08:00", true)]
    [InlineData("8:00", false)]
    [InlineData("08:00:30", true)]
    [InlineData("24:00", false)]
    [InlineData("13h30", false)]
    [InlineData("", false)]
    public void Leitura_de_hora(string texto, bool esperado) =>
        Assert.Equal(esperado, ValidadorRequisicoes.TentarLerHora(texto, out _));

    [Fact]
    public void Ajuste_valido()
    {
        var r = ValidadorRequisicoes.AjusteDePonto(new AjustePontoRequisicao(3, Hoje.AddDays(-1), "entrada", "08:17", "Esqueceu de bater"), Hoje);
        Assert.True(r.Ok);
        Assert.Equal(new TimeOnly(8, 17), r.Valor!.Hora);
    }

    [Fact]
    public void Ajuste_invalido_aponta_cada_campo()
    {
        var r = ValidadorRequisicoes.AjusteDePonto(new AjustePontoRequisicao(null, Hoje.AddDays(1), "cafe", "8h", "ok"), Hoje);
        Assert.False(r.Ok);
        foreach (var campo in new[] { "usuario_id", "data", "tipo", "hora", "justificativa" })
            Assert.Contains(campo, r.Erros.Keys);
    }

    [Fact]
    public void Ajuste_com_mais_de_um_ano_e_rejeitado() =>
        Assert.Contains("data", ValidadorRequisicoes.AjusteDePonto(
            new AjustePontoRequisicao(3, Hoje.AddDays(-400), "entrada", "08:00", "Muito antigo"), Hoje).Erros.Keys);

    [Fact]
    public void Jornada_pedida_pelo_cliente_e_valida()
    {
        var r = ValidadorRequisicoes.JornadaDeTrabalho(new JornadaRequisicao("08:00", "11:30", "13:30", "17:00", 5));
        Assert.True(r.Ok);
        Assert.Equal(new TimeOnly(13, 30), r.Valor!.VoltaAlmoco);
    }

    [Fact]
    public void Jornada_fora_de_ordem_e_rejeitada()
    {
        var r = ValidadorRequisicoes.JornadaDeTrabalho(new JornadaRequisicao("08:00", "13:30", "12:30", "17:00", 5));
        Assert.Contains("corpo", r.Erros.Keys);
        Assert.Contains("tolerancia_minutos",
            ValidadorRequisicoes.JornadaDeTrabalho(new JornadaRequisicao("08:00", "11:30", "13:30", "17:00", 45)).Erros.Keys);
    }

    /// <summary>A ordem das marcações no C# precisa ser a mesma de fn_ordem_tipo_ponto.</summary>
    [Fact]
    public void Ordem_das_marcacoes_igual_a_do_banco()
    {
        var sql = File.ReadAllText(Repositorio.Arquivo("db", "init", "09_ponto.sql"));
        var corpo = Regex.Match(sql, @"FUNCTION fn_ordem_tipo_ponto.*?\$\$(.*?)\$\$", RegexOptions.Singleline).Groups[1].Value;
        var doBanco = Regex.Matches(corpo, @"WHEN '(\w+)' THEN (\d)")
            .OrderBy(m => int.Parse(m.Groups[2].Value)).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(TiposMarcacao.Ordem, doBanco);
    }
}
