-- =============================================================================
-- Oficina Digital — 04: funções de trigger e triggers
-- Funções marcadas SECURITY DEFINER rodam como oficina_dono; isso permite que a
-- API (oficina_app) dispare regras que gravam em tabelas onde ela não tem
-- privilégio direto (auditoria, alertas, totais da OS).
-- =============================================================================
SET ROLE oficina_dono;

-- -----------------------------------------------------------------------------
-- atualizado_em: carimba a data da última alteração
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION fn_atualizado_em()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    NEW.atualizado_em := now();
    RETURN NEW;
END
$$;

CREATE TRIGGER trg_usuarios_atualizado_em         BEFORE UPDATE ON usuarios         FOR EACH ROW EXECUTE FUNCTION fn_atualizado_em();
CREATE TRIGGER trg_clientes_atualizado_em         BEFORE UPDATE ON clientes         FOR EACH ROW EXECUTE FUNCTION fn_atualizado_em();
CREATE TRIGGER trg_veiculos_atualizado_em         BEFORE UPDATE ON veiculos         FOR EACH ROW EXECUTE FUNCTION fn_atualizado_em();
CREATE TRIGGER trg_pecas_atualizado_em            BEFORE UPDATE ON pecas            FOR EACH ROW EXECUTE FUNCTION fn_atualizado_em();
CREATE TRIGGER trg_os_90_atualizado_em            BEFORE UPDATE ON ordens_servico   FOR EACH ROW EXECUTE FUNCTION fn_atualizado_em();
CREATE TRIGGER trg_itens_servico_atualizado_em    BEFORE UPDATE ON itens_servico_os FOR EACH ROW EXECUTE FUNCTION fn_atualizado_em();
CREATE TRIGGER trg_itens_peca_atualizado_em       BEFORE UPDATE ON itens_peca_os    FOR EACH ROW EXECUTE FUNCTION fn_atualizado_em();

-- -----------------------------------------------------------------------------
-- km_veiculo: a quilometragem nunca diminui
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION fn_km_veiculo()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF NEW.km < OLD.km THEN
        RAISE EXCEPTION 'A quilometragem do veículo % não pode diminuir (atual: % km, informada: % km)',
            OLD.placa, OLD.km, NEW.km
            USING ERRCODE = 'P0001';
    END IF;
    RETURN NEW;
END
$$;

CREATE TRIGGER trg_veiculos_km_veiculo
    BEFORE UPDATE OF km ON veiculos
    FOR EACH ROW EXECUTE FUNCTION fn_km_veiculo();

-- -----------------------------------------------------------------------------
-- estoque_baixo: abre alerta quando estoque <= mínimo; resolve quando repõe
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION fn_estoque_baixo()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
BEGIN
    IF NEW.ativo AND NEW.estoque <= NEW.estoque_minimo THEN
        INSERT INTO alertas_estoque (peca_id, estoque_no_alerta, estoque_minimo)
        VALUES (NEW.id, NEW.estoque, NEW.estoque_minimo)
        ON CONFLICT (peca_id) WHERE resolvido_em IS NULL
        DO UPDATE SET estoque_no_alerta = EXCLUDED.estoque_no_alerta,
                      estoque_minimo    = EXCLUDED.estoque_minimo;
    ELSE
        UPDATE alertas_estoque
           SET resolvido_em = now()
         WHERE peca_id = NEW.id
           AND resolvido_em IS NULL;
    END IF;
    RETURN NULL;
END
$$;

CREATE TRIGGER trg_pecas_estoque_baixo
    AFTER INSERT OR UPDATE OF estoque, estoque_minimo, ativo ON pecas
    FOR EACH ROW EXECUTE FUNCTION fn_estoque_baixo();

-- -----------------------------------------------------------------------------
-- Ordem de serviço: preparação na abertura
--  * o veículo precisa pertencer ao cliente;
--  * a OS nasce sempre 'aberta' e zerada;
--  * o km de entrada atualiza o veículo (e o trigger km_veiculo barra redução).
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION fn_os_preparar_insercao()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
DECLARE
    v_cliente bigint;
