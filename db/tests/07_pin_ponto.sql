-- =============================================================================
-- Testes do PIN de ponto: armazenamento, falhas/bloqueio, auditoria e privilégios
-- =============================================================================
\set ON_ERROR_STOP on
BEGIN;
CREATE TEMP TABLE cen ON COMMIT DROP AS SELECT * FROM teste.novo_cenario();
GRANT SELECT ON cen TO PUBLIC;

SELECT teste.igual((SELECT count(*) FROM usuarios WHERE pin_hash IS NOT NULL AND email LIKE '%@oficina.local'), 3::bigint,
                   'seed: os 3 usuários de demonstração têm PIN');
SELECT teste.erro(format($$UPDATE usuarios SET pin_hash = '1234' WHERE id = %s$$, mecanico_id), '23514', 'PIN em texto puro é rejeitado (só hash PBKDF2)') FROM cen;

DO $t$
DECLARE c record; r record;
BEGIN
    SELECT * INTO c FROM cen;
    PERFORM set_config('app.usuario', 'admin@teste.local', true);
    UPDATE usuarios SET pin_hash = 'PBKDF2-SHA256$210000$AAAAAAAAAAAAAAAAAAAAAA==$BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB='
     WHERE id = c.mecanico_id;
    PERFORM teste.ok(NOT EXISTS (SELECT 1 FROM auditoria WHERE (dados_novos ? 'pin_hash') OR (dados_antigos ? 'pin_hash')),
                     'hash do PIN nunca vai para a auditoria');
    PERFORM teste.ok((SELECT tem_pin FROM vw_usuarios WHERE id = c.mecanico_id), 'vw_usuarios indica que o funcionário tem PIN');
    PERFORM teste.ok((SELECT pin_hash IS NOT NULL AND bloqueio IS NULL FROM fn_pin_usuario(c.mecanico_id)), 'fn_pin_usuario devolve o hash, sem bloqueio');

    -- 4 erros: ainda não bloqueia
    FOR i IN 1..4 LOOP
        SELECT * INTO r FROM fn_falha_pin(c.mecanico_id);
        PERFORM teste.igual(r.restantes, 5 - i, format('%sª falha: restam %s tentativas', i, 5 - i));
        PERFORM teste.ok(r.bloqueio IS NULL, format('%sª falha não bloqueia', i));
    END LOOP;
    -- 5º erro: bloqueia por 15 minutos
    SELECT * INTO r FROM fn_falha_pin(c.mecanico_id);
    PERFORM teste.igual(r.restantes, 0, '5ª falha: nenhuma tentativa restante');
    PERFORM teste.igual(r.bloqueio, now() + interval '15 minutes', '5ª falha bloqueia por 15 minutos');
    PERFORM teste.ok((SELECT bloqueio IS NOT NULL FROM fn_pin_usuario(c.mecanico_id)), 'fn_pin_usuario informa o bloqueio');
    PERFORM teste.ok((SELECT pin_bloqueado_ate IS NOT NULL FROM vw_usuarios WHERE id = c.mecanico_id), 'painel vê o bloqueio');

    -- Admin desbloqueia (PIN novo) → zera tudo
    PERFORM fn_zerar_falhas_pin(c.mecanico_id);
    PERFORM teste.ok((SELECT bloqueio IS NULL FROM fn_pin_usuario(c.mecanico_id)), 'zerar falhas remove o bloqueio');
    PERFORM teste.igual((SELECT restantes FROM fn_falha_pin(c.mecanico_id)), 4, 'depois de zerar, a contagem recomeça');

    -- Bloqueio vencido: a próxima falha recomeça a contagem
    PERFORM fn_zerar_falhas_pin(c.mecanico_id);
    INSERT INTO ponto_pin_tentativas (usuario_id, falhas, bloqueado_ate) VALUES (c.mecanico_id, 0, now() - interval '1 minute');
    PERFORM teste.ok((SELECT bloqueio IS NULL FROM fn_pin_usuario(c.mecanico_id)), 'bloqueio vencido não vale mais');
    SELECT * INTO r FROM fn_falha_pin(c.mecanico_id);
    PERFORM teste.ok(r.restantes = 4 AND r.bloqueio IS NULL, 'após bloqueio vencido, contagem recomeça em 4');

    -- Usuário inativo não tem PIN válido
    UPDATE usuarios SET ativo = false WHERE id = c.mecanico_id;
    PERFORM teste.ok(NOT EXISTS (SELECT 1 FROM fn_pin_usuario(c.mecanico_id)), 'usuário inativo: sem credencial de PIN');
    UPDATE usuarios SET ativo = true WHERE id = c.mecanico_id;
END $t$;

-- Privilégios --------------------------------------------------------------------
SET LOCAL ROLE oficina_app;
SELECT teste.erro('SELECT pin_hash FROM usuarios', '42501', 'app não lê a coluna pin_hash');
SELECT teste.erro('SELECT * FROM ponto_pin_tentativas', '42501', 'app não lê a tabela de tentativas');
SELECT teste.erro('DELETE FROM ponto_pin_tentativas', '42501', 'app não apaga tentativas direto');
SELECT teste.ok((SELECT count(*) FROM fn_pin_usuario(mecanico_id)) = 1, 'app obtém o hash do PIN pela função') FROM cen;
SELECT teste.ok((SELECT count(*) FROM vw_usuarios) > 0, 'app lê vw_usuarios');
SELECT teste.ok(NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'vw_usuarios' AND column_name LIKE '%hash%'),
                'vw_usuarios não tem coluna de hash');
DO $t$
DECLARE c record;
BEGIN
    SELECT * INTO c FROM cen;
    UPDATE usuarios SET pin_hash = 'PBKDF2-SHA256$210000$CCCCCCCCCCCCCCCCCCCCCC==$DDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDD='
     WHERE id = c.atendente_id;
    PERFORM fn_zerar_falhas_pin(c.atendente_id);
    PERFORM teste.ok(true, 'app grava o hash do PIN e desbloqueia pela função');
END $t$;
RESET ROLE;

SET LOCAL ROLE oficina_relatorio;
SELECT teste.erro('SELECT * FROM vw_usuarios', '42501', 'relatório não lê a lista de funcionários');
SELECT teste.erro(format('SELECT * FROM fn_pin_usuario(%s)', mecanico_id), '42501', 'relatório não obtém hash de PIN') FROM cen;
RESET ROLE;

ROLLBACK;
