-- =============================================================================
-- Testes das procedures: peças na OS, estoque, pagamentos e status
-- =============================================================================
\set ON_ERROR_STOP on
BEGIN;
-- c1: peça com estoque 10 / mínimo 2; c2: cenário independente para pagamentos.
CREATE TEMP TABLE c1 ON COMMIT DROP AS SELECT * FROM teste.novo_cenario(10, 2);
CREATE TEMP TABLE c2 ON COMMIT DROP AS SELECT * FROM teste.novo_cenario(10, 2);

-- sp_adicionar_peca_os ---------------------------------------------------------
DO $$
DECLARE c record;
BEGIN
    SELECT * INTO c FROM c1;
    CALL sp_adicionar_peca_os(c.os_id, c.peca_id, 3);
    PERFORM teste.igual((SELECT estoque FROM pecas WHERE id = c.peca_id), 7, 'adicionar 3 peças baixa o estoque para 7');
    PERFORM teste.igual((SELECT quantidade FROM itens_peca_os WHERE os_id = c.os_id AND peca_id = c.peca_id), 3, 'item de peça criado com quantidade 3');
    PERFORM teste.igual((SELECT valor_pecas FROM ordens_servico WHERE id = c.os_id), 3 * c.preco, 'valor_pecas da OS recalculado');

    CALL sp_adicionar_peca_os(c.os_id, c.peca_id, 2);
    PERFORM teste.igual((SELECT quantidade FROM itens_peca_os WHERE os_id = c.os_id AND peca_id = c.peca_id), 5, 'mesma peça acumula quantidade no mesmo item');
    PERFORM teste.igual((SELECT count(*) FROM itens_peca_os WHERE os_id = c.os_id), 1::bigint, 'não duplica a linha do item');
    PERFORM teste.igual((SELECT estoque FROM pecas WHERE id = c.peca_id), 5, 'estoque baixa para 5');
    PERFORM teste.igual((SELECT valor_total FROM ordens_servico WHERE id = c.os_id), 5 * c.preco, 'valor_total (coluna gerada) acompanha os itens');
END $$;

SELECT teste.erro(format('CALL sp_adicionar_peca_os(%s, %s, 999)', os_id, peca_id), 'P0001', 'estoque insuficiente é rejeitado') FROM c1;
SELECT teste.igual((SELECT estoque FROM pecas WHERE id = c.peca_id), 5, 'falha por estoque insuficiente não altera o estoque') FROM c1 c;
SELECT teste.erro(format('CALL sp_adicionar_peca_os(%s, %s, 0)', os_id, peca_id), 'P0001', 'quantidade zero é rejeitada') FROM c1;
SELECT teste.erro(format('CALL sp_adicionar_peca_os(%s, %s, -2)', os_id, peca_id), 'P0001', 'quantidade negativa é rejeitada') FROM c1;
SELECT teste.erro(format('CALL sp_adicionar_peca_os(999999999, %s, 1)', peca_id), 'P0002', 'OS inexistente retorna P0002') FROM c1;
SELECT teste.erro(format('CALL sp_adicionar_peca_os(%s, 999999999, 1)', os_id), 'P0002', 'peça inexistente retorna P0002') FROM c1;

UPDATE pecas SET ativo = false WHERE id = (SELECT peca_id FROM c2);
SELECT teste.erro(format('CALL sp_adicionar_peca_os(%s, %s, 1)', c1.os_id, c2.peca_id), 'P0001', 'peça inativa é rejeitada') FROM c1, c2;
UPDATE pecas SET ativo = true WHERE id = (SELECT peca_id FROM c2);

-- sp_remover_peca_os -----------------------------------------------------------
DO $$
DECLARE c record;
BEGIN
    SELECT * INTO c FROM c1;
    CALL sp_remover_peca_os(c.os_id, c.peca_id, 2);
    PERFORM teste.igual((SELECT quantidade FROM itens_peca_os WHERE os_id = c.os_id AND peca_id = c.peca_id), 3, 'remover 2 deixa 3 no item');
    PERFORM teste.igual((SELECT estoque FROM pecas WHERE id = c.peca_id), 7, 'remover 2 devolve ao estoque (7)');

    CALL sp_remover_peca_os(c.os_id, c.peca_id);
    PERFORM teste.ok(NOT EXISTS (SELECT 1 FROM itens_peca_os WHERE os_id = c.os_id), 'remover sem quantidade exclui o item');
    PERFORM teste.igual((SELECT estoque FROM pecas WHERE id = c.peca_id), 10, 'estoque volta ao valor inicial (10)');
    PERFORM teste.igual((SELECT valor_pecas FROM ordens_servico WHERE id = c.os_id), 0::numeric, 'valor_pecas volta a zero');
