-- =============================================================================
-- Testes dos triggers: valida_pagamento, estoque_baixo, km_veiculo, auditoria,
-- atualizado_em, totais da OS e itens editáveis
-- =============================================================================
\set ON_ERROR_STOP on
BEGIN;
CREATE TEMP TABLE c1 ON COMMIT DROP AS SELECT * FROM teste.novo_cenario(10, 2);
CREATE TEMP TABLE c2 ON COMMIT DROP AS SELECT * FROM teste.novo_cenario(10, 2);

-- Totais da OS a partir dos itens de serviço -----------------------------------
DO $t$
DECLARE c record; v_item bigint;
BEGIN
    SELECT * INTO c FROM c1;
    INSERT INTO itens_servico_os (os_id, descricao, quantidade, valor_unitario)
    VALUES (c.os_id, 'Alinhamento', 2, 50.00) RETURNING id INTO v_item;
    PERFORM teste.igual((SELECT valor_servicos FROM ordens_servico WHERE id = c.os_id), 100.00, 'inserir item recalcula valor_servicos');
    UPDATE itens_servico_os SET quantidade = 3 WHERE id = v_item;
    PERFORM teste.igual((SELECT valor_servicos FROM ordens_servico WHERE id = c.os_id), 150.00, 'alterar item recalcula valor_servicos');
    DELETE FROM itens_servico_os WHERE id = v_item;
    PERFORM teste.igual((SELECT valor_servicos FROM ordens_servico WHERE id = c.os_id), 0.00, 'excluir item recalcula valor_servicos');

    INSERT INTO itens_servico_os (os_id, descricao, quantidade, valor_unitario)
    VALUES (c.os_id, 'Revisão completa', 1, 100.00) RETURNING id INTO v_item;
    PERFORM teste.erro(format('UPDATE itens_servico_os SET os_id = %s WHERE id = %s', (SELECT os_id FROM c2), v_item),
                       'P0001', 'item não pode ser movido para outra OS');
END $t$;

-- valida_pagamento -------------------------------------------------------------
-- c1 tem total 100,00.
DO $t$
DECLARE c record; v_id bigint;
BEGIN
    SELECT * INTO c FROM c1;
    CALL sp_registrar_pagamento(c.os_id, 60.00, 'dinheiro', c.atendente_id, 1, NULL, v_id);
    PERFORM teste.erro(format($$CALL sp_registrar_pagamento(%s, 50.00, 'pix', %s)$$, c.os_id, c.atendente_id),
                       'P0001', 'pagamento acima do saldo (50 > 40) é rejeitado');
    PERFORM teste.erro(format($$INSERT INTO pagamentos (os_id, valor, forma) VALUES (%s, 40.01, 'pix')$$, c.os_id),
                       'P0001', 'INSERT direto também passa pelo trigger valida_pagamento');
    CALL sp_registrar_pagamento(c.os_id, 40.00, 'pix', c.atendente_id, 1, NULL, v_id);
    PERFORM teste.igual((SELECT saldo FROM vw_os_financeiro WHERE os_id = c.os_id), 0.00, 'pagamento exato quita a OS');
    PERFORM teste.erro(format($$CALL sp_registrar_pagamento(%s, 0.01, 'pix', %s)$$, c.os_id, c.atendente_id),
                       'P0001', 'OS quitada não aceita novo pagamento');
    PERFORM teste.erro(format($$CALL sp_registrar_pagamento(999999999, 10, 'pix', %s)$$, c.atendente_id),
                       'P0002', 'pagamento em OS inexistente retorna P0002');

    -- O total não pode ficar abaixo do que já foi pago.
    PERFORM teste.erro(format('UPDATE ordens_servico SET desconto = 10 WHERE id = %s', c.os_id),
                       'P0001', 'desconto que deixaria o total abaixo do pago é rejeitado');
    PERFORM teste.erro(format('DELETE FROM itens_servico_os WHERE os_id = %s', c.os_id),
                       'P0001', 'remover serviço que deixaria o total abaixo do pago é rejeitado');
END $t$;

DO $t$
DECLARE c record;
BEGIN
    SELECT * INTO c FROM c2;
    CALL sp_atualizar_status_os(c.os_id, 'cancelada');
    PERFORM teste.erro(format($$INSERT INTO pagamentos (os_id, valor, forma) VALUES (%s, 1, 'pix')$$, c.os_id),
                       'P0001', 'OS cancelada não aceita pagamento');
