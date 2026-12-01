-- =============================================================================
-- Testes das views de relatório
-- =============================================================================
\set ON_ERROR_STOP on
BEGIN;
CREATE TEMP TABLE cen ON COMMIT DROP AS SELECT * FROM teste.novo_cenario(10, 2);

CREATE TEMP TABLE antes ON COMMIT DROP AS
SELECT (SELECT coalesce(sum(total), 0) FROM vw_faturamento_diario WHERE dia = (now() AT TIME ZONE 'America/Sao_Paulo')::date) AS total_dia,
       (SELECT coalesce(sum(pix), 0)   FROM vw_faturamento_diario WHERE dia = (now() AT TIME ZONE 'America/Sao_Paulo')::date) AS pix_dia,
       (SELECT coalesce(sum(total), 0) FROM vw_faturamento_mensal WHERE mes = date_trunc('month', now() AT TIME ZONE 'America/Sao_Paulo')::date) AS total_mes,
       (SELECT quantidade FROM vw_os_por_status WHERE status = 'em_andamento') AS em_andamento;

DO $t$
DECLARE c record; v_id bigint;
BEGIN
    SELECT * INTO c FROM cen;
    INSERT INTO itens_servico_os (os_id, descricao, valor_unitario) VALUES (c.os_id, 'Troca de embreagem', 300.00);
    CALL sp_adicionar_peca_os(c.os_id, c.peca_id, 2);                     -- 2 x 25,00
    CALL sp_atualizar_status_os(c.os_id, 'em_andamento');
    CALL sp_registrar_pagamento(c.os_id, 100.00, 'pix', c.atendente_id, 1, NULL, v_id);
    CALL sp_registrar_pagamento(c.os_id, 50.00, 'dinheiro', c.atendente_id, 1, NULL, v_id);

    PERFORM teste.igual((SELECT valor_total FROM vw_os_financeiro WHERE os_id = c.os_id), 350.00, 'vw_os_financeiro: total 350,00');
    PERFORM teste.igual((SELECT valor_pago  FROM vw_os_financeiro WHERE os_id = c.os_id), 150.00, 'vw_os_financeiro: pago 150,00');
    PERFORM teste.igual((SELECT saldo       FROM vw_os_financeiro WHERE os_id = c.os_id), 200.00, 'vw_os_financeiro: saldo 200,00');
END $t$;

SELECT teste.igual((SELECT sum(total) FROM vw_faturamento_diario WHERE dia = (now() AT TIME ZONE 'America/Sao_Paulo')::date) - total_dia,
                   150.00, 'vw_faturamento_diario soma os pagamentos do dia') FROM antes;
SELECT teste.igual((SELECT sum(pix) FROM vw_faturamento_diario WHERE dia = (now() AT TIME ZONE 'America/Sao_Paulo')::date) - pix_dia,
                   100.00, 'vw_faturamento_diario separa por forma (pix)') FROM antes;
SELECT teste.igual((SELECT sum(total) FROM vw_faturamento_mensal WHERE mes = date_trunc('month', now() AT TIME ZONE 'America/Sao_Paulo')::date) - total_mes,
                   150.00, 'vw_faturamento_mensal soma os pagamentos do mês') FROM antes;
SELECT teste.igual((SELECT quantidade FROM vw_os_por_status WHERE status = 'em_andamento') - em_andamento,
                   1::bigint, 'vw_os_por_status conta a OS em andamento') FROM antes;
SELECT teste.igual((SELECT count(*) FROM vw_os_por_status), 6::bigint, 'vw_os_por_status lista os 6 status, mesmo vazios');
SELECT teste.igual((SELECT string_agg(status, ',' ORDER BY ordem) FROM vw_os_por_status),
                   'aberta,em_andamento,aguardando_peca,concluida,entregue,cancelada', 'vw_os_por_status mantém a ordem do fluxo');

-- Estoque crítico
SELECT teste.ok(NOT EXISTS (SELECT 1 FROM vw_estoque_critico WHERE peca_id = c.peca_id), 'peça com estoque 8 / mínimo 2 não é crítica') FROM cen c;
UPDATE pecas SET estoque_minimo = 8 WHERE id = (SELECT peca_id FROM cen);
SELECT teste.igual((SELECT deficit FROM vw_estoque_critico WHERE peca_id = c.peca_id), 0, 'estoque igual ao mínimo entra no relatório (déficit 0)') FROM cen c;
SELECT teste.igual((SELECT sugestao_compra FROM vw_estoque_critico WHERE peca_id = c.peca_id), 8, 'sugestão de compra = 2 x mínimo - estoque') FROM cen c;
UPDATE pecas SET ativo = false WHERE id = (SELECT peca_id FROM cen);
SELECT teste.ok(NOT EXISTS (SELECT 1 FROM vw_estoque_critico WHERE peca_id = c.peca_id), 'peça inativa sai do estoque crítico') FROM cen c;
SELECT teste.ok(EXISTS (SELECT 1 FROM vw_estoque_critico WHERE codigo = 'VELA-IGN-04'), 'seed: vela de ignição (3/8) aparece como crítica');

ROLLBACK;
