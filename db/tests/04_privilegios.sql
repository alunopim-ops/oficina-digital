-- =============================================================================
-- Testes de privilégios: oficina_app (API) e oficina_relatorio (BI)
-- Executa como superusuário e troca de papel com SET LOCAL ROLE.
-- =============================================================================
\set ON_ERROR_STOP on
BEGIN;
CREATE TEMP TABLE cen ON COMMIT DROP AS SELECT * FROM teste.novo_cenario(10, 2);
GRANT SELECT ON cen TO PUBLIC;

-- Atributos dos papéis ---------------------------------------------------------
SELECT teste.ok(NOT rolsuper AND NOT rolcreaterole AND NOT rolcreatedb AND NOT rolbypassrls AND NOT rolcanlogin,
                rolname || ' não é superusuário, não cria papéis/bancos, não ignora RLS e não faz login direto')
  FROM pg_roles WHERE rolname IN ('oficina_app', 'oficina_relatorio', 'oficina_dono');

SELECT teste.ok(NOT EXISTS (
          SELECT 1
            FROM pg_proc p
           WHERE p.proowner = 'oficina_dono'::regrole
             AND (p.proacl IS NULL
                  OR EXISTS (SELECT 1 FROM aclexplode(p.proacl) a WHERE a.grantee = 0 AND a.privilege_type = 'EXECUTE'))),
                'nenhuma função/procedure do sistema é executável por PUBLIC');

SELECT teste.ok(NOT has_schema_privilege('oficina_app', 'public', 'CREATE'), 'oficina_app não cria objetos no schema public');

-- =============================================================================
SET LOCAL ROLE oficina_app;
-- =============================================================================

-- Permitido ---------------------------------------------------------------------
DO $t$
DECLARE c record; v_id bigint; v_pag bigint;
BEGIN
    SELECT * INTO c FROM cen;
    PERFORM set_config('app.usuario', 'atendente@teste.local', true);

    INSERT INTO clientes (nome, tipo_pessoa, documento) VALUES ('Cliente via API', 'F', '39053344705') RETURNING id INTO v_id;
    PERFORM teste.ok(v_id IS NOT NULL, 'app insere cliente (CHECK com fn_documento_valido + auditoria via trigger)');
    UPDATE clientes SET nome = 'Cliente via API alterado' WHERE id = v_id;
    PERFORM teste.ok(true, 'app altera nome do cliente');

    INSERT INTO itens_servico_os (os_id, descricao, valor_unitario) VALUES (c.os_id, 'Mão de obra', 120.00);
    PERFORM teste.igual((SELECT valor_servicos FROM ordens_servico WHERE id = c.os_id), 120.00,
                        'app insere item de serviço e o total é recalculado (trigger SECURITY DEFINER)');

    CALL sp_adicionar_peca_os(c.os_id, c.peca_id, 1);
    PERFORM teste.igual((SELECT estoque FROM pecas WHERE id = c.peca_id), 9, 'app movimenta estoque só via procedure');

    CALL sp_atualizar_status_os(c.os_id, 'em_andamento');
    CALL sp_registrar_pagamento(c.os_id, 10.00, 'pix', c.atendente_id, 1, NULL, v_pag);
    PERFORM teste.ok(v_pag IS NOT NULL, 'app registra pagamento via procedure');

    UPDATE ordens_servico SET diagnostico = 'Bobina com defeito', desconto = 5 WHERE id = c.os_id;
    PERFORM teste.ok(true, 'app altera diagnóstico e desconto da OS');

    PERFORM teste.igual((SELECT count(*) FROM fn_credenciais_usuario('admin@oficina.local')), 1::bigint,
                        'app obtém credenciais pela função de login');
    PERFORM teste.ok(EXISTS (SELECT 1 FROM auditoria WHERE usuario_app = 'atendente@teste.local'),
                     'app lê a auditoria gerada pelas suas operações');

    INSERT INTO sincronizacoes (id, usuario_id, tipo, os_id, sucesso) VALUES (gen_random_uuid(), c.mecanico_id, 'status', c.os_id, true);
    PERFORM teste.ok(true, 'app registra sincronização');
END $t$;