END $t$;

-- estoque_baixo ----------------------------------------------------------------
CREATE TEMP TABLE c3 ON COMMIT DROP AS SELECT * FROM teste.novo_cenario(10, 2);
DO $t$
DECLARE c record;
BEGIN
    SELECT * INTO c FROM c3;
    PERFORM teste.ok(NOT EXISTS (SELECT 1 FROM alertas_estoque WHERE peca_id = c.peca_id), 'sem alerta com estoque acima do mínimo');

    CALL sp_adicionar_peca_os(c.os_id, c.peca_id, 8);   -- estoque 2 = mínimo
    PERFORM teste.igual((SELECT count(*) FROM alertas_estoque WHERE peca_id = c.peca_id AND resolvido_em IS NULL), 1::bigint,
                        'estoque no mínimo abre um alerta');
    PERFORM teste.igual((SELECT estoque_no_alerta FROM alertas_estoque WHERE peca_id = c.peca_id AND resolvido_em IS NULL), 2,
                        'alerta guarda o estoque do momento');

    CALL sp_adicionar_peca_os(c.os_id, c.peca_id, 1);   -- estoque 1
    PERFORM teste.igual((SELECT count(*) FROM alertas_estoque WHERE peca_id = c.peca_id), 1::bigint,
                        'nova baixa não duplica o alerta aberto');
    PERFORM teste.igual((SELECT estoque_no_alerta FROM alertas_estoque WHERE peca_id = c.peca_id AND resolvido_em IS NULL), 1,
                        'alerta aberto é atualizado com o novo estoque');

    CALL sp_entrada_estoque(c.peca_id, 20);             -- estoque 21
    PERFORM teste.ok(NOT EXISTS (SELECT 1 FROM alertas_estoque WHERE peca_id = c.peca_id AND resolvido_em IS NULL),
                     'reposição acima do mínimo resolve o alerta');
    PERFORM teste.ok((SELECT resolvido_em IS NOT NULL FROM alertas_estoque WHERE peca_id = c.peca_id),
                     'resolvido_em preenchido');

    UPDATE pecas SET estoque_minimo = 30 WHERE id = c.peca_id;
    PERFORM teste.igual((SELECT count(*) FROM alertas_estoque WHERE peca_id = c.peca_id AND resolvido_em IS NULL), 1::bigint,
                        'aumentar o estoque mínimo também gera alerta');
    UPDATE pecas SET ativo = false WHERE id = c.peca_id;
    PERFORM teste.ok(NOT EXISTS (SELECT 1 FROM alertas_estoque WHERE peca_id = c.peca_id AND resolvido_em IS NULL),
                     'desativar a peça resolve o alerta');
END $t$;

INSERT INTO pecas (codigo, nome, preco_venda, estoque, estoque_minimo) VALUES ('TST-ZERADA', 'Peça cadastrada zerada', 10, 0, 5);
SELECT teste.ok(EXISTS (SELECT 1 FROM alertas_estoque a JOIN pecas p ON p.id = a.peca_id
                         WHERE p.codigo = 'TST-ZERADA' AND a.resolvido_em IS NULL),
                'cadastrar peça abaixo do mínimo gera alerta no INSERT');

-- km_veiculo -------------------------------------------------------------------
SELECT teste.erro(format('UPDATE veiculos SET km = 999 WHERE id = %s', veiculo_id), 'P0001', 'km do veículo não pode diminuir') FROM c3;
DO $t$
DECLARE c record;
BEGIN
    SELECT * INTO c FROM c3;
    UPDATE veiculos SET km = 1000 WHERE id = c.veiculo_id;
    UPDATE veiculos SET km = 1500 WHERE id = c.veiculo_id;
    PERFORM teste.igual((SELECT km FROM veiculos WHERE id = c.veiculo_id), 1500, 'km igual ou maior é aceito');

    INSERT INTO ordens_servico (cliente_id, veiculo_id, km_entrada, descricao_problema)
    VALUES (c.cliente_id, c.veiculo_id, 2300, 'Barulho na suspensão');
    PERFORM teste.igual((SELECT km FROM veiculos WHERE id = c.veiculo_id), 2300, 'abrir OS atualiza o km do veículo');
    PERFORM teste.erro(format($$INSERT INTO ordens_servico (cliente_id, veiculo_id, km_entrada, descricao_problema)
                                VALUES (%s, %s, 2000, 'Teste')$$, c.cliente_id, c.veiculo_id),
                       'P0001', 'OS com km de entrada menor que o do veículo é rejeitada');
