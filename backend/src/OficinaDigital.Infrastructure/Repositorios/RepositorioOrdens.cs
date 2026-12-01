using System.Text;
using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Portas;
using OficinaDigital.Domain.OrdensServico;
using OficinaDigital.Infrastructure.Banco;

namespace OficinaDigital.Infrastructure.Repositorios;

public sealed class RepositorioOrdens(BancoDados banco) : IRepositorioOrdens
{
    // Mecânico só enxerga as OS em que é o responsável: o filtro é aplicado no SQL.
    private static long? FiltroMecanico(UsuarioAutenticado u) => u.EhMecanico ? u.Id : null;

    public async Task<string> ListarAsync(FiltroOs f, UsuarioAutenticado u, CancellationToken ct)
    {
        string[]? status = string.IsNullOrWhiteSpace(f.Status)
            ? null
            : f.Status.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var placa = Application.Validacao.ValidadorPlaca.Normalizar(f.Busca);

        return await banco.JsonAsync("consulta", Sql.Paginado("""
            SELECT os.id, os.status, os.aberta_em, os.previsao_entrega, os.km_entrada,
                   os.descricao_problema, os.valor_total, fin.valor_pago, fin.saldo,
                   os.cliente_id, coalesce(c.nome_social, c.nome) AS cliente_nome,
                   os.veiculo_id, v.placa, v.marca, v.modelo,
                   os.mecanico_id, coalesce(m.nome_social, m.nome) AS mecanico_nome,
                   count(*) OVER () AS total_geral,
                   row_number() OVER (ORDER BY os.aberta_em DESC, os.id DESC) AS ordem_linha
              FROM ordens_servico os
              JOIN clientes c       ON c.id = os.cliente_id
              JOIN veiculos v       ON v.id = os.veiculo_id
              LEFT JOIN usuarios m  ON m.id = os.mecanico_id
              JOIN vw_os_financeiro fin ON fin.os_id = os.id
             WHERE (@mecanico::bigint IS NULL OR os.mecanico_id = @mecanico::bigint)
               AND (@status::text[] IS NULL OR os.status = ANY (@status::text[]))
               AND (@cliente::bigint IS NULL OR os.cliente_id = @cliente::bigint)
               AND (@veiculo::bigint IS NULL OR os.veiculo_id = @veiculo::bigint)
               AND (@padrao::text IS NULL OR c.nome ILIKE @padrao::text OR c.nome_social ILIKE @padrao::text OR v.placa = @placa::text)
               AND (NOT @sem_mecanico OR os.mecanico_id IS NULL)
             ORDER BY os.aberta_em DESC, os.id DESC
             LIMIT @limite OFFSET @deslocamento
            """), ct,
            ("mecanico", FiltroMecanico(u)), ("status", status), ("cliente", f.ClienteId), ("veiculo", f.VeiculoId),
            ("sem_mecanico", f.SemMecanico),
            ("padrao", Sql.PadraoContem(f.Busca)), ("placa", placa.Length > 0 ? placa : null),
            ("limite", f.Paginacao.Tamanho), ("deslocamento", f.Paginacao.Deslocamento)) ?? "{}";
    }

    public Task<string?> ObterAsync(long id, UsuarioAutenticado u, CancellationToken ct) =>
        banco.JsonAsync("consulta", """
            SELECT json_build_object(
                'id', os.id, 'status', os.status, 'km_entrada', os.km_entrada,
                'descricao_problema', os.descricao_problema, 'diagnostico', os.diagnostico,
                'valor_servicos', os.valor_servicos, 'valor_pecas', os.valor_pecas,
                'desconto', os.desconto, 'valor_total', os.valor_total,
                'valor_pago', fin.valor_pago, 'saldo', fin.saldo,
                'previsao_entrega', os.previsao_entrega, 'aberta_em', os.aberta_em,
                'concluida_em', os.concluida_em, 'entregue_em', os.entregue_em, 'cancelada_em', os.cancelada_em,
                'cliente', json_build_object('id', c.id, 'nome', coalesce(c.nome_social, c.nome), 'telefone', c.telefone, 'documento', c.documento),
                'veiculo', json_build_object('id', v.id, 'placa', v.placa, 'marca', v.marca, 'modelo', v.modelo, 'ano', v.ano, 'km', v.km),
                'mecanico', CASE WHEN m.id IS NULL THEN NULL ELSE json_build_object('id', m.id, 'nome', coalesce(m.nome_social, m.nome)) END,
                'servicos', (SELECT coalesce(json_agg(s ORDER BY s.id), '[]'::json)
                               FROM (SELECT id, descricao, quantidade, valor_unitario, subtotal
                                       FROM itens_servico_os WHERE os_id = os.id) s),
                'pecas', (SELECT coalesce(json_agg(p ORDER BY p.nome), '[]'::json)
                            FROM (SELECT i.id, i.peca_id, pc.codigo, pc.nome, i.quantidade, i.valor_unitario, i.subtotal
                                    FROM itens_peca_os i JOIN pecas pc ON pc.id = i.peca_id
                                   WHERE i.os_id = os.id) p),
                'pagamentos', (SELECT coalesce(json_agg(pg ORDER BY pg.pago_em), '[]'::json)
                                 FROM (SELECT id, valor, forma, parcelas, observacao, pago_em
                                         FROM pagamentos WHERE os_id = os.id) pg)
            )::text
              FROM ordens_servico os
              JOIN clientes c          ON c.id = os.cliente_id
              JOIN veiculos v          ON v.id = os.veiculo_id
              LEFT JOIN usuarios m     ON m.id = os.mecanico_id
              JOIN vw_os_financeiro fin ON fin.os_id = os.id
             WHERE os.id = @id
               AND (@mecanico::bigint IS NULL OR os.mecanico_id = @mecanico::bigint)
            """, ct, ("id", id), ("mecanico", FiltroMecanico(u)));

