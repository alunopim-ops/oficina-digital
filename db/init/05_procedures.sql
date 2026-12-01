-- =============================================================================
-- Oficina Digital — 05: procedures de negócio
-- Ordem de travamento (evita deadlock): ordens_servico -> itens_peca_os -> pecas.
-- Códigos de erro: P0001 = regra de negócio (HTTP 400); P0002 = não encontrado (HTTP 404).
-- =============================================================================
SET ROLE oficina_dono;

-- -----------------------------------------------------------------------------
-- Credenciais para o login. A API não tem SELECT na coluna senha_hash: o hash só
-- sai por esta função, uma linha por vez e pelo e-mail exato.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION fn_credenciais_usuario(p_email text)
RETURNS TABLE (id bigint, nome varchar, email varchar, perfil varchar, ativo boolean, senha_hash text)
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
    SELECT u.id, u.nome, u.email, u.perfil, u.ativo, u.senha_hash
      FROM usuarios u
     WHERE u.email = lower(btrim(p_email));
$$;

-- -----------------------------------------------------------------------------
-- Adiciona peça à OS e baixa o estoque (linhas da OS e da peça travadas)
-- -----------------------------------------------------------------------------
CREATE OR REPLACE PROCEDURE sp_adicionar_peca_os(p_os_id bigint, p_peca_id bigint, p_quantidade integer)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
DECLARE
    v_status  text;
    v_estoque integer;
    v_preco   numeric(12,2);
    v_ativo   boolean;
    v_nome    text;
BEGIN
    IF p_quantidade IS NULL OR p_quantidade <= 0 THEN
        RAISE EXCEPTION 'A quantidade deve ser maior que zero' USING ERRCODE = 'P0001';
    END IF;

    SELECT status INTO v_status FROM ordens_servico WHERE id = p_os_id FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Ordem de serviço % não encontrada', p_os_id USING ERRCODE = 'P0002';
    END IF;
    IF NOT fn_os_editavel(v_status) THEN
        RAISE EXCEPTION 'A OS % está com status "%" e não aceita peças', p_os_id, v_status
            USING ERRCODE = 'P0001';
    END IF;

    SELECT estoque, preco_venda, ativo, nome
      INTO v_estoque, v_preco, v_ativo, v_nome
      FROM pecas
     WHERE id = p_peca_id
       FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Peça % não encontrada', p_peca_id USING ERRCODE = 'P0002';
    END IF;
    IF NOT v_ativo THEN
        RAISE EXCEPTION 'A peça "%" está inativa', v_nome USING ERRCODE = 'P0001';
    END IF;
    IF v_estoque < p_quantidade THEN
        RAISE EXCEPTION 'Estoque insuficiente para "%": disponível %, solicitado %',
            v_nome, v_estoque, p_quantidade
            USING ERRCODE = 'P0001';
    END IF;

    UPDATE pecas SET estoque = estoque - p_quantidade WHERE id = p_peca_id;

    -- Mesma peça na mesma OS acumula a quantidade (mantém o preço do primeiro lançamento).
    INSERT INTO itens_peca_os (os_id, peca_id, quantidade, valor_unitario)
    VALUES (p_os_id, p_peca_id, p_quantidade, v_preco)
    ON CONFLICT ON CONSTRAINT uq_itens_peca_os
    DO UPDATE SET quantidade = itens_peca_os.quantidade + EXCLUDED.quantidade;
END
$$;

-- -----------------------------------------------------------------------------
-- Remove peça da OS (toda ou parte) e devolve ao estoque
-- p_quantidade NULL remove o item inteiro.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE PROCEDURE sp_remover_peca_os(p_os_id bigint, p_peca_id bigint, p_quantidade integer DEFAULT NULL)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
DECLARE
    v_status  text;
    v_item_id bigint;
    v_qtd     integer;
    v_remover integer;
BEGIN
    SELECT status INTO v_status FROM ordens_servico WHERE id = p_os_id FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Ordem de serviço % não encontrada', p_os_id USING ERRCODE = 'P0002';
    END IF;
    IF NOT fn_os_editavel(v_status) THEN
        RAISE EXCEPTION 'A OS % está com status "%" e não permite remover peças', p_os_id, v_status
            USING ERRCODE = 'P0001';
    END IF;

    SELECT id, quantidade INTO v_item_id, v_qtd
      FROM itens_peca_os
     WHERE os_id = p_os_id AND peca_id = p_peca_id
       FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'A peça % não está lançada na OS %', p_peca_id, p_os_id USING ERRCODE = 'P0002';
    END IF;

    v_remover := coalesce(p_quantidade, v_qtd);
    IF v_remover <= 0 OR v_remover > v_qtd THEN
        RAISE EXCEPTION 'Quantidade a remover inválida: % (lançado na OS: %)', v_remover, v_qtd
            USING ERRCODE = 'P0001';
    END IF;

    PERFORM 1 FROM pecas WHERE id = p_peca_id FOR UPDATE;

    IF v_remover = v_qtd THEN
        DELETE FROM itens_peca_os WHERE id = v_item_id;
    ELSE
        UPDATE itens_peca_os SET quantidade = quantidade - v_remover WHERE id = v_item_id;
    END IF;

    UPDATE pecas SET estoque = estoque + v_remover WHERE id = p_peca_id;
