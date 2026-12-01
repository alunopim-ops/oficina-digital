using System.Text.RegularExpressions;
using OficinaDigital.Domain;
using OficinaDigital.Domain.OrdensServico;
using OficinaDigital.Domain.Pagamentos;

namespace OficinaDigital.Tests.Dominio;

/// <summary>Padrão State: um teste por estado + comparação com o SQL.</summary>
public class EstadoOsTests
{
    [Fact]
    public void Aberta() => Conferir(EstadoOs.Aberta, "aberta", ["em_andamento", "cancelada"], aceitaItens: true, aceitaPagamento: true);

    [Fact]
    public void EmAndamento() => Conferir(EstadoOs.EmAndamento, "em_andamento", ["aguardando_peca", "concluida", "cancelada"], true, true);

    [Fact]
    public void AguardandoPeca() => Conferir(EstadoOs.AguardandoPeca, "aguardando_peca", ["em_andamento", "cancelada"], true, true);

    [Fact]
    public void Concluida() => Conferir(EstadoOs.Concluida, "concluida", ["entregue", "em_andamento"], false, true);

    [Fact]
    public void Entregue() => Conferir(EstadoOs.Entregue, "entregue", [], false, true);

    [Fact]
    public void Cancelada() => Conferir(EstadoOs.Cancelada, "cancelada", [], false, aceitaPagamento: false);

    private static void Conferir(EstadoOs estado, string codigo, string[] destinos, bool aceitaItens, bool aceitaPagamento)
    {
        Assert.Equal(codigo, estado.Codigo);
        Assert.Equal(destinos, estado.Proximos.Select(e => e.Codigo));
        Assert.Equal(aceitaItens, estado.AceitaItens);
        Assert.Equal(aceitaPagamento, estado.AceitaPagamento);
        Assert.Equal(destinos.Length == 0, estado.Final);
        Assert.Same(estado, EstadoOs.De(codigo));
        Assert.Equal(aceitaItens, StatusOs.Editavel(codigo)); // a fachada estática delega ao State
    }

    [Fact]
    public void Status_desconhecido_lanca() =>
        Assert.Equal("Status inválido: voando", Assert.Throws<RegraDeNegocioException>(() => EstadoOs.De("voando")).Message);

    /// <summary>Uma classe por estado: o tipo concreto de cada um é diferente e selado.</summary>
    [Fact]
    public void Uma_classe_por_estado()
    {
        var tipos = EstadoOs.Todos.Select(e => e.GetType()).ToList();
        Assert.Equal(6, tipos.Distinct().Count());
        Assert.All(tipos, t => Assert.True(t.IsSealed && t.IsSubclassOf(typeof(EstadoOs))));
    }

    /// <summary>As classes de estado formam a mesma máquina de fn_transicao_status_valida.</summary>
    [Fact]
    public void Maquina_de_estados_igual_a_do_banco()
    {
        var sql = File.ReadAllText(Repositorio.Arquivo("db", "init", "02_funcoes_base.sql"));
        var doBanco = new HashSet<(string, string)>();
        foreach (Match m in Regex.Matches(sql, @"WHEN '(\w+)'\s+THEN p_para IN \(([^)]*)\)"))
            foreach (Match d in Regex.Matches(m.Groups[2].Value, @"'(\w+)'"))
                doBanco.Add((m.Groups[1].Value, d.Groups[1].Value));

        var doState = EstadoOs.Todos.SelectMany(de => de.Proximos.Select(para => (de.Codigo, para.Codigo))).ToHashSet();
        Assert.Equal(doBanco.OrderBy(x => x), doState.OrderBy(x => x));
    }
}

public class OrdemServicoTests
{
    private static OrdemServico Os(string status, decimal servicos = 150m, decimal pecas = 50m, decimal desconto = 0m, decimal pago = 0m) =>
        OrdemServico.Reconstituir(7, status, servicos, pecas, desconto, pago, mecanicoId: 3);

    [Fact]
    public void Abrir_nasce_aberta_e_zerada()
    {
        var os = OrdemServico.Abrir(1);
        Assert.Equal("aberta", os.Status);
        Assert.True(os.ValorTotal.EhZero);
    }

    [Fact]
    public void Totais_e_saldo()
    {
        var os = Os("em_andamento", desconto: 20m, pago: 30m);
        Assert.Equal(180m, os.ValorTotal.Valor);
        Assert.Equal(150m, os.Saldo.Valor);
    }

