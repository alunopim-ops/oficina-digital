-- =============================================================================
-- Testes do nome social: coluna opcional, nome de exibição nas views e no login,
-- auditoria e privilégios
-- =============================================================================
\set ON_ERROR_STOP on
BEGIN;
CREATE TEMP TABLE cen ON COMMIT DROP AS SELECT * FROM teste.novo_cenario();
GRANT SELECT ON cen TO PUBLIC;

-- Coluna opcional, com tamanho mínimo quando informada -----------------------------
SELECT teste.ok((SELECT nome_social IS NULL FROM clientes WHERE id = c.cliente_id), 'nome social é opcional (cliente)') FROM cen c;
SELECT teste.erro(format($$UPDATE clientes SET nome_social = ' ' WHERE id = %s$$, cliente_id), '23514', 'nome social em branco é rejeitado') FROM cen;
SELECT teste.erro(format($$UPDATE usuarios SET nome_social = repeat('x', 121) WHERE id = %s$$, mecanico_id), '22001', 'nome social acima de 120 caracteres é rejeitado') FROM cen;

DO $t$
DECLARE c record; v_email text; v_admin bigint; v_id bigint;
BEGIN
    SELECT * INTO c FROM cen;
    SELECT id INTO v_admin FROM usuarios WHERE email = 'admin@oficina.local';
    PERFORM set_config('app.usuario', 'admin@teste.local', true);
    UPDATE clientes SET nome_social = 'Alex Souza' WHERE id = c.cliente_id;
    UPDATE usuarios SET nome_social = 'Sam Oliveira' WHERE id = c.mecanico_id;

    -- Login devolve o nome de exibição (vai para o token e para "Ponto de …")
    SELECT email INTO v_email FROM usuarios WHERE id = c.mecanico_id;
    PERFORM teste.igual((SELECT nome FROM fn_credenciais_usuario(v_email))::text, 'Sam Oliveira', 'login usa o nome social');

    -- Lista de funcionários: nome civil + nome de exibição
    PERFORM teste.ok((SELECT nome LIKE 'Mecânico Teste%' AND nome_social = 'Sam Oliveira' AND nome_exibicao = 'Sam Oliveira'
                        FROM vw_usuarios WHERE id = c.mecanico_id), 'vw_usuarios: nome civil, nome social e nome de exibição');
    PERFORM teste.ok((SELECT nome_exibicao = nome FROM vw_usuarios WHERE id = c.atendente_id), 'sem nome social, exibe o nome civil');

    -- Relatório de ponto mostra o nome de exibição
    CALL sp_ajustar_ponto(c.mecanico_id, '2026-02-02', 'entrada', '08:00', 'Teste de nome social', v_admin, v_id);
    PERFORM teste.igual((SELECT nome FROM vw_ponto_diario WHERE usuario_id = c.mecanico_id AND data = '2026-02-02')::text,
                        'Sam Oliveira', 'relatório de ponto usa o nome social');

    -- Auditoria registra a mudança (nome social não é segredo)
    PERFORM teste.ok(EXISTS (SELECT 1 FROM auditoria WHERE tabela = 'clientes' AND registro_id = c.cliente_id
                              AND dados_novos ->> 'nome_social' = 'Alex Souza'), 'auditoria registra o nome social');

    -- Tirar o nome social volta a exibir o nome civil
    UPDATE usuarios SET nome_social = NULL WHERE id = c.mecanico_id;
    PERFORM teste.ok((SELECT nome LIKE 'Mecânico Teste%' FROM fn_credenciais_usuario(v_email)), 'sem nome social, login volta ao nome civil');
END $t$;

-- Privilégios --------------------------------------------------------------------
SET LOCAL ROLE oficina_app;
DO $t$
DECLARE c record;
BEGIN
    SELECT * INTO c FROM cen;
    UPDATE clientes SET nome_social = 'Robin Lima' WHERE id = c.cliente_id;
    UPDATE usuarios SET nome_social = 'Kim Santos' WHERE id = c.atendente_id;
    PERFORM teste.igual((SELECT nome_social FROM usuarios WHERE id = c.atendente_id)::text, 'Kim Santos', 'app lê e edita o nome social de usuários');
    PERFORM teste.igual((SELECT nome_social FROM clientes WHERE id = c.cliente_id)::text, 'Robin Lima', 'app edita o nome social de clientes');
    INSERT INTO clientes (nome, nome_social, tipo_pessoa, documento) VALUES ('Nome Civil Completo', 'Ari', 'F', teste.cpf(399999991));
    PERFORM teste.ok(true, 'app cadastra cliente já com nome social');
END $t$;
SELECT teste.erro('SELECT pin_hash FROM usuarios', '42501', 'o nome social não abriu acesso ao hash do PIN');
RESET ROLE;

SET LOCAL ROLE oficina_relatorio;
SELECT teste.ok((SELECT count(*) FROM vw_ponto_diario) >= 0, 'relatório continua lendo vw_ponto_diario');
SELECT teste.erro('SELECT nome_social FROM clientes', '42501', 'relatório não lê a tabela clientes');
RESET ROLE;

ROLLBACK;
