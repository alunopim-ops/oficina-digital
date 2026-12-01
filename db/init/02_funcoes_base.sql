-- =============================================================================
-- Oficina Digital — 02: funções de apoio usadas por restrições CHECK e regras
-- =============================================================================
SET ROLE oficina_dono;

-- Valida CPF (tipo 'F') ou CNPJ (tipo 'J') pelos dígitos verificadores.
-- O CNPJ aceita o formato alfanumérico (IN RFB 2.229/2024, em vigor desde 07/2026):
-- 12 posições [A-Z0-9] + 2 dígitos verificadores numéricos; cada caractere vale
-- (código ASCII - 48), o que mantém compatibilidade com o CNPJ só numérico.
CREATE OR REPLACE FUNCTION fn_documento_valido(p_tipo char, p_doc text)
RETURNS boolean
LANGUAGE plpgsql IMMUTABLE STRICT PARALLEL SAFE
AS $$
DECLARE
    v_soma   integer;
    v_resto  integer;
    v_dv     integer;
    i        integer;
    v_pesos1 integer[] := ARRAY[5,4,3,2,9,8,7,6,5,4,3,2];
    v_pesos2 integer[] := ARRAY[6,5,4,3,2,9,8,7,6,5,4,3,2];
BEGIN
    IF p_tipo = 'F' THEN
        IF p_doc !~ '^[0-9]{11}$' OR p_doc = repeat(substr(p_doc, 1, 1), 11) THEN
            RETURN false;
        END IF;
        v_soma := 0;
        FOR i IN 1..9 LOOP
            v_soma := v_soma + substr(p_doc, i, 1)::integer * (11 - i);
        END LOOP;
        v_resto := (v_soma * 10) % 11;
        IF v_resto = 10 THEN v_resto := 0; END IF;
        IF v_resto <> substr(p_doc, 10, 1)::integer THEN
            RETURN false;
        END IF;
        v_soma := 0;
        FOR i IN 1..10 LOOP
            v_soma := v_soma + substr(p_doc, i, 1)::integer * (12 - i);
        END LOOP;
        v_resto := (v_soma * 10) % 11;
        IF v_resto = 10 THEN v_resto := 0; END IF;
        RETURN v_resto = substr(p_doc, 11, 1)::integer;

    ELSIF p_tipo = 'J' THEN
        IF p_doc !~ '^[A-Z0-9]{12}[0-9]{2}$' OR p_doc = repeat(substr(p_doc, 1, 1), 14) THEN
            RETURN false;
        END IF;
        v_soma := 0;
        FOR i IN 1..12 LOOP
            v_soma := v_soma + (ascii(substr(p_doc, i, 1)) - 48) * v_pesos1[i];
        END LOOP;
        v_resto := v_soma % 11;
        v_dv := CASE WHEN v_resto < 2 THEN 0 ELSE 11 - v_resto END;
        IF v_dv <> substr(p_doc, 13, 1)::integer THEN
            RETURN false;
        END IF;
        v_soma := 0;
        FOR i IN 1..13 LOOP
            v_soma := v_soma + (ascii(substr(p_doc, i, 1)) - 48) * v_pesos2[i];
        END LOOP;
        v_resto := v_soma % 11;
        v_dv := CASE WHEN v_resto < 2 THEN 0 ELSE 11 - v_resto END;
        RETURN v_dv = substr(p_doc, 14, 1)::integer;
    END IF;

    RETURN false;
END
$$;

-- Status em que a OS ainda aceita alteração de itens (serviços e peças).
CREATE OR REPLACE FUNCTION fn_os_editavel(p_status text)
RETURNS boolean
LANGUAGE sql IMMUTABLE PARALLEL SAFE
AS $$
    SELECT coalesce(p_status IN ('aberta', 'em_andamento', 'aguardando_peca'), false);
$$;

-- Máquina de estados da OS. Qualquer par fora desta tabela é rejeitado.
--   aberta          -> em_andamento | cancelada
--   em_andamento    -> aguardando_peca | concluida | cancelada
--   aguardando_peca -> em_andamento | cancelada
--   concluida       -> entregue | em_andamento (retrabalho)
--   entregue, cancelada: estados finais
CREATE OR REPLACE FUNCTION fn_transicao_status_valida(p_de text, p_para text)
RETURNS boolean
LANGUAGE sql IMMUTABLE PARALLEL SAFE
AS $$
    SELECT coalesce(
        CASE p_de
            WHEN 'aberta'          THEN p_para IN ('em_andamento', 'cancelada')
            WHEN 'em_andamento'    THEN p_para IN ('aguardando_peca', 'concluida', 'cancelada')
            WHEN 'aguardando_peca' THEN p_para IN ('em_andamento', 'cancelada')
            WHEN 'concluida'       THEN p_para IN ('entregue', 'em_andamento')
            ELSE false
        END, false);
$$;
