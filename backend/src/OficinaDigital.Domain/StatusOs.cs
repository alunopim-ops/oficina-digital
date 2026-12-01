using OficinaDigital.Domain.OrdensServico;

namespace OficinaDigital.Domain;

/// <summary>
/// Códigos de status da OS e atalhos de consulta. As regras de transição moram nas
/// classes de estado (padrão State, <see cref="EstadoOs"/>); esta classe só
/// delega, para que o resto do código continue usando constantes simples.
/// </summary>
public static class StatusOs
{
    public const string Aberta = "aberta";
    public const string EmAndamento = "em_andamento";
    public const string AguardandoPeca = "aguardando_peca";
    public const string Concluida = "concluida";
    public const string Entregue = "entregue";
    public const string Cancelada = "cancelada";

    public static IReadOnlyList<string> Todos => EstadoOs.Todos.Select(e => e.Codigo).ToList();

    /// <summary>Status que o mecânico pode definir pelo app (os demais são do balcão).</summary>
    public static readonly IReadOnlySet<string> PermitidosAoMecanico =
        new HashSet<string>(StringComparer.Ordinal) { EmAndamento, AguardandoPeca, Concluida };

    public static bool Valido(string? status) => EstadoOs.TentarObter(status, out _);

    public static bool TransicaoValida(string? de, string? para) =>
        EstadoOs.TentarObter(de, out var origem) && EstadoOs.TentarObter(para, out var destino) && origem!.PodeIrPara(destino!);

    public static IReadOnlyList<string> Proximos(string status) =>
        EstadoOs.TentarObter(status, out var estado) ? estado!.Proximos.Select(e => e.Codigo).ToList() : [];

    /// <summary>Status em que a OS aceita alteração de itens (espelha fn_os_editavel).</summary>
    public static bool Editavel(string? status) => EstadoOs.TentarObter(status, out var estado) && estado!.AceitaItens;
}