BEGIN
    SELECT cliente_id INTO v_cliente
      FROM veiculos
     WHERE id = NEW.veiculo_id
       FOR UPDATE;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Veículo % não encontrado', NEW.veiculo_id USING ERRCODE = 'P0002';
    END IF;
    IF v_cliente <> NEW.cliente_id THEN
        RAISE EXCEPTION 'O veículo % não pertence ao cliente %', NEW.veiculo_id, NEW.cliente_id
            USING ERRCODE = 'P0001';
    END IF;

    NEW.status         := 'aberta';
    NEW.valor_servicos := 0;
    NEW.valor_pecas    := 0;
    NEW.desconto       := 0;
    NEW.aberta_em      := now();
    NEW.concluida_em   := NULL;
    NEW.entregue_em    := NULL;
    NEW.cancelada_em   := NULL;

    UPDATE veiculos
       SET km = NEW.km_entrada
     WHERE id = NEW.veiculo_id
       AND km IS DISTINCT FROM NEW.km_entrada;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_os_10_preparar_insercao
    BEFORE INSERT ON ordens_servico
    FOR EACH ROW EXECUTE FUNCTION fn_os_preparar_insercao();

-- Responsável técnico precisa ser um mecânico ativo.
CREATE OR REPLACE FUNCTION fn_os_valida_mecanico()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
BEGIN
    IF NEW.mecanico_id IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM usuarios
         WHERE id = NEW.mecanico_id AND perfil = 'mecanico' AND ativo
    ) THEN
        RAISE EXCEPTION 'O responsável técnico (usuário %) precisa ser um mecânico ativo', NEW.mecanico_id
            USING ERRCODE = 'P0001';
    END IF;
    RETURN NEW;
END
$$;

CREATE TRIGGER trg_os_20_valida_mecanico
    BEFORE INSERT OR UPDATE OF mecanico_id ON ordens_servico
    FOR EACH ROW EXECUTE FUNCTION fn_os_valida_mecanico();

-- O total da OS não pode ficar abaixo do que já foi pago (desconto ou remoção de itens).
CREATE OR REPLACE FUNCTION fn_os_total_cobre_pagamentos()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
DECLARE
    v_novo_total numeric(12,2) := NEW.valor_servicos + NEW.valor_pecas - NEW.desconto;
    v_pago       numeric(12,2);
BEGIN
    -- Total negativo (desconto maior que serviços + peças) é barrado pelo CHECK
    -- ck_os_desconto, com a mensagem adequada; aqui só interessa o caso "abaixo do pago".
    IF v_novo_total >= 0 AND v_novo_total < OLD.valor_servicos + OLD.valor_pecas - OLD.desconto THEN
        SELECT coalesce(sum(valor), 0) INTO v_pago FROM pagamentos WHERE os_id = NEW.id;
        IF v_novo_total < v_pago THEN
            RAISE EXCEPTION 'O total da OS % (R$ %) ficaria menor que o valor já pago (R$ %)',
                NEW.id, v_novo_total, v_pago
                USING ERRCODE = 'P0001';
        END IF;
    END IF;
    RETURN NEW;
END
$$;

CREATE TRIGGER trg_os_30_total_cobre_pagamentos
    BEFORE UPDATE OF valor_servicos, valor_pecas, desconto ON ordens_servico
    FOR EACH ROW EXECUTE FUNCTION fn_os_total_cobre_pagamentos();

-- -----------------------------------------------------------------------------
-- Itens da OS: só podem mudar enquanto a OS está em aberto/andamento/aguardando
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION fn_itens_os_editavel()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
DECLARE
    v_os     bigint;
    v_status text;