-- Negado ------------------------------------------------------------------------
SELECT teste.erro(format('UPDATE pecas SET estoque = 999 WHERE id = %s', peca_id), '42501', 'app não altera estoque diretamente') FROM cen;
SELECT teste.erro(format($$UPDATE ordens_servico SET status = 'entregue' WHERE id = %s$$, os_id), '42501', 'app não altera status diretamente') FROM cen;
SELECT teste.erro(format('UPDATE ordens_servico SET valor_servicos = 0 WHERE id = %s', os_id), '42501', 'app não altera valores da OS diretamente') FROM cen;
SELECT teste.erro(format('INSERT INTO itens_peca_os (os_id, peca_id, quantidade, valor_unitario) VALUES (%s, %s, 1, 1)', os_id, peca_id),
                  '42501', 'app não insere item de peça sem a procedure') FROM cen;
SELECT teste.erro('DELETE FROM itens_peca_os', '42501', 'app não exclui item de peça sem a procedure');
SELECT teste.erro(format($$INSERT INTO pagamentos (os_id, valor, forma) VALUES (%s, 1, 'pix')$$, os_id), '42501', 'app não insere pagamento direto') FROM cen;
SELECT teste.erro('UPDATE pagamentos SET valor = 1',          '42501', 'app não altera pagamentos');
SELECT teste.erro('DELETE FROM pagamentos',                   '42501', 'app não exclui pagamentos');
SELECT teste.erro($$INSERT INTO auditoria (tabela, operacao) VALUES ('x', 'I')$$, '42501', 'app não grava auditoria diretamente');
SELECT teste.erro('UPDATE auditoria SET usuario_app = NULL',  '42501', 'app não altera auditoria');
SELECT teste.erro('DELETE FROM auditoria',                    '42501', 'app não exclui auditoria');
SELECT teste.erro('TRUNCATE auditoria',                       '42501', 'app não trunca auditoria');
SELECT teste.erro('SELECT senha_hash FROM usuarios',          '42501', 'app não lê a coluna senha_hash');
SELECT teste.erro('DELETE FROM usuarios',                     '42501', 'app não exclui usuários');
SELECT teste.erro('DELETE FROM ordens_servico',               '42501', 'app não exclui ordens de serviço');
SELECT teste.erro('DELETE FROM pecas',                        '42501', 'app não exclui peças (desativa)');
SELECT teste.erro('UPDATE clientes SET criado_em = now()',    '42501', 'app não altera criado_em');
SELECT teste.erro('INSERT INTO alertas_estoque (peca_id, estoque_no_alerta, estoque_minimo) VALUES (1, 0, 0)', '42501', 'app não cria alertas');
SELECT teste.erro('UPDATE sincronizacoes SET sucesso = false','42501', 'app não altera o histórico de sincronização');
SELECT teste.erro('CREATE TABLE invasora (id int)',           '42501', 'app não cria tabelas');

RESET ROLE;

-- =============================================================================
SET LOCAL ROLE oficina_relatorio;
-- =============================================================================
SELECT teste.ok((SELECT count(*) FROM vw_os_por_status) = 6,      'relatório lê vw_os_por_status');
SELECT teste.ok((SELECT count(*) FROM vw_faturamento_mensal) >= 0, 'relatório lê vw_faturamento_mensal');
SELECT teste.ok((SELECT count(*) FROM vw_faturamento_diario) >= 0, 'relatório lê vw_faturamento_diario');
SELECT teste.ok((SELECT count(*) FROM vw_estoque_critico) >= 0,    'relatório lê vw_estoque_critico');
SELECT teste.ok((SELECT count(*) FROM vw_os_financeiro) >= 0,      'relatório lê vw_os_financeiro');

SELECT teste.erro('SELECT * FROM clientes',      '42501', 'relatório não lê a tabela clientes');
SELECT teste.erro('SELECT * FROM pagamentos',    '42501', 'relatório não lê a tabela pagamentos');
SELECT teste.erro('SELECT * FROM auditoria',     '42501', 'relatório não lê a auditoria');
SELECT teste.erro('SELECT id FROM usuarios',     '42501', 'relatório não lê usuários');
SELECT teste.erro($$INSERT INTO clientes (nome, tipo_pessoa, documento) VALUES ('Teste', 'F', '39053344705')$$, '42501', 'relatório não insere');
SELECT teste.erro(format('CALL sp_entrada_estoque(%s, 1)', peca_id), '42501', 'relatório não executa procedures') FROM cen;
SELECT teste.erro($$SELECT * FROM fn_credenciais_usuario('admin@oficina.local')$$, '42501', 'relatório não obtém credenciais');

RESET ROLE;
ROLLBACK;