    public async Task<OrdemServico?> ObterParaRegrasAsync(long id, UsuarioAutenticado u, CancellationToken ct) =>
        await banco.TransacaoAsync("consulta", async (c, t) =>
        {
            await using var cmd = BancoDados.Comando(c, t, """
                SELECT os.status, os.valor_servicos, os.valor_pecas, os.desconto, fin.valor_pago, os.mecanico_id
                  FROM ordens_servico os
                  JOIN vw_os_financeiro fin ON fin.os_id = os.id
                 WHERE os.id = @id
                   AND (@mecanico::bigint IS NULL OR os.mecanico_id = @mecanico::bigint)
                """, ("id", id), ("mecanico", FiltroMecanico(u)));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            return OrdemServico.Reconstituir(id, r.GetString(0), r.GetDecimal(1), r.GetDecimal(2), r.GetDecimal(3),
                r.GetDecimal(4), r.IsDBNull(5) ? null : r.GetInt64(5));
        }, ct);

    public async Task<bool> AcessivelAsync(long id, UsuarioAutenticado u, CancellationToken ct) =>
        await banco.EscalarAsync<bool>("consulta", """
            SELECT EXISTS (SELECT 1 FROM ordens_servico
                            WHERE id = @id AND (@mecanico::bigint IS NULL OR mecanico_id = @mecanico::bigint))
            """, ct, ("id", id), ("mecanico", FiltroMecanico(u)));

    public Task<long> CriarAsync(OsCriacaoRequisicao r, UsuarioAutenticado autor, CancellationToken ct) =>
        banco.EscalarAsync<long>(Sql.Autor(autor), """
            INSERT INTO ordens_servico (cliente_id, veiculo_id, mecanico_id, km_entrada, descricao_problema, previsao_entrega)
            VALUES (@cliente, @veiculo, @mecanico::bigint, @km, @descricao, @previsao::date)
            RETURNING id
            """, ct, ("cliente", r.ClienteId), ("veiculo", r.VeiculoId), ("mecanico", r.MecanicoId),
            ("km", r.KmEntrada), ("descricao", r.DescricaoProblema), ("previsao", r.PrevisaoEntrega));

    public async Task<bool> AtualizarAsync(long id, OsAtualizacaoRequisicao r, UsuarioAutenticado autor, CancellationToken ct)
    {
        // Só entram no SET as colunas informadas (nomes fixos no código; valores sempre parametrizados).
        // Isso evita disparar validações de colunas que não mudaram (ex.: mecânico).
        var sets = new StringBuilder();
        var parametros = new List<(string, object?)> { ("id", id) };
        void Adicionar(string coluna, string parametro, object? valor)
        {
            if (valor is null) return;
            if (sets.Length > 0) sets.Append(", ");
            sets.Append(coluna).Append(" = @").Append(parametro);
            parametros.Add((parametro, valor));
        }

        Adicionar("mecanico_id", "mecanico", r.MecanicoId);
        Adicionar("descricao_problema", "descricao", r.DescricaoProblema);
        Adicionar("diagnostico", "diagnostico", r.Diagnostico);
        Adicionar("desconto", "desconto", r.Desconto);
        Adicionar("previsao_entrega", "previsao", r.PrevisaoEntrega);
        if (sets.Length == 0) return true;

        return await banco.ExecutarAsync(Sql.Autor(autor),
            $"UPDATE ordens_servico SET {sets} WHERE id = @id", ct, parametros.ToArray()) > 0;
    }

