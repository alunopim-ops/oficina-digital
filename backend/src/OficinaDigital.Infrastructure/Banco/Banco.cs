using Npgsql;

namespace OficinaDigital.Infrastructure.Banco;

/// <summary>
/// Acesso ao PostgreSQL. Toda operação roda numa transação que começa com
/// set_config('app.usuario', ..., true): o valor vale só para essa transação
/// (não vaza para outra requisição que reutilize a conexão do pool) e é lido
/// pelo trigger de auditoria.
/// Todos os valores vão como parâmetros (@nome); nenhum dado é concatenado no SQL.
/// </summary>
public sealed class BancoDados(NpgsqlDataSource fonte)
{
    public NpgsqlDataSource Fonte => fonte;

    public async Task<T> TransacaoAsync<T>(
        string usuarioApp, Func<NpgsqlConnection, NpgsqlTransaction, Task<T>> acao, CancellationToken ct)
    {
        await using var conexao = await fonte.OpenConnectionAsync(ct);
        await using var transacao = await conexao.BeginTransactionAsync(ct);

        await using (var cmd = Comando(conexao, transacao, "SELECT set_config('app.usuario', @usuario, true)",
                         ("usuario", usuarioApp)))
        {
            await cmd.ExecuteNonQueryAsync(ct);
        }

        var resultado = await acao(conexao, transacao);
        await transacao.CommitAsync(ct);
        return resultado;
    }

    /// <summary>Executa uma consulta que devolve um único valor JSON (texto). Retorna null se não houver linha/valor.</summary>
    public Task<string?> JsonAsync(string usuarioApp, string sql, CancellationToken ct, params (string Nome, object? Valor)[] parametros) =>
        TransacaoAsync(usuarioApp, async (c, t) =>
        {
            await using var cmd = Comando(c, t, sql, parametros);
            var valor = await cmd.ExecuteScalarAsync(ct);
            return valor is null or DBNull ? null : (string)valor;
        }, ct);

    public Task<T?> EscalarAsync<T>(string usuarioApp, string sql, CancellationToken ct, params (string Nome, object? Valor)[] parametros) =>
        TransacaoAsync(usuarioApp, async (c, t) =>
        {
            await using var cmd = Comando(c, t, sql, parametros);
            var valor = await cmd.ExecuteScalarAsync(ct);
            return valor is null or DBNull ? default : (T)valor;
        }, ct);

    public Task<int> ExecutarAsync(string usuarioApp, string sql, CancellationToken ct, params (string Nome, object? Valor)[] parametros) =>
        TransacaoAsync(usuarioApp, async (c, t) =>
        {
            await using var cmd = Comando(c, t, sql, parametros);
            return await cmd.ExecuteNonQueryAsync(ct);
        }, ct);

    public static NpgsqlCommand Comando(NpgsqlConnection conexao, NpgsqlTransaction? transacao, string sql,
        params (string Nome, object? Valor)[] parametros)
    {
        var cmd = new NpgsqlCommand(sql, conexao, transacao);
        foreach (var (nome, valor) in parametros)
            cmd.Parameters.AddWithValue(nome, valor ?? DBNull.Value);
        return cmd;
    }
}

/// <summary>Trechos de SQL reutilizados.</summary>
public static class Sql
{
    /// <summary>
    /// Envolve uma consulta paginada e devolve {"total": n, "itens": [...]}.
    /// A consulta interna deve expor as colunas total_geral (count(*) OVER ()) e
    /// ordem_linha (row_number() OVER (ORDER BY ...)) e usar @limite/@deslocamento.
    /// </summary>
    public static string Paginado(string consulta) => $"""
        SELECT json_build_object(
                   'total', coalesce(max(t.total_geral), 0),
                   'itens', coalesce(jsonb_agg(to_jsonb(t) - 'total_geral' - 'ordem_linha' ORDER BY t.ordem_linha), '[]'::jsonb)
               )::text
          FROM ({consulta}) t
        """;

    /// <summary>Lista simples: devolve um array JSON (vazio se não houver linhas).</summary>
    public static string Lista(string consulta, string ordem) => $"""
        SELECT coalesce(json_agg(t ORDER BY {ordem}), '[]'::json)::text FROM ({consulta}) t
        """;

    /// <summary>Um único objeto JSON (null se não houver linha).</summary>
    public static string Objeto(string consulta) => $"SELECT row_to_json(t)::text FROM ({consulta}) t";

    /// <summary>Padrão para ILIKE '%termo%' com %, _ e \ do usuário escapados.</summary>
    public static string? PadraoContem(string? termo)
    {
        if (string.IsNullOrWhiteSpace(termo)) return null;
        var escapado = termo.Trim()
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
        return "%" + escapado + "%";
    }

    /// <summary>Identificação do usuário gravada na auditoria (app.usuario).</summary>
    public static string Autor(Application.Portas.UsuarioAutenticado u) => $"{u.Email} (#{u.Id})";
}