END $$;

SELECT teste.erro(format('CALL sp_remover_peca_os(%s, %s, 1)', os_id, peca_id), 'P0002', 'remover peça não lançada retorna P0002') FROM c1;
DO $$ DECLARE c record; BEGIN SELECT * INTO c FROM c1; CALL sp_adicionar_peca_os(c.os_id, c.peca_id, 1); END $$;
SELECT teste.erro(format('CALL sp_remover_peca_os(%s, %s, 5)', os_id, peca_id), 'P0001', 'remover mais do que o lançado é rejeitado') FROM c1;
SELECT teste.erro(format('CALL sp_remover_peca_os(999999999, %s, 1)', peca_id), 'P0002', 'remover de OS inexistente retorna P0002') FROM c1;

-- sp_entrada_estoque -----------------------------------------------------------
DO $$
DECLARE c record;
BEGIN
    SELECT * INTO c FROM c2;
    CALL sp_entrada_estoque(c.peca_id, 15);
    PERFORM teste.igual((SELECT estoque FROM pecas WHERE id = c.peca_id), 25, 'entrada de estoque soma 15');
END $$;
SELECT teste.erro(format('CALL sp_entrada_estoque(%s, 0)', peca_id), 'P0001', 'entrada de estoque zero é rejeitada') FROM c2;
SELECT teste.erro('CALL sp_entrada_estoque(999999999, 1)', 'P0002', 'entrada em peça inexistente retorna P0002');

-- sp_atualizar_status_os: transições -------------------------------------------
SELECT teste.ok(fn_transicao_status_valida('aberta', 'em_andamento'), 'aberta -> em_andamento é válida');
SELECT teste.ok(NOT fn_transicao_status_valida('aberta', 'concluida'), 'aberta -> concluida é inválida');
SELECT teste.ok(NOT fn_transicao_status_valida('entregue', 'em_andamento'), 'entregue é estado final');
SELECT teste.ok(NOT fn_transicao_status_valida('cancelada', 'aberta'), 'cancelada é estado final');

SELECT teste.erro(format($$CALL sp_atualizar_status_os(%s, 'concluida')$$, os_id), 'P0001', 'aberta -> concluida é rejeitada') FROM c1;
SELECT teste.erro(format($$CALL sp_atualizar_status_os(%s, 'voando')$$, os_id), 'P0001', 'status inexistente é rejeitado') FROM c1;
SELECT teste.erro($$CALL sp_atualizar_status_os(999999999, 'em_andamento')$$, 'P0002', 'status de OS inexistente retorna P0002');

DO $$
DECLARE c record;
BEGIN
    SELECT * INTO c FROM c1;
    CALL sp_atualizar_status_os(c.os_id, 'em_andamento');
    CALL sp_atualizar_status_os(c.os_id, 'aguardando_peca');
    CALL sp_atualizar_status_os(c.os_id, 'em_andamento');
    PERFORM teste.igual((SELECT status FROM ordens_servico WHERE id = c.os_id)::text, 'em_andamento',
                        'aberta -> em_andamento -> aguardando_peca -> em_andamento');
    -- c1 tem 1 peça lançada; estoque atual 9.
    CALL sp_adicionar_peca_os(c.os_id, c.peca_id, 3);
    PERFORM teste.igual((SELECT estoque FROM pecas WHERE id = c.peca_id), 6, 'estoque 6 antes do cancelamento');

    CALL sp_atualizar_status_os(c.os_id, 'cancelada');
    PERFORM teste.igual((SELECT estoque FROM pecas WHERE id = c.peca_id), 10, 'cancelar devolve todas as peças ao estoque');
    PERFORM teste.ok((SELECT cancelada_em IS NOT NULL FROM ordens_servico WHERE id = c.os_id), 'cancelada_em é preenchida');
END $$;