    public Task AtualizarStatusAsync(long id, string status, UsuarioAutenticado autor, CancellationToken ct) =>
        banco.ExecutarAsync(Sql.Autor(autor), "CALL sp_atualizar_status_os(@id, @status)", ct, ("id", id), ("status", status));

    public Task<long> AdicionarServicoAsync(long id, ItemServicoRequisicao r, UsuarioAutenticado autor, CancellationToken ct) =>
        banco.EscalarAsync<long>(Sql.Autor(autor), """
            INSERT INTO itens_servico_os (os_id, descricao, quantidade, valor_unitario)
            VALUES (@os, @descricao, @quantidade, @valor)
            RETURNING id
            """, ct, ("os", id), ("descricao", r.Descricao), ("quantidade", r.Quantidade ?? 1m), ("valor", r.ValorUnitario));

    public async Task<bool> RemoverServicoAsync(long id, long itemId, UsuarioAutenticado autor, CancellationToken ct) =>
        await banco.ExecutarAsync(Sql.Autor(autor), "DELETE FROM itens_servico_os WHERE id = @item AND os_id = @os", ct,
            ("item", itemId), ("os", id)) > 0;

    public Task AdicionarPecaAsync(long id, long pecaId, int quantidade, UsuarioAutenticado autor, CancellationToken ct) =>
        banco.ExecutarAsync(Sql.Autor(autor), "CALL sp_adicionar_peca_os(@os, @peca, @quantidade)", ct,
            ("os", id), ("peca", pecaId), ("quantidade", quantidade));

    public Task RemoverPecaAsync(long id, long pecaId, int? quantidade, UsuarioAutenticado autor, CancellationToken ct) =>
        banco.ExecutarAsync(Sql.Autor(autor), "CALL sp_remover_peca_os(@os, @peca, @quantidade::integer)", ct,
            ("os", id), ("peca", pecaId), ("quantidade", quantidade));
}

public sealed class RepositorioPagamentos(BancoDados banco) : IRepositorioPagamentos
{
    public async Task<string> ListarAsync(long? osId, DateOnly? de, DateOnly? ate, Paginacao p, CancellationToken ct) =>
        await banco.JsonAsync("consulta", Sql.Paginado("""
            SELECT pg.id, pg.os_id, pg.valor, pg.forma, pg.parcelas, pg.observacao, pg.pago_em,
                   coalesce(c.nome_social, c.nome) AS cliente_nome, v.placa, coalesce(u.nome_social, u.nome) AS registrado_por,
                   count(*) OVER () AS total_geral,
                   row_number() OVER (ORDER BY pg.pago_em DESC, pg.id DESC) AS ordem_linha
              FROM pagamentos pg
              JOIN ordens_servico os ON os.id = pg.os_id
              JOIN clientes c        ON c.id = os.cliente_id
              JOIN veiculos v        ON v.id = os.veiculo_id
              LEFT JOIN usuarios u   ON u.id = pg.registrado_por
             WHERE (@os::bigint IS NULL OR pg.os_id = @os::bigint)
               AND (@de::date  IS NULL OR pg.pago_em >= (@de::date)::timestamp AT TIME ZONE 'America/Sao_Paulo')
               AND (@ate::date IS NULL OR pg.pago_em <  (@ate::date + 1)::timestamp AT TIME ZONE 'America/Sao_Paulo')
             ORDER BY pg.pago_em DESC, pg.id DESC
             LIMIT @limite OFFSET @deslocamento
            """), ct, ("os", osId), ("de", de), ("ate", ate), ("limite", p.Tamanho), ("deslocamento", p.Deslocamento)) ?? "{}";

    public Task<long> RegistrarAsync(PagamentoRequisicao r, UsuarioAutenticado autor, CancellationToken ct) =>
        // INOUT p_id: o CALL devolve uma linha com o id gerado.
        banco.EscalarAsync<long>(Sql.Autor(autor),
            "CALL sp_registrar_pagamento(@os, @valor, @forma, @usuario, @parcelas, @observacao::text, NULL)", ct,
            ("os", r.OsId), ("valor", r.Valor), ("forma", r.Forma), ("usuario", autor.Id),
            ("parcelas", r.Parcelas ?? 1), ("observacao", r.Observacao));
}