BEGIN
    IF TG_OP = 'DELETE' THEN
        v_os := OLD.os_id;
    ELSE
        v_os := NEW.os_id;
    END IF;

    IF TG_OP = 'UPDATE' AND NEW.os_id <> OLD.os_id THEN
        RAISE EXCEPTION 'Não é permitido mover itens entre ordens de serviço' USING ERRCODE = 'P0001';
    END IF;

    -- FOR UPDATE serializa alterações concorrentes de itens e de status da mesma OS.
    SELECT status INTO v_status FROM ordens_servico WHERE id = v_os FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Ordem de serviço % não encontrada', v_os USING ERRCODE = 'P0002';
    END IF;
    IF NOT fn_os_editavel(v_status) THEN
        RAISE EXCEPTION 'A OS % está com status "%" e não aceita alteração de itens', v_os, v_status
            USING ERRCODE = 'P0001';
    END IF;

    IF TG_OP = 'DELETE' THEN
        RETURN OLD;
    END IF;
    RETURN NEW;
END
$$;

CREATE TRIGGER trg_itens_servico_editavel
    BEFORE INSERT OR UPDATE OR DELETE ON itens_servico_os
    FOR EACH ROW EXECUTE FUNCTION fn_itens_os_editavel();
CREATE TRIGGER trg_itens_peca_editavel
    BEFORE INSERT OR UPDATE OR DELETE ON itens_peca_os
    FOR EACH ROW EXECUTE FUNCTION fn_itens_os_editavel();

-- Recalcula valor_servicos / valor_pecas da OS a partir dos itens.
CREATE OR REPLACE FUNCTION fn_recalcular_totais_os()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
DECLARE
    v_os bigint;
BEGIN
    IF TG_OP = 'DELETE' THEN
        v_os := OLD.os_id;
    ELSE
        v_os := NEW.os_id;
    END IF;

    IF TG_TABLE_NAME = 'itens_servico_os' THEN
        UPDATE ordens_servico
           SET valor_servicos = (SELECT coalesce(sum(subtotal), 0) FROM itens_servico_os WHERE os_id = v_os)
         WHERE id = v_os;
    ELSE
        UPDATE ordens_servico
           SET valor_pecas = (SELECT coalesce(sum(subtotal), 0) FROM itens_peca_os WHERE os_id = v_os)
         WHERE id = v_os;
    END IF;
    RETURN NULL;
END
$$;

CREATE TRIGGER trg_itens_servico_recalcular
    AFTER INSERT OR UPDATE OR DELETE ON itens_servico_os
    FOR EACH ROW EXECUTE FUNCTION fn_recalcular_totais_os();
CREATE TRIGGER trg_itens_peca_recalcular
    AFTER INSERT OR UPDATE OR DELETE ON itens_peca_os
    FOR EACH ROW EXECUTE FUNCTION fn_recalcular_totais_os();

-- -----------------------------------------------------------------------------
-- valida_pagamento: o pagamento não pode ultrapassar o saldo da OS
-- A linha da OS é travada (FOR UPDATE), o que serializa pagamentos concorrentes.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION fn_valida_pagamento()
RETURNS trigger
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
     WHERE id = NEW.os_id
       FOR UPDATE;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Ordem de serviço % não encontrada', NEW.os_id USING ERRCODE = 'P0002';
    END IF;
    IF v_status = 'cancelada' THEN
        RAISE EXCEPTION 'Não é possível registrar pagamento na OS % porque ela está cancelada', NEW.os_id
            USING ERRCODE = 'P0001';
    END IF;

    SELECT coalesce(sum(valor), 0) INTO v_pago FROM pagamentos WHERE os_id = NEW.os_id;

    IF NEW.valor > v_total - v_pago THEN
        RAISE EXCEPTION 'O pagamento de R$ % ultrapassa o saldo da OS % (R$ %)',
            NEW.valor, NEW.os_id, v_total - v_pago
            USING ERRCODE = 'P0001';
    END IF;
    RETURN NEW;
END
$$;

CREATE TRIGGER trg_pagamentos_valida_pagamento
    BEFORE INSERT ON pagamentos
    FOR EACH ROW EXECUTE FUNCTION fn_valida_pagamento();

