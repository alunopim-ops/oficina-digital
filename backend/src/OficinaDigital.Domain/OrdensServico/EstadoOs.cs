using OficinaDigital.Domain.ValueObjects;

namespace OficinaDigital.Domain.OrdensServico;

/// <summary>
/// Padrão State para o status da ordem de serviço. Cada estado é uma classe que
/// sabe para quais estados pode ir, se aceita itens e pagamentos, e quais
/// condições exige de uma OS que entra nele.
/// A máquina de estados é a mesma de fn_transicao_status_valida (02_funcoes_base.sql);
/// um teste compara as duas. O banco continua sendo a palavra final.
/// </summary>
public abstract class EstadoOs
{
    public static readonly EstadoOs Aberta = new EstadoAberta();
    public static readonly EstadoOs EmAndamento = new EstadoEmAndamento();
    public static readonly EstadoOs AguardandoPeca = new EstadoAguardandoPeca();
    public static readonly EstadoOs Concluida = new EstadoConcluida();
    public static readonly EstadoOs Entregue = new EstadoEntregue();
    public static readonly EstadoOs Cancelada = new EstadoCancelada();

    /// <summary>Todos os estados, na ordem do fluxo.</summary>
    public static IReadOnlyList<EstadoOs> Todos { get; } = [Aberta, EmAndamento, AguardandoPeca, Concluida, Entregue, Cancelada];

    /// <summary>Código gravado no banco (ex.: "em_andamento").</summary>
    public abstract string Codigo { get; }

    public abstract string Rotulo { get; }

    /// <summary>Códigos dos estados para os quais esta OS pode ir.</summary>
    protected abstract IReadOnlyList<string> CodigosDestino { get; }

    public IReadOnlyList<EstadoOs> Proximos => CodigosDestino.Select(De).ToList();

    /// <summary>Aceita lançar/remover serviços e peças (espelha fn_os_editavel).</summary>
    public virtual bool AceitaItens => false;

    /// <summary>Aceita registrar pagamento (o trigger valida_pagamento recusa OS cancelada).</summary>
    public virtual bool AceitaPagamento => true;

    public bool Final => CodigosDestino.Count == 0;

    public bool PodeIrPara(EstadoOs destino) => CodigosDestino.Contains(destino.Codigo);

    /// <summary>
    /// Condições que a OS precisa cumprir para entrar neste estado (além da
    /// transição ser permitida). Padrão: nenhuma.
    /// </summary>
    protected internal virtual void ValidarEntrada(OrdemServico os) { }

    /// <exception cref="RegraDeNegocioException">Código desconhecido.</exception>
    public static EstadoOs De(string? codigo) =>
        TentarObter(codigo, out var estado)
            ? estado!
            : throw new RegraDeNegocioException($"Status inválido: {(string.IsNullOrEmpty(codigo) ? "(vazio)" : codigo)}", "status");

    public static bool TentarObter(string? codigo, out EstadoOs? estado)
    {
        estado = Todos.FirstOrDefault(e => e.Codigo == codigo);
        return estado is not null;
    }

    public override string ToString() => Codigo;
}

public sealed class EstadoAberta : EstadoOs
{
    internal EstadoAberta() { }
    public override string Codigo => StatusOs.Aberta;
    public override string Rotulo => "Aberta";
    protected override IReadOnlyList<string> CodigosDestino { get; } = [StatusOs.EmAndamento, StatusOs.Cancelada];
    public override bool AceitaItens => true;
}

public sealed class EstadoEmAndamento : EstadoOs
{
    internal EstadoEmAndamento() { }
    public override string Codigo => StatusOs.EmAndamento;
    public override string Rotulo => "Em andamento";
    protected override IReadOnlyList<string> CodigosDestino { get; } = [StatusOs.AguardandoPeca, StatusOs.Concluida, StatusOs.Cancelada];
    public override bool AceitaItens => true;
}

public sealed class EstadoAguardandoPeca : EstadoOs
{
    internal EstadoAguardandoPeca() { }
    public override string Codigo => StatusOs.AguardandoPeca;
    public override string Rotulo => "Aguardando peça";
    protected override IReadOnlyList<string> CodigosDestino { get; } = [StatusOs.EmAndamento, StatusOs.Cancelada];
    public override bool AceitaItens => true;
}

public sealed class EstadoConcluida : EstadoOs
{
    internal EstadoConcluida() { }
    public override string Codigo => StatusOs.Concluida;
    public override string Rotulo => "Concluída";
    // Pode voltar para "em andamento" (retrabalho) ou ser entregue.
    protected override IReadOnlyList<string> CodigosDestino { get; } = [StatusOs.Entregue, StatusOs.EmAndamento];
}

public sealed class EstadoEntregue : EstadoOs
{
    internal EstadoEntregue() { }
    public override string Codigo => StatusOs.Entregue;
    public override string Rotulo => "Entregue";
    protected override IReadOnlyList<string> CodigosDestino { get; } = [];

    /// <summary>Entrega exige a OS quitada (como sp_atualizar_status_os).</summary>
    protected internal override void ValidarEntrada(OrdemServico os)
    {
        if (os.Saldo > Dinheiro.Zero)
            throw new RegraDeNegocioException($"A OS {os.Id} só pode ser entregue após a quitação (saldo: {os.Saldo})");
    }
}

public sealed class EstadoCancelada : EstadoOs
{
    internal EstadoCancelada() { }
    public override string Codigo => StatusOs.Cancelada;
    public override string Rotulo => "Cancelada";
    protected override IReadOnlyList<string> CodigosDestino { get; } = [];
    public override bool AceitaPagamento => false;

    /// <summary>OS com pagamento não pode ser cancelada (como sp_atualizar_status_os).</summary>
    protected internal override void ValidarEntrada(OrdemServico os)
    {
        if (os.ValorPago > Dinheiro.Zero)
            throw new RegraDeNegocioException($"A OS {os.Id} possui pagamentos ({os.ValorPago}) e não pode ser cancelada");
    }
}
