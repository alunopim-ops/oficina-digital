-- =============================================================================
-- Testes do controle de ponto: sequência, horário do servidor, imutabilidade,
-- ajustes, cálculo de atrasos e privilégios
-- =============================================================================
\set ON_ERROR_STOP on
BEGIN;
CREATE TEMP TABLE cen ON COMMIT DROP AS SELECT * FROM teste.novo_cenario();
GRANT SELECT ON cen TO PUBLIC;
CREATE TEMP TABLE adm ON COMMIT DROP AS SELECT id FROM usuarios WHERE email = 'admin@oficina.local';
GRANT SELECT ON adm TO PUBLIC;

-- Jornada padrão ----------------------------------------------------------------
SELECT teste.igual((SELECT format('%s|%s|%s|%s|%s', entrada, saida_almoco, volta_almoco, saida, tolerancia_minutos) FROM jornada),
                   '08:00:00|11:30:00|12:30:00|17:00:00|5', 'jornada padrão 08:00 / 11:30 / 12:30 / 17:00 (almoço de 1h), tolerância 5 min');
SELECT teste.erro('UPDATE jornada SET volta_almoco = ''11:00''', '23514', 'jornada fora de ordem é rejeitada');
SELECT teste.erro('UPDATE jornada SET tolerancia_minutos = 60', '23514', 'tolerância acima de 30 min é rejeitada');
SELECT teste.erro('INSERT INTO jornada (id) VALUES (2)', '23514', 'só existe uma jornada');

-- Sequência do dia (horário do servidor) ----------------------------------------
DO $t$
DECLARE c record; v_id bigint; v_em timestamptz;
BEGIN
    SELECT * INTO c FROM cen;
    PERFORM teste.igual(fn_proxima_marcacao(c.mecanico_id, (now() AT TIME ZONE 'America/Sao_Paulo')::date), 'entrada', 'primeira marcação do dia é a entrada');
    PERFORM teste.erro(format($$CALL sp_registrar_ponto(%s, 'saida')$$, c.mecanico_id), 'P0001', 'não registra saída antes da entrada');

    CALL sp_registrar_ponto(c.mecanico_id, 'entrada', 'app', v_id, v_em);
    PERFORM teste.ok(v_id IS NOT NULL AND v_em = now(), 'entrada registrada com o horário do servidor (INOUT p_id/p_registrado_em)');
    PERFORM teste.igual((SELECT horario_previsto FROM marcacoes_ponto WHERE id = v_id), '08:00'::time, 'horário previsto gravado na marcação');
    PERFORM teste.erro(format($$CALL sp_registrar_ponto(%s, 'entrada')$$, c.mecanico_id), 'P0001', 'toque duplo: entrada repetida é recusada');
    PERFORM teste.igual(fn_proxima_marcacao(c.mecanico_id, (now() AT TIME ZONE 'America/Sao_Paulo')::date), 'saida_almoco', 'depois da entrada vem a saída para almoço');

    CALL sp_registrar_ponto(c.mecanico_id, 'saida_almoco', 'app', v_id, v_em);
    CALL sp_registrar_ponto(c.mecanico_id, 'volta_almoco', 'painel', v_id, v_em);
    CALL sp_registrar_ponto(c.mecanico_id, 'saida', 'app', v_id, v_em);
    PERFORM teste.ok(fn_proxima_marcacao(c.mecanico_id, (now() AT TIME ZONE 'America/Sao_Paulo')::date) IS NULL, 'após a saída o dia está encerrado');
    PERFORM teste.erro(format($$CALL sp_registrar_ponto(%s, 'entrada')$$, c.mecanico_id), 'P0001', 'não registra depois da saída');
END $t$;

SELECT teste.erro(format($$CALL sp_registrar_ponto(%s, 'cafe')$$, atendente_id), 'P0001', 'tipo inválido é rejeitado') FROM cen;
SELECT teste.erro($$CALL sp_registrar_ponto(999999999, 'entrada')$$, 'P0002', 'usuário inexistente → P0002');
SELECT teste.erro(format($$CALL sp_registrar_ponto(%s, 'entrada', 'ajuste')$$, atendente_id), 'P0001', 'funcionário não cria marcação de ajuste') FROM cen;
UPDATE usuarios SET ativo = false WHERE id = (SELECT atendente_id FROM cen);
SELECT teste.erro(format($$CALL sp_registrar_ponto(%s, 'entrada')$$, atendente_id), 'P0001', 'usuário inativo não bate ponto') FROM cen;
UPDATE usuarios SET ativo = true WHERE id = (SELECT atendente_id FROM cen);