    [Fact]
    public void Transicao_valida_muda_o_estado()
    {
        var os = Os("aberta");
        os.AlterarStatus("em_andamento");
        Assert.Same(EstadoOs.EmAndamento, os.Estado);
    }

    [Fact]
    public void Transicao_invalida_tem_a_mesma_mensagem_do_banco()
    {
        var e = Assert.Throws<RegraDeNegocioException>(() => Os("aberta").AlterarStatus("concluida"));
        Assert.Equal("Transição de status inválida: aberta -> concluida", e.Message);
    }

    [Fact]
    public void Os_com_pagamento_nao_pode_ser_cancelada()
    {
        var os = Os("em_andamento", pago: 10m);
        var e = Assert.Throws<RegraDeNegocioException>(() => os.AlterarStatus("cancelada"));
        Assert.Contains("possui pagamentos (R$ 10,00)", e.Message);
        Assert.Equal("em_andamento", os.Status); // estado não muda quando a regra recusa
    }

    [Fact]
    public void Entrega_exige_quitacao()
    {
        var os = Os("concluida", pago: 100m);
        Assert.False(os.PodeSerEntregue());
        Assert.Contains("após a quitação (saldo: R$ 100,00)", Assert.Throws<RegraDeNegocioException>(() => os.AlterarStatus("entregue")).Message);

        os.RegistrarPagamento(100m, FormaPagamento.Pix);
        Assert.True(os.PodeSerEntregue());
        os.AlterarStatus("entregue");
        Assert.True(os.Estado.Final);
    }

    [Fact]
    public void Pagamento_nao_ultrapassa_o_saldo()
    {
        var os = Os("em_andamento", pago: 150m);
        var e = Assert.Throws<RegraDeNegocioException>(() => os.RegistrarPagamento(50.01m, FormaPagamento.Dinheiro));
        Assert.Equal("O pagamento de R$ 50,01 ultrapassa o saldo da OS 7 (R$ 50,00)", e.Message);
        os.RegistrarPagamento(50m, FormaPagamento.Dinheiro);
        Assert.True(os.Saldo.EhZero);
    }

    [Fact]
    public void Os_cancelada_nao_aceita_pagamento() =>
        Assert.Contains("está cancelada", Assert.Throws<RegraDeNegocioException>(
            () => Os("cancelada").RegistrarPagamento(10m, FormaPagamento.Pix)).Message);

    [Fact]
    public void Pagamento_usa_a_estrategia_da_forma() =>
        Assert.Equal("Parcelamento só no cartão de crédito.", Assert.Throws<RegraDeNegocioException>(
            () => Os("aberta").RegistrarPagamento(10m, FormaPagamento.Pix, 3)).Message);

    [Fact]
    public void Desconto_maior_que_o_valor_tem_a_mensagem_do_check()
    {
        var e = Assert.Throws<RegraDeNegocioException>(() => Os("aberta").AplicarDesconto(500m));
        Assert.Equal("O desconto não pode ser maior que o valor da OS.", e.Message);
    }

    [Fact]
    public void Desconto_nao_deixa_o_total_abaixo_do_pago()
    {
        var os = Os("em_andamento", pago: 190m);
        Assert.Contains("ficaria menor que o valor já pago", Assert.Throws<RegraDeNegocioException>(() => os.AplicarDesconto(20m)).Message);
        os.AplicarDesconto(10m);
        Assert.Equal(190m, os.ValorTotal.Valor);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1.234)]
    public void Desconto_invalido(double valor) =>
        Assert.Equal("desconto", Assert.Throws<RegraDeNegocioException>(() => Os("aberta").AplicarDesconto((decimal)valor)).Campo);

    [Theory]
    [InlineData("aberta", true)]
    [InlineData("aguardando_peca", true)]
    [InlineData("concluida", false)]
    [InlineData("entregue", false)]
    public void Itens_so_em_os_editavel(string status, bool aceita)
    {
        var os = Os(status);
        if (aceita) os.GarantirQueAceitaItens();
        else Assert.Throws<RegraDeNegocioException>(os.GarantirQueAceitaItens);
    }

    [Fact]
    public void Sem_setters_publicos()
    {
        var setters = typeof(OrdemServico).GetProperties().Where(p => p.SetMethod?.IsPublic == true);
        Assert.Empty(setters);
        Assert.Empty(typeof(OrdemServico).GetConstructors()); // só métodos de fábrica
    }
}
