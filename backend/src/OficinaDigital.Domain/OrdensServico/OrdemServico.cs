using OficinaDigital.Domain.Pagamentos;
using OficinaDigital.Domain.ValueObjects;

namespace OficinaDigital.Domain.OrdensServico;

/// <summary>
/// Ordem de serviço com estado encapsulado. Valida cedo as mesmas regras que o
/// banco aplica em sp_atualizar_status_os, valida_pagamento, ck_os_desconto e
/// fn_os_total_cobre_pagamentos, para a API responder com uma mensagem clara
/// antes de chamar a procedure. O banco continua sendo a palavra final
/// (concorrência, travas de linha).
/// </summary>
public sealed class OrdemServico
{
    private OrdemServico(long id, EstadoOs estado, Dinheiro valorServicos, Dinheiro valorPecas,
        Dinheiro desconto, Dinheiro valorPago, long? mecanicoId)
    {
        Id = id;
        Estado = estado;
        ValorServicos = valorServicos;
        ValorPecas = valorPecas;
        Desconto = desconto;
        ValorPago = valorPago;
        MecanicoId = mecanicoId;
    }

    public long Id { get; }
    public EstadoOs Estado { get; private set; }
    public string Status => Estado.Codigo;
    public Dinheiro ValorServicos { get; }
    public Dinheiro ValorPecas { get; }
    public Dinheiro Desconto { get; private set; }
    public Dinheiro ValorPago { get; private set; }
    public long? MecanicoId { get; private set; }

    /// <summary>Serviços + peças − desconto (coluna gerada valor_total no banco).</summary>
    public Dinheiro ValorTotal => Dinheiro.De(ValorServicos.Valor + ValorPecas.Valor - Desconto.Valor);

    public Dinheiro Saldo => Dinheiro.De(Math.Max(0m, ValorTotal.Valor - ValorPago.Valor));

    /// <summary>OS recém-aberta (sempre "aberta" e zerada, como fn_os_preparar_insercao).</summary>
    public static OrdemServico Abrir(long id, long? mecanicoId = null) =>
        new(id, EstadoOs.Aberta, Dinheiro.Zero, Dinheiro.Zero, Dinheiro.Zero, Dinheiro.Zero, mecanicoId);

    /// <summary>Reconstrói a OS a partir do que está gravado no banco.</summary>
    public static OrdemServico Reconstituir(long id, string status, decimal valorServicos, decimal valorPecas,
        decimal desconto, decimal valorPago, long? mecanicoId) =>
        new(id, EstadoOs.De(status), Dinheiro.De(valorServicos), Dinheiro.De(valorPecas),
            Dinheiro.De(desconto), Dinheiro.De(valorPago), mecanicoId);

    /// <summary>Muda o status respeitando a máquina de estados e as condições do destino.</summary>
    /// <exception cref="RegraDeNegocioException">Transição inválida, cancelamento com pagamento ou entrega sem quitação.</exception>
    public void AlterarStatus(EstadoOs novo)
    {
        if (!Estado.PodeIrPara(novo))
            throw new RegraDeNegocioException($"Transição de status inválida: {Estado.Codigo} -> {novo.Codigo}");
        novo.ValidarEntrada(this);
        Estado = novo;
    }

    public void AlterarStatus(string novo) => AlterarStatus(EstadoOs.De(novo));

    /// <summary>Aplica desconto: não passa do valor da OS e não deixa o total abaixo do já pago.</summary>
    public void AplicarDesconto(decimal valor)
    {
        if (!Dinheiro.TentarCriar(valor, out var desconto))
            throw new RegraDeNegocioException("Desconto inválido.", "desconto");
        if (desconto.Valor > ValorServicos.Valor + ValorPecas.Valor)
            throw new RegraDeNegocioException("O desconto não pode ser maior que o valor da OS.", "desconto");

        var novoTotal = ValorServicos.Valor + ValorPecas.Valor - desconto.Valor;
        if (desconto > Desconto && novoTotal < ValorPago.Valor)
            throw new RegraDeNegocioException(
                $"O total da OS {Id} ({Formato.Moeda(novoTotal)}) ficaria menor que o valor já pago ({ValorPago})", "desconto");
        Desconto = desconto;
    }

    /// <summary>Registra pagamento (forma validada pela própria estratégia) sem ultrapassar o saldo.</summary>
    public void RegistrarPagamento(decimal valor, FormaPagamento forma, int parcelas = 1)
    {
        forma.Validar(valor, parcelas);
        if (!Estado.AceitaPagamento)
            throw new RegraDeNegocioException($"Não é possível registrar pagamento na OS {Id} porque ela está cancelada");
        var pagamento = Dinheiro.De(valor, "valor");
        if (pagamento > Saldo)
            throw new RegraDeNegocioException($"O pagamento de {pagamento} ultrapassa o saldo da OS {Id} ({Saldo})", "valor");
        ValorPago += pagamento;
    }

    /// <summary>Pode ser entregue agora: está concluída e quitada.</summary>
    public bool PodeSerEntregue() => Estado.PodeIrPara(EstadoOs.Entregue) && Saldo.EhZero;

    /// <exception cref="RegraDeNegocioException">Status que não aceita itens.</exception>
    public void GarantirQueAceitaItens()
    {
        if (!Estado.AceitaItens)
            throw new RegraDeNegocioException($"A OS {Id} está com status \"{Estado.Codigo}\" e não aceita alteração de itens");
    }

    /// <summary>Define o responsável técnico (o banco confere se é um mecânico ativo).</summary>
    public void AtribuirMecanico(long? mecanicoId)
    {
        if (mecanicoId is <= 0) throw new RegraDeNegocioException("Mecânico inválido.", "mecanico_id");
        MecanicoId = mecanicoId;
    }
}