-- Imutabilidade -----------------------------------------------------------------
SELECT teste.erro('UPDATE marcacoes_ponto SET registrado_em = registrado_em - interval ''1 hour''', 'P0001', 'marcação não pode ser alterada (nem pelo superusuário)');
SELECT teste.erro('DELETE FROM marcacoes_ponto', 'P0001', 'marcação não pode ser apagada');
SELECT teste.erro('TRUNCATE marcacoes_ponto', 'P0001', 'marcações não podem ser truncadas');
SELECT teste.ok(EXISTS (SELECT 1 FROM auditoria WHERE tabela = 'marcacoes_ponto' AND operacao = 'I'), 'marcações entram na auditoria');

-- Ajustes do admin (dia fixo no passado) e cálculo de atrasos ------------------
DO $t$
DECLARE c record; a bigint; v_id bigint; d record;
BEGIN
    SELECT * INTO c FROM cen;
    SELECT id INTO a FROM adm;
    CALL sp_ajustar_ponto(c.mecanico_id, '2026-01-05', 'entrada', '08:17', 'Esqueceu de bater na chegada', a, v_id);
    PERFORM teste.ok(v_id IS NOT NULL, 'admin inclui entrada esquecida (08:17)');
    CALL sp_ajustar_ponto(c.mecanico_id, '2026-01-05', 'saida_almoco', '11:30', 'Celular sem bateria', a, v_id);
    CALL sp_ajustar_ponto(c.mecanico_id, '2026-01-05', 'volta_almoco', '12:34', 'Celular sem bateria', a, v_id);
    CALL sp_ajustar_ponto(c.mecanico_id, '2026-01-05', 'saida', '16:50', 'Celular sem bateria', a, v_id);

    SELECT * INTO d FROM vw_ponto_diario WHERE usuario_id = c.mecanico_id AND data = '2026-01-05';
    PERFORM teste.igual(d.entrada, '08:17', 'relatório mostra a hora registrada da entrada');
    PERFORM teste.igual(d.atraso_entrada_min, 17, 'entrada 08:17 → 17 min de atraso');
    PERFORM teste.igual(d.atraso_volta_almoco_min, 0, 'volta 12:34 está dentro da tolerância de 5 min');
    PERFORM teste.igual(d.saida_antecipada_min, 10, 'saída 16:50 → 10 min antes');
    PERFORM teste.ok(d.atrasado, 'dia marcado como atrasado');
    PERFORM teste.igual(d.minutos_trabalhados, 449, 'trabalhado = (11:30 − 08:17) + (16:50 − 12:34) = 449 min');
    PERFORM teste.igual(d.minutos_almoco, 64, 'almoço de 64 min');
    PERFORM teste.ok(d.completo, 'dia completo (4 marcações)');
    PERFORM teste.igual(array_length(d.tipos_ajustados, 1), 4, 'as 4 marcações aparecem como ajuste');

    PERFORM teste.erro(format($$CALL sp_ajustar_ponto(%s, '2026-01-06', 'entrada', '08:00', '   ', %s)$$, c.mecanico_id, a), 'P0001', 'ajuste exige justificativa');
    PERFORM teste.erro(format($$CALL sp_ajustar_ponto(%s, '2026-01-05', 'entrada', '08:00', 'Duplicada de propósito', %s)$$, c.mecanico_id, a), '23505', 'não duplica marcação do mesmo tipo no dia');
    PERFORM teste.erro(format($$CALL sp_ajustar_ponto(%s, (now() AT TIME ZONE 'America/Sao_Paulo')::date + 1, 'entrada', '08:00', 'Tentativa no futuro', %s)$$, c.mecanico_id, a), 'P0001', 'não inclui marcação no futuro');
    PERFORM teste.erro(format($$CALL sp_ajustar_ponto(%s, '2026-01-08', 'entrada', '08:00', 'Quem pede não é admin', %s)$$, c.mecanico_id, c.atendente_id), 'P0001', 'só admin ajusta ponto');
    CALL sp_ajustar_ponto(c.mecanico_id, '2026-01-09', 'volta_almoco', '13:30', 'Teste de ordem', a, v_id);
    PERFORM teste.erro(format($$CALL sp_ajustar_ponto(%s, '2026-01-09', 'saida_almoco', '14:00', 'Saída depois da volta', %s)$$, c.mecanico_id, a), 'P0001', 'ajuste fora da ordem do dia é rejeitado');
    PERFORM teste.erro(format($$CALL sp_ajustar_ponto(%s, '2026-01-09', 'saida', '13:00', 'Saída antes da volta', %s)$$, c.mecanico_id, a), 'P0001', 'saída antes da volta do almoço é rejeitada');

    -- Mudar a jornada não altera atrasos já registrados (previsto gravado na marcação).
    UPDATE jornada SET entrada = '09:00';
    PERFORM teste.igual((SELECT atraso_entrada_min FROM vw_ponto_diario WHERE usuario_id = c.mecanico_id AND data = '2026-01-05'), 17,
                        'atraso de dia passado continua 17 min mesmo após mudar a jornada');
    UPDATE jornada SET entrada = '08:00';
