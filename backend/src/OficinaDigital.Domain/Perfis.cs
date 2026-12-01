namespace OficinaDigital.Domain;

/// <summary>Perfis de acesso. Espelha o CHECK ck_usuarios_perfil do banco.</summary>
public static class Perfis
{
    public const string Admin = "admin";
    public const string Atendente = "atendente";
    public const string Mecanico = "mecanico";

    /// <summary>Perfis que operam o balcão (cadastros, OS, pagamentos).</summary>
    public const string Balcao = Admin + "," + Atendente;

    /// <summary>Qualquer perfil autenticado.</summary>
    public const string Todos = Admin + "," + Atendente + "," + Mecanico;

    private static readonly HashSet<string> Validos = new(StringComparer.Ordinal) { Admin, Atendente, Mecanico };

    public static bool Valido(string? perfil) => perfil is not null && Validos.Contains(perfil);
}