END
$$;

-- -----------------------------------------------------------------------------
-- Entrada de estoque (compra/reposição). A API não altera pecas.estoque direto.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE PROCEDURE sp_entrada_estoque(p_peca_id bigint, p_quantidade integer)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
BEGIN
    IF p_quantidade IS NULL OR p_quantidade <= 0 OR p_quantidade > 100000 THEN
        RAISE EXCEPTION 'A quantidade de entrada deve estar entre 1 e 100000' USING ERRCODE = 'P0001';
    END IF;

    UPDATE pecas SET estoque = estoque + p_quantidade WHERE id = p_peca_id;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Peça % não encontrada', p_peca_id USING ERRCODE = 'P0002';
    END IF;
END
$$;

-- -----------------------------------------------------------------------------
-- Registra pagamento; devolve o id gerado em INOUT p_id.
-- O trigger valida_pagamento garante que o valor não ultrapassa o saldo.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE PROCEDURE sp_registrar_pagamento(
    p_os_id      bigint,
    p_valor      numeric,
    p_forma      text,
    p_usuario_id bigint,
    p_parcelas   integer DEFAULT 1,
    p_observacao text    DEFAULT NULL,
    INOUT p_id   bigint  DEFAULT NULL)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
BEGIN
    INSERT INTO pagamentos (os_id, valor, forma, parcelas, registrado_por, observacao)
    VALUES (p_os_id, p_valor, p_forma, coalesce(p_parcelas, 1), p_usuario_id, p_observacao)
    RETURNING id INTO p_id;
END
$$;

-- -----------------------------------------------------------------------------
-- Atualiza o status da OS aceitando só transições válidas.
--  * cancelar devolve ao estoque todas as peças lançadas (OS com pagamento não cancela);
--  * entregar exige a OS quitada.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE PROCEDURE sp_atualizar_status_os(p_os_id bigint, p_novo_status text)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
DECLARE
    v_status text;
    v_total  numeric(12,2);
    v_pago   numeric(12,2);
BEGIN
    SELECT status, valor_total INTO v_status, v_total
      FROM ordens_servico
     WHERE id = p_os_id
       FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Ordem de serviço % não encontrada', p_os_id USING ERRCODE = 'P0002';
    END IF;

    IF p_novo_status IS NULL OR p_novo_status NOT IN
       ('aberta', 'em_andamento', 'aguardando_peca', 'concluida', 'entregue', 'cancelada') THEN
        RAISE EXCEPTION 'Status inválido: %', coalesce(p_novo_status, '(vazio)') USING ERRCODE = 'P0001';
    END IF;

    IF NOT fn_transicao_status_valida(v_status, p_novo_status) THEN
        RAISE EXCEPTION 'Transição de status inválida: % -> %', v_status, p_novo_status
            USING ERRCODE = 'P0001';
    END IF;

    SELECT coalesce(sum(valor), 0) INTO v_pago FROM pagamentos WHERE os_id = p_os_id;

    IF p_novo_status = 'cancelada' THEN
        IF v_pago > 0 THEN
            RAISE EXCEPTION 'A OS % possui pagamentos (R$ %) e não pode ser cancelada', p_os_id, v_pago
                USING ERRCODE = 'P0001';
        END IF;

        -- Trava as peças em ordem de id antes de devolver o estoque.
        PERFORM 1
           FROM pecas
          WHERE id IN (SELECT peca_id FROM itens_peca_os WHERE os_id = p_os_id)
          ORDER BY id
            FOR UPDATE;

        UPDATE pecas p
           SET estoque = p.estoque + i.quantidade
          FROM itens_peca_os i
         WHERE i.os_id = p_os_id
           AND i.peca_id = p.id;

    ELSIF p_novo_status = 'entregue' AND v_pago < v_total THEN
        RAISE EXCEPTION 'A OS % só pode ser entregue após a quitação (saldo: R$ %)', p_os_id, v_total - v_pago
            USING ERRCODE = 'P0001';
    END IF;

    UPDATE ordens_servico
       SET status       = p_novo_status,
           concluida_em = CASE WHEN p_novo_status = 'concluida'    THEN now()
                               WHEN p_novo_status = 'em_andamento' THEN NULL
                               ELSE concluida_em END,
           entregue_em  = CASE WHEN p_novo_status = 'entregue'  THEN now() ELSE entregue_em END,
           cancelada_em = CASE WHEN p_novo_status = 'cancelada' THEN now() ELSE cancelada_em END
     WHERE id = p_os_id;
END
$$;