public sealed class RepositorioRelatorios(BancoDados banco) : IRepositorioRelatorios
{
    public async Task<string> PainelAsync(UsuarioAutenticado u, CancellationToken ct)
    {
        if (u.EhMecanico)
        {
            return await banco.JsonAsync("consulta", """
                SELECT json_build_object(
                    'minhas_os', (SELECT coalesce(json_object_agg(status, qtd), '{}'::json)
                                    FROM (SELECT status, count(*) AS qtd FROM ordens_servico
                                           WHERE mecanico_id = @id AND status NOT IN ('entregue', 'cancelada')
                                           GROUP BY status) s)
                )::text
                """, ct, ("id", u.Id)) ?? "{}";
        }

        return await banco.JsonAsync("consulta", """
            SELECT json_build_object(
                'os_por_status', (SELECT json_agg(s ORDER BY s.ordem) FROM vw_os_por_status s),
                'faturamento_hoje', (SELECT coalesce(sum(total), 0) FROM vw_faturamento_diario
                                      WHERE dia = (now() AT TIME ZONE 'America/Sao_Paulo')::date),
                'faturamento_mes', (SELECT coalesce(sum(total), 0) FROM vw_faturamento_mensal
                                     WHERE mes = date_trunc('month', now() AT TIME ZONE 'America/Sao_Paulo')::date),
                'a_receber', (SELECT coalesce(sum(saldo), 0) FROM vw_os_financeiro WHERE status NOT IN ('cancelada')),
                'alertas_estoque', (SELECT count(*) FROM alertas_estoque WHERE resolvido_em IS NULL),
                -- OS em aberto sem mecânico não aparecem no app de ninguém.
                'os_sem_mecanico', (SELECT count(*) FROM ordens_servico
                                     WHERE mecanico_id IS NULL AND status NOT IN ('entregue', 'cancelada')),
                'os_atrasadas', (SELECT count(*) FROM ordens_servico
                                  WHERE previsao_entrega < (now() AT TIME ZONE 'America/Sao_Paulo')::date
                                    AND status NOT IN ('entregue', 'cancelada'))
            )::text
            """, ct) ?? "{}";
    }

    public async Task<string> FaturamentoDiarioAsync(DateOnly de, DateOnly ate, CancellationToken ct) =>
        await banco.JsonAsync("consulta", """
            SELECT json_build_object(
                'de', @de::date, 'ate', @ate::date,
                'total', coalesce(sum(total), 0),
                'qtd_pagamentos', coalesce(sum(qtd_pagamentos), 0),
                'por_forma', json_build_object('dinheiro', coalesce(sum(dinheiro), 0), 'pix', coalesce(sum(pix), 0),
                                               'debito', coalesce(sum(debito), 0), 'credito', coalesce(sum(credito), 0),
                                               'boleto', coalesce(sum(boleto), 0)),
                'dias', coalesce(json_agg(d ORDER BY d.dia), '[]'::json)
            )::text
              FROM vw_faturamento_diario d
             WHERE d.dia BETWEEN @de::date AND @ate::date
            """, ct, ("de", de), ("ate", ate)) ?? "{}";

    public async Task<string> FaturamentoMensalAsync(int meses, CancellationToken ct) =>
        await banco.JsonAsync("consulta", Sql.Lista("""
            SELECT * FROM vw_faturamento_mensal
             WHERE mes >= (date_trunc('month', now() AT TIME ZONE 'America/Sao_Paulo') - make_interval(months => @meses - 1))::date
            """, "t.mes"), ct, ("meses", meses)) ?? "[]";

    public async Task<string> EstoqueCriticoAsync(CancellationToken ct) =>
        await banco.JsonAsync("consulta", Sql.Lista("SELECT * FROM vw_estoque_critico", "t.deficit DESC, t.nome"), ct) ?? "[]";

    public async Task<string> OsPorStatusAsync(CancellationToken ct) =>
        await banco.JsonAsync("consulta", Sql.Lista("SELECT * FROM vw_os_por_status", "t.ordem"), ct) ?? "[]";

    public async Task<string> AuditoriaAsync(string? tabela, long? registroId, Paginacao p, CancellationToken ct) =>
        await banco.JsonAsync("consulta", Sql.Paginado("""
            SELECT id, tabela, operacao, registro_id, usuario_app, usuario_db, dados_antigos, dados_novos, ocorrido_em,
                   count(*) OVER () AS total_geral,
                   row_number() OVER (ORDER BY ocorrido_em DESC, id DESC) AS ordem_linha
              FROM auditoria
             WHERE (@tabela::text IS NULL OR tabela = @tabela::text)
               AND (@registro::bigint IS NULL OR registro_id = @registro::bigint)
             ORDER BY ocorrido_em DESC, id DESC
             LIMIT @limite OFFSET @deslocamento
            """), ct, ("tabela", tabela), ("registro", registroId), ("limite", p.Tamanho), ("deslocamento", p.Deslocamento)) ?? "{}";
}