-- -----------------------------------------------------------------------------
-- auditoria: registra INSERT/UPDATE/DELETE com o usuário da aplicação
-- O usuário vem de set_config('app.usuario', ..., true), feito pela API em cada
-- transação. senha_hash nunca é gravado na auditoria.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION fn_auditoria()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
DECLARE
    v_antigo jsonb;
    v_novo   jsonb;
BEGIN
    -- Hashes de senha e de PIN nunca vão para a auditoria.
    IF TG_OP IN ('UPDATE', 'DELETE') THEN
        v_antigo := to_jsonb(OLD) - 'senha_hash' - 'pin_hash';
    END IF;
    IF TG_OP IN ('INSERT', 'UPDATE') THEN
        v_novo := to_jsonb(NEW) - 'senha_hash' - 'pin_hash';
    END IF;

    -- UPDATE que não alterou nada além de atualizado_em não gera registro.
    IF TG_OP = 'UPDATE' AND (v_antigo - 'atualizado_em') = (v_novo - 'atualizado_em') THEN
        RETURN NULL;
    END IF;

    INSERT INTO auditoria (tabela, operacao, registro_id, usuario_app, dados_antigos, dados_novos)
    VALUES (TG_TABLE_NAME,
            left(TG_OP, 1),
            (coalesce(v_novo, v_antigo) ->> 'id')::bigint,
            nullif(current_setting('app.usuario', true), ''),
            v_antigo,
            v_novo);
    RETURN NULL;
END
$$;

CREATE TRIGGER trg_usuarios_auditoria       AFTER INSERT OR UPDATE OR DELETE ON usuarios         FOR EACH ROW EXECUTE FUNCTION fn_auditoria();
CREATE TRIGGER trg_clientes_auditoria       AFTER INSERT OR UPDATE OR DELETE ON clientes         FOR EACH ROW EXECUTE FUNCTION fn_auditoria();
CREATE TRIGGER trg_veiculos_auditoria       AFTER INSERT OR UPDATE OR DELETE ON veiculos         FOR EACH ROW EXECUTE FUNCTION fn_auditoria();
CREATE TRIGGER trg_pecas_auditoria          AFTER INSERT OR UPDATE OR DELETE ON pecas            FOR EACH ROW EXECUTE FUNCTION fn_auditoria();
CREATE TRIGGER trg_os_auditoria             AFTER INSERT OR UPDATE OR DELETE ON ordens_servico   FOR EACH ROW EXECUTE FUNCTION fn_auditoria();
CREATE TRIGGER trg_itens_servico_auditoria  AFTER INSERT OR UPDATE OR DELETE ON itens_servico_os FOR EACH ROW EXECUTE FUNCTION fn_auditoria();
CREATE TRIGGER trg_itens_peca_auditoria     AFTER INSERT OR UPDATE OR DELETE ON itens_peca_os    FOR EACH ROW EXECUTE FUNCTION fn_auditoria();
CREATE TRIGGER trg_pagamentos_auditoria     AFTER INSERT OR UPDATE OR DELETE ON pagamentos       FOR EACH ROW EXECUTE FUNCTION fn_auditoria();

-- Auditoria somente de inserção: bloqueia UPDATE, DELETE e TRUNCATE para todos,
-- inclusive o dono da tabela (a falta de privilégio já barra a API).
CREATE OR REPLACE FUNCTION fn_auditoria_imutavel()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    RAISE EXCEPTION 'A tabela de auditoria é somente de inserção (% bloqueado)', TG_OP
        USING ERRCODE = 'P0001';
END
$$;

CREATE TRIGGER trg_auditoria_imutavel
    BEFORE UPDATE OR DELETE ON auditoria
    FOR EACH ROW EXECUTE FUNCTION fn_auditoria_imutavel();
CREATE TRIGGER trg_auditoria_sem_truncate
    BEFORE TRUNCATE ON auditoria
    FOR EACH STATEMENT EXECUTE FUNCTION fn_auditoria_imutavel();