SELECT teste.erro(format($$CALL sp_atualizar_status_os(%s, 'em_andamento')$$, os_id), 'P0001', 'OS cancelada não volta a andamento') FROM c1;
SELECT teste.erro(format('CALL sp_adicionar_peca_os(%s, %s, 1)', os_id, peca_id), 'P0001', 'OS cancelada não aceita peças') FROM c1;
SELECT teste.erro(format('CALL sp_remover_peca_os(%s, %s)', os_id, peca_id), 'P0001', 'OS cancelada não permite remover peças (evita devolução dupla)') FROM c1;
SELECT teste.erro(format($$INSERT INTO itens_servico_os (os_id, descricao, valor_unitario) VALUES (%s, 'Serviço extra', 10)$$, os_id),
                  'P0001', 'OS cancelada não aceita itens de serviço') FROM c1;
SELECT teste.igual((SELECT estoque FROM pecas WHERE id = c.peca_id), 10, 'estoque permanece 10 após tentativas na OS cancelada') FROM c1 c;

-- sp_registrar_pagamento (INOUT p_id) e regras de status ligadas ao financeiro ----
DO $$
DECLARE
    c    record;
    v_id bigint;
BEGIN
    SELECT * INTO c FROM c2;
    INSERT INTO itens_servico_os (os_id, descricao, quantidade, valor_unitario) VALUES (c.os_id, 'Diagnóstico eletrônico', 1, 100.00);

    CALL sp_registrar_pagamento(c.os_id, 50.00, 'pix', c.atendente_id, 1, 'Entrada', v_id);
    PERFORM teste.ok(v_id IS NOT NULL, 'sp_registrar_pagamento devolve o id em INOUT p_id');
    PERFORM teste.igual((SELECT valor FROM pagamentos WHERE id = v_id), 50.00, 'pagamento gravado com o valor informado');
    PERFORM teste.igual((SELECT registrado_por FROM pagamentos WHERE id = v_id), c.atendente_id, 'pagamento registra o usuário');
    PERFORM teste.igual((SELECT saldo FROM vw_os_financeiro WHERE os_id = c.os_id), 50.00, 'saldo da OS = 50');
END $$;

SELECT teste.erro(format($$CALL sp_atualizar_status_os(%s, 'cancelada')$$, os_id), 'P0001', 'OS com pagamento não pode ser cancelada') FROM c2;
SELECT teste.erro(format($$CALL sp_registrar_pagamento(%s, 10, 'credito', %s, 13)$$, os_id, atendente_id), '23514', 'parcelas acima de 12 são rejeitadas') FROM c2;
SELECT teste.erro(format($$CALL sp_registrar_pagamento(%s, 10, 'pix', %s, 3)$$, os_id, atendente_id), '23514', 'parcelamento só é aceito no crédito') FROM c2;

DO $t$
DECLARE
    c    record;
    v_id bigint;
BEGIN
    SELECT * INTO c FROM c2;
    CALL sp_atualizar_status_os(c.os_id, 'em_andamento');
    CALL sp_atualizar_status_os(c.os_id, 'concluida');
    PERFORM teste.ok((SELECT concluida_em IS NOT NULL FROM ordens_servico WHERE id = c.os_id), 'concluida_em é preenchida');
    PERFORM teste.erro(format('CALL sp_adicionar_peca_os(%s, %s, 1)', c.os_id, c.peca_id), 'P0001', 'OS concluída não aceita peças');
    PERFORM teste.erro(format($$CALL sp_atualizar_status_os(%s, 'entregue')$$, c.os_id), 'P0001', 'entrega exige OS quitada');

    -- retrabalho: concluida -> em_andamento limpa concluida_em
    CALL sp_atualizar_status_os(c.os_id, 'em_andamento');
    PERFORM teste.ok((SELECT concluida_em IS NULL FROM ordens_servico WHERE id = c.os_id), 'retrabalho (concluida -> em_andamento) limpa concluida_em');
    CALL sp_atualizar_status_os(c.os_id, 'concluida');

    CALL sp_registrar_pagamento(c.os_id, 50.00, 'credito', c.atendente_id, 2, NULL, v_id);
    CALL sp_atualizar_status_os(c.os_id, 'entregue');
    PERFORM teste.igual((SELECT status FROM ordens_servico WHERE id = c.os_id)::text, 'entregue', 'OS quitada pode ser entregue');
    PERFORM teste.ok((SELECT entregue_em IS NOT NULL FROM ordens_servico WHERE id = c.os_id), 'entregue_em é preenchida');
    PERFORM teste.erro(format($$CALL sp_atualizar_status_os(%s, 'em_andamento')$$, c.os_id), 'P0001', 'OS entregue é estado final');
END $t$;

ROLLBACK;
