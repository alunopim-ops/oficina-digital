namespace OficinaDigital.Domain.Ponto;

/// <summary>
/// Jornada padrão (entrada, saída e volta do almoço, saída) com tolerância por
/// marcação. Mesmas regras de ck_jornada_ordem e ck_jornada_tolerancia.
/// </summary>
public sealed class JornadaTrabalho
{
    public const int ToleranciaMaxima = 30;

    private JornadaTrabalho(TimeOnly entrada, TimeOnly saidaAlmoco, TimeOnly voltaAlmoco, TimeOnly saida, int toleranciaMinutos)
    {
        Entrada = entrada;
        SaidaAlmoco = saidaAlmoco;
        VoltaAlmoco = voltaAlmoco;
        Saida = saida;
        ToleranciaMinutos = toleranciaMinutos;
    }

    public TimeOnly Entrada { get; }
    public TimeOnly SaidaAlmoco { get; }
    public TimeOnly VoltaAlmoco { get; }
    public TimeOnly Saida { get; }
    public int ToleranciaMinutos { get; }

    public TimeSpan Almoco => VoltaAlmoco.ToTimeSpan() - SaidaAlmoco.ToTimeSpan();
    public TimeSpan CargaDiaria => (SaidaAlmoco.ToTimeSpan() - Entrada.ToTimeSpan()) + (Saida.ToTimeSpan() - VoltaAlmoco.ToTimeSpan());

    /// <exception cref="RegraDeNegocioException">Horários fora de ordem ou tolerância fora de 0 a 30 min.</exception>
    public static JornadaTrabalho Criar(TimeOnly entrada, TimeOnly saidaAlmoco, TimeOnly voltaAlmoco, TimeOnly saida, int toleranciaMinutos = 5)
    {
        if (!(entrada < saidaAlmoco && saidaAlmoco < voltaAlmoco && voltaAlmoco < saida))
            throw new RegraDeNegocioException("Os horários precisam estar em ordem: entrada, saída para almoço, volta e saída.", "corpo");
        if (toleranciaMinutos is < 0 or > ToleranciaMaxima)
            throw new RegraDeNegocioException($"Tolerância de 0 a {ToleranciaMaxima} minutos.", "tolerancia_minutos");
        return new JornadaTrabalho(entrada, saidaAlmoco, voltaAlmoco, saida, toleranciaMinutos);
    }

    /// <summary>Jornada padrão da oficina: 08:00–11:30 e 12:30–17:00 (8 h, almoço de 1 h).</summary>
    public static JornadaTrabalho Padrao() => Criar(new(8, 0), new(11, 30), new(12, 30), new(17, 0));

    public TimeOnly HorarioPrevisto(string tipo) => tipo switch
    {
        TiposMarcacao.Entrada => Entrada,
        TiposMarcacao.SaidaAlmoco => SaidaAlmoco,
        TiposMarcacao.VoltaAlmoco => VoltaAlmoco,
        TiposMarcacao.Saida => Saida,
        _ => throw new RegraDeNegocioException("Tipo de marcação inválido.", "tipo"),
    };
}