END $t$;

-- Tolerância: entrada 08:05 não é atraso; 08:06 é --------------------------------
DO $t$
DECLARE c record; a bigint; v_id bigint;
BEGIN
    SELECT * INTO c FROM cen;
    SELECT id INTO a FROM adm;
    CALL sp_ajustar_ponto(c.atendente_id, '2026-01-12', 'entrada', '08:05', 'Teste de tolerância', a, v_id);
    CALL sp_ajustar_ponto(c.atendente_id, '2026-01-13', 'entrada', '08:06', 'Teste de tolerância', a, v_id);
    PERFORM teste.ok(NOT (SELECT atrasado FROM vw_ponto_diario WHERE usuario_id = c.atendente_id AND data = '2026-01-12'), 'entrada 08:05 está dentro da tolerância');
    PERFORM teste.ok((SELECT atrasado FROM vw_ponto_diario WHERE usuario_id = c.atendente_id AND data = '2026-01-13'), 'entrada 08:06 é atraso');
    PERFORM teste.ok(NOT (SELECT completo FROM vw_ponto_diario WHERE usuario_id = c.atendente_id AND data = '2026-01-12'), 'dia só com entrada fica incompleto');
END $t$;

-- Privilégios -------------------------------------------------------------------
SET LOCAL ROLE oficina_app;
DO $t$
DECLARE c record; v_id bigint; v_em timestamptz;
BEGIN
    SELECT * INTO c FROM cen;
    CALL sp_registrar_ponto(c.atendente_id, 'entrada', 'painel', v_id, v_em);
    PERFORM teste.ok(v_id IS NOT NULL, 'app registra ponto pela procedure');
    PERFORM teste.ok((SELECT count(*) FROM vw_ponto_diario) > 0, 'app lê o relatório de ponto');
END $t$;
SELECT teste.erro(format($$INSERT INTO marcacoes_ponto (usuario_id, data, tipo, registrado_em, horario_previsto, tolerancia_minutos, origem, registrado_por)
                           VALUES (%s, '2026-01-20', 'entrada', '2026-01-20 11:00+00', '08:00', 5, 'app', %s)$$, mecanico_id, mecanico_id),
                  '42501', 'app não insere marcação direto (só pela procedure)') FROM cen;
SELECT teste.erro('UPDATE marcacoes_ponto SET origem = ''app''', '42501', 'app não altera marcações');
SELECT teste.erro('DELETE FROM marcacoes_ponto', '42501', 'app não apaga marcações');
SELECT teste.erro('UPDATE jornada SET id = 1', '42501', 'app só altera as colunas de horário da jornada');
RESET ROLE;

SET LOCAL ROLE oficina_relatorio;
SELECT teste.ok((SELECT count(*) FROM vw_ponto_diario) >= 0, 'relatório lê vw_ponto_diario');
SELECT teste.erro('SELECT * FROM marcacoes_ponto', '42501', 'relatório não lê a tabela de marcações');
RESET ROLE;

ROLLBACK;
