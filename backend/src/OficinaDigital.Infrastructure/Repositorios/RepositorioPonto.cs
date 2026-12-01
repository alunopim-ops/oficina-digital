using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Portas;
using OficinaDigital.Infrastructure.Banco;

namespace OficinaDigital.Infrastructure.Repositorios;

/// <summary>
/// Controle de ponto. As regras (ordem das marcações, horário do servidor,
/// imutabilidade, atrasos) ficam no banco: sp_registrar_ponto, sp_ajustar_ponto,
/// vw_ponto_marcacoes e vw_ponto_diario.
/// </summary>
public sealed class RepositorioPonto(BancoDados banco) : IRepositorioPonto
{
    private const string SqlJornada = """
        SELECT json_build_object(
                   'entrada',            to_char(entrada, 'HH24:MI'),
                   'saida_almoco',       to_char(saida_almoco, 'HH24:MI'),
                   'volta_almoco',       to_char(volta_almoco, 'HH24:MI'),
                   'saida',              to_char(saida, 'HH24:MI'),
                   'tolerancia_minutos', tolerancia_minutos)
          FROM jornada WHERE id = 1
        """;

    public async Task<string> HojeAsync(long usuarioId, CancellationToken ct) =>
        await banco.JsonAsync("consulta", $"""
            WITH h AS (SELECT (now() AT TIME ZONE 'America/Sao_Paulo')::date AS data)
            SELECT json_build_object(
                       'data',      h.data,
                       'agora',     to_char(now() AT TIME ZONE 'America/Sao_Paulo', 'HH24:MI'),
                       'jornada',   ({SqlJornada}),
                       'marcacoes', coalesce((SELECT json_agg(json_build_object(
                                                  'tipo', m.tipo, 'hora', m.hora, 'previsto', m.previsto,
                                                  'diferenca_min', m.diferenca_min, 'situacao', m.situacao,
                                                  'origem', m.origem) ORDER BY m.ordem)
                                                FROM vw_ponto_marcacoes m
                                               WHERE m.usuario_id = @usuario AND m.data = h.data), '[]'::json),
                       'proxima',   fn_proxima_marcacao(@usuario, h.data)
                   )::text
              FROM h
            """, ct, ("usuario", usuarioId)) ?? "{}";

    public Task RegistrarAsync(UsuarioAutenticado usuario, string tipo, string origem, CancellationToken ct) =>
        banco.ExecutarAsync(Sql.Autor(usuario), "CALL sp_registrar_ponto(@usuario, @tipo, @origem, NULL, NULL)", ct,
            ("usuario", usuario.Id), ("tipo", tipo), ("origem", origem));

    public Task<long> AjustarAsync(AjustePonto a, UsuarioAutenticado admin, CancellationToken ct) =>
        banco.EscalarAsync<long>(Sql.Autor(admin),
            "CALL sp_ajustar_ponto(@usuario, @data, @tipo, @hora, @justificativa, @admin, NULL)", ct,
            ("usuario", a.UsuarioId), ("data", a.Data), ("tipo", a.Tipo), ("hora", a.Hora),
            ("justificativa", a.Justificativa), ("admin", admin.Id));

    public async Task<string> RelatorioAsync(DateOnly de, DateOnly ate, long? usuarioId, bool somenteIrregulares, CancellationToken ct) =>
        await banco.JsonAsync("consulta", $"""
            WITH dias AS (
                SELECT * FROM vw_ponto_diario
                 WHERE data BETWEEN @de AND @ate
                   AND (@usuario::bigint IS NULL OR usuario_id = @usuario::bigint)
            )
            SELECT json_build_object(
                       'de', @de, 'ate', @ate,
                       'jornada', ({SqlJornada}),
                       'resumo', coalesce((
                           SELECT json_agg(r ORDER BY r.nome) FROM (
                               SELECT usuario_id, nome, perfil,
                                      count(*)                                               AS dias,
                                      count(*) FILTER (WHERE atrasado)                       AS dias_com_atraso,
                                      sum(atraso_entrada_min + atraso_volta_almoco_min)      AS minutos_atraso,
                                      count(*) FILTER (WHERE saida_antecipada_min > 0)       AS dias_saida_antecipada,
                                      sum(minutos_trabalhados)                               AS minutos_trabalhados,
                                      count(*) FILTER (WHERE NOT completo
                                          AND data < (now() AT TIME ZONE 'America/Sao_Paulo')::date) AS dias_incompletos
                                 FROM dias GROUP BY usuario_id, nome, perfil) r), '[]'::json),
                       'dias', coalesce((
                           SELECT json_agg(d ORDER BY d.data DESC, d.nome) FROM dias d
                            WHERE NOT @somente_irregulares OR d.atrasado OR d.saida_antecipada_min > 0
                               OR (NOT d.completo AND d.data < (now() AT TIME ZONE 'America/Sao_Paulo')::date)), '[]'::json)
                   )::text
            """, ct, ("de", de), ("ate", ate), ("usuario", usuarioId), ("somente_irregulares", somenteIrregulares)) ?? "{}";

    public async Task<string> JornadaAsync(CancellationToken ct) =>
        await banco.JsonAsync("consulta", $"SELECT ({SqlJornada})::text", ct) ?? "{}";

    public async Task<(string? HashPin, DateTimeOffset? Bloqueio)?> CredencialPinAsync(long usuarioId, CancellationToken ct) =>
        await banco.TransacaoAsync("ponto", async (c, t) =>
        {
            await using var cmd = BancoDados.Comando(c, t, "SELECT pin_hash, bloqueio FROM fn_pin_usuario(@id)", ("id", usuarioId));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return ((string?, DateTimeOffset?)?)null;
            return (r.IsDBNull(0) ? null : r.GetString(0),
                    r.IsDBNull(1) ? null : r.GetFieldValue<DateTimeOffset>(1));
        }, ct);

    public async Task<(int Restantes, DateTimeOffset? Bloqueio)> FalhaPinAsync(long usuarioId, CancellationToken ct) =>
        await banco.TransacaoAsync("ponto", async (c, t) =>
        {
            await using var cmd = BancoDados.Comando(c, t, "SELECT restantes, bloqueio FROM fn_falha_pin(@id)", ("id", usuarioId));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            return (r.GetInt32(0), r.IsDBNull(1) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(1));
        }, ct);

    public Task ZerarFalhasPinAsync(long usuarioId, CancellationToken ct) =>
        banco.ExecutarAsync("ponto", "SELECT fn_zerar_falhas_pin(@id)", ct, ("id", usuarioId));

    public Task AtualizarJornadaAsync(Jornada j, UsuarioAutenticado autor, CancellationToken ct) =>
        banco.ExecutarAsync(Sql.Autor(autor), """
            UPDATE jornada
               SET entrada = @entrada, saida_almoco = @saida_almoco, volta_almoco = @volta_almoco,
                   saida = @saida, tolerancia_minutos = @tolerancia
             WHERE id = 1
            """, ct, ("entrada", j.Entrada), ("saida_almoco", j.SaidaAlmoco), ("volta_almoco", j.VoltaAlmoco),
            ("saida", j.Saida), ("tolerancia", (short)j.ToleranciaMinutos));
}
