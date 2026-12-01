namespace OficinaDigital.Domain.Ponto;

public enum SituacaoMarcacao
{
    NoHorario,
    Atrasado,
    Antecipado,
}

/// <summary>
/// Uma marcação de ponto com o horário previsto e a tolerância da época
/// (gravados junto, como em marcacoes_ponto). O cálculo é o mesmo de
/// vw_ponto_marcacoes: diferença em minutos truncada; entrada e volta do almoço
/// além da tolerância = atraso; saídas antes da tolerância = antecipada.
/// </summary>
public sealed class MarcacaoPonto
{
    private MarcacaoPonto(string tipo, TimeOnly hora, TimeOnly previsto, int toleranciaMinutos)
    {
        Tipo = tipo;
        Hora = hora;
        Previsto = previsto;
        ToleranciaMinutos = toleranciaMinutos;
    }

    public string Tipo { get; }
    public TimeOnly Hora { get; }
    public TimeOnly Previsto { get; }
    public int ToleranciaMinutos { get; }

    /// <summary>Nova marcação: previsto e tolerância vêm da jornada vigente.</summary>
    public static MarcacaoPonto Registrar(string tipo, TimeOnly hora, JornadaTrabalho jornada) =>
        new(Validar(tipo), hora, jornada.HorarioPrevisto(tipo), jornada.ToleranciaMinutos);

    /// <summary>Marcação já gravada, com o previsto e a tolerância da época.</summary>
    public static MarcacaoPonto Reconstituir(string tipo, TimeOnly hora, TimeOnly previsto, int toleranciaMinutos) =>
        new(Validar(tipo), hora, previsto, toleranciaMinutos);

    /// <summary>Minutos em relação ao previsto (positivo = depois), truncados como no SQL.</summary>
    public int DiferencaMinutos => (int)Math.Truncate((Hora.ToTimeSpan() - Previsto.ToTimeSpan()).TotalMinutes);

    public SituacaoMarcacao Situacao => Tipo switch
    {
        TiposMarcacao.Entrada or TiposMarcacao.VoltaAlmoco when DiferencaMinutos > ToleranciaMinutos => SituacaoMarcacao.Atrasado,
        TiposMarcacao.SaidaAlmoco or TiposMarcacao.Saida when DiferencaMinutos < -ToleranciaMinutos => SituacaoMarcacao.Antecipado,
        _ => SituacaoMarcacao.NoHorario,
    };

    /// <summary>Minutos de atraso (0 quando não houve atraso além da tolerância).</summary>
    public int MinutosAtraso => Situacao == SituacaoMarcacao.Atrasado ? DiferencaMinutos : 0;

    private static string Validar(string tipo) =>
        TiposMarcacao.Valido(tipo) ? tipo : throw new RegraDeNegocioException("Tipo de marcação inválido.", "tipo");
}