END $t$;

-- auditoria --------------------------------------------------------------------
DO $t$
DECLARE v_id bigint; v_qtd bigint; v_usuario bigint;
BEGIN
    PERFORM set_config('app.usuario', 'auditor@teste.local', true);

    INSERT INTO clientes (nome, tipo_pessoa, documento) VALUES ('Cliente Auditado', 'F', '98765432100') RETURNING id INTO v_id;
    PERFORM teste.ok(EXISTS (SELECT 1 FROM auditoria WHERE tabela = 'clientes' AND registro_id = v_id AND operacao = 'I'
                              AND usuario_app = 'auditor@teste.local' AND dados_novos ->> 'nome' = 'Cliente Auditado'),
                     'INSERT gera auditoria com o usuário de app.usuario');
    PERFORM teste.ok((SELECT usuario_db = session_user FROM auditoria WHERE tabela = 'clientes' AND registro_id = v_id),
                     'auditoria registra o usuário do banco');

    UPDATE clientes SET nome = 'Cliente Auditado Alterado' WHERE id = v_id;
    PERFORM teste.ok(EXISTS (SELECT 1 FROM auditoria WHERE tabela = 'clientes' AND registro_id = v_id AND operacao = 'U'
                              AND dados_antigos ->> 'nome' = 'Cliente Auditado'
                              AND dados_novos  ->> 'nome' = 'Cliente Auditado Alterado'),
                     'UPDATE guarda dados antigos e novos');

    SELECT count(*) INTO v_qtd FROM auditoria WHERE tabela = 'clientes' AND registro_id = v_id;
    UPDATE clientes SET nome = nome WHERE id = v_id;
    PERFORM teste.igual((SELECT count(*) FROM auditoria WHERE tabela = 'clientes' AND registro_id = v_id), v_qtd,
                        'UPDATE sem mudança real não gera auditoria');

    DELETE FROM clientes WHERE id = v_id;
    PERFORM teste.ok(EXISTS (SELECT 1 FROM auditoria WHERE tabela = 'clientes' AND registro_id = v_id AND operacao = 'D'
                              AND dados_antigos IS NOT NULL AND dados_novos IS NULL),
                     'DELETE gera auditoria com os dados excluídos');

    INSERT INTO usuarios (nome, email, senha_hash, perfil)
    VALUES ('Usuário Auditado', 'auditado@teste.local', 'PBKDF2-SHA256$210000$AA==$AA==', 'atendente')
    RETURNING id INTO v_usuario;
    PERFORM teste.ok((SELECT NOT (dados_novos ? 'senha_hash') FROM auditoria WHERE tabela = 'usuarios' AND registro_id = v_usuario),
                     'senha_hash não é gravado na auditoria');

    PERFORM set_config('app.usuario', '', true);
END $t$;

SELECT teste.erro('UPDATE auditoria SET usuario_app = ''forjado''', 'P0001', 'auditoria bloqueia UPDATE até para o superusuário');
SELECT teste.erro('DELETE FROM auditoria',                          'P0001', 'auditoria bloqueia DELETE até para o superusuário');
SELECT teste.erro('TRUNCATE auditoria',                             'P0001', 'auditoria bloqueia TRUNCATE');

-- atualizado_em ----------------------------------------------------------------
DO $t$
DECLARE c record;
BEGIN
    SELECT * INTO c FROM c3;
    UPDATE clientes SET telefone = '11999998888', atualizado_em = '2000-01-01' WHERE id = c.cliente_id;
    PERFORM teste.igual((SELECT atualizado_em FROM clientes WHERE id = c.cliente_id), now(),
                        'trigger atualizado_em sobrescreve com now()');
    UPDATE pecas SET atualizado_em = '2000-01-01', nome = 'Peça renomeada' WHERE id = c.peca_id;
    PERFORM teste.igual((SELECT atualizado_em FROM pecas WHERE id = c.peca_id), now(), 'atualizado_em em peças');
END $t$;

-- valida mecânico em UPDATE ----------------------------------------------------
SELECT teste.erro(format('UPDATE ordens_servico SET mecanico_id = %s WHERE id = %s', atendente_id, os_id),
                  'P0001', 'trocar responsável por não-mecânico é rejeitado') FROM c3;

ROLLBACK;
