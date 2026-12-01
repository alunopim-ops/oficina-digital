-- =============================================================================
-- Funções de apoio aos testes (schema "teste", só existe no banco de teste).
-- Cada asserção bem-sucedida emite NOTICE "ok - ...". Uma falha levanta
-- exceção "FALHOU - ..." e, com ON_ERROR_STOP, interrompe o arquivo.
-- =============================================================================
\set ON_ERROR_STOP on
SET client_min_messages = warning;

DROP SCHEMA IF EXISTS teste CASCADE;
CREATE SCHEMA teste;
GRANT USAGE ON SCHEMA teste TO PUBLIC;
CREATE SEQUENCE teste.seq START 200000001;
GRANT USAGE ON SEQUENCE teste.seq TO PUBLIC;

CREATE FUNCTION teste.ok(p_condicao boolean, p_descricao text)
RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    IF p_condicao IS TRUE THEN
        RAISE NOTICE 'ok - %', p_descricao;
    ELSE
        RAISE EXCEPTION 'FALHOU - % (condição: %)', p_descricao, coalesce(p_condicao::text, 'NULL');
    END IF;
END $$;

CREATE FUNCTION teste.igual(p_obtido anycompatible, p_esperado anycompatible, p_descricao text)
RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    IF p_obtido IS NOT DISTINCT FROM p_esperado THEN
        RAISE NOTICE 'ok - % (= %)', p_descricao, coalesce(p_obtido::text, 'NULL');
    ELSE
        RAISE EXCEPTION 'FALHOU - %: esperado %, obtido %', p_descricao,
            coalesce(p_esperado::text, 'NULL'), coalesce(p_obtido::text, 'NULL');
    END IF;
END $$;

-- Executa p_sql e exige que falhe com o SQLSTATE informado. O bloco interno é
-- uma subtransação: o efeito do comando que falhou é desfeito.
CREATE FUNCTION teste.erro(p_sql text, p_sqlstate text, p_descricao text)
RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    BEGIN
        EXECUTE p_sql;
    EXCEPTION WHEN OTHERS THEN
        IF SQLSTATE = p_sqlstate THEN
            RAISE NOTICE 'ok - % [% %]', p_descricao, SQLSTATE, SQLERRM;
            RETURN;
        END IF;
        RAISE EXCEPTION 'FALHOU - %: esperado SQLSTATE %, obtido % (%)', p_descricao, p_sqlstate, SQLSTATE, SQLERRM;
    END;
    RAISE EXCEPTION 'FALHOU - %: esperado erro %, mas o comando foi executado', p_descricao, p_sqlstate;
END $$;

-- Gera um CPF válido a partir de um número base (9 dígitos).
CREATE FUNCTION teste.cpf(p_base bigint)
RETURNS text LANGUAGE plpgsql IMMUTABLE AS $$
DECLARE
    b text := lpad((p_base % 1000000000)::text, 9, '0');
    s integer;
    r integer;
    i integer;
BEGIN
    s := 0;
    FOR i IN 1..9 LOOP s := s + substr(b, i, 1)::integer * (11 - i); END LOOP;
    r := (s * 10) % 11; IF r = 10 THEN r := 0; END IF;
    b := b || r;
    s := 0;
    FOR i IN 1..10 LOOP s := s + substr(b, i, 1)::integer * (12 - i); END LOOP;
    r := (s * 10) % 11; IF r = 10 THEN r := 0; END IF;
    RETURN b || r;
END $$;

-- Menor tempo de execução (ms) de p_sql em p_vezes execuções, via EXPLAIN ANALYZE.
CREATE FUNCTION teste.tempo_ms(p_sql text, p_vezes integer DEFAULT 5)
RETURNS numeric LANGUAGE plpgsql AS $$
DECLARE
    v_plano json;
    v_min   numeric;
    v_t     numeric;
BEGIN
    FOR i IN 1..p_vezes LOOP
        EXECUTE 'EXPLAIN (ANALYZE, FORMAT JSON) ' || p_sql INTO v_plano;
        v_t := (v_plano -> 0 ->> 'Execution Time')::numeric;
        v_min := least(coalesce(v_min, v_t), v_t);
    END LOOP;
    RETURN v_min;
END $$;

-- Plano (texto JSON) de p_sql, sem executar.
CREATE FUNCTION teste.plano(p_sql text)
RETURNS text LANGUAGE plpgsql AS $$
DECLARE
    v_plano json;
BEGIN
    EXECUTE 'EXPLAIN (FORMAT JSON) ' || p_sql INTO v_plano;
    RETURN v_plano::text;
END $$;

-- Cria um cenário isolado: mecânico, atendente, cliente, veículo (km 1000),
-- peça (estoque/mínimo configuráveis) e uma OS aberta com o mecânico.
CREATE FUNCTION teste.novo_cenario(p_estoque integer DEFAULT 10, p_minimo integer DEFAULT 2)
RETURNS TABLE (mecanico_id bigint, atendente_id bigint, cliente_id bigint, veiculo_id bigint,
               peca_id bigint, preco numeric, os_id bigint)
LANGUAGE plpgsql AS $$
#variable_conflict use_variable
DECLARE
    n   bigint := nextval('teste.seq');
    h   text   := 'PBKDF2-SHA256$210000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=';
BEGIN
    INSERT INTO usuarios (nome, email, senha_hash, perfil)
    VALUES ('Mecânico Teste ' || n, 'mec' || n || '@teste.local', h, 'mecanico')
    RETURNING id INTO mecanico_id;

    INSERT INTO usuarios (nome, email, senha_hash, perfil)
    VALUES ('Atendente Teste ' || n, 'atd' || n || '@teste.local', h, 'atendente')
    RETURNING id INTO atendente_id;

    INSERT INTO clientes (nome, tipo_pessoa, documento)
    VALUES ('Cliente Teste ' || n, 'F', teste.cpf(n))
    RETURNING id INTO cliente_id;

    INSERT INTO veiculos (cliente_id, placa, marca, modelo, km)
    VALUES (cliente_id, 'TST' || lpad((n % 10000)::text, 4, '0'), 'Fiat', 'Argo', 1000)
    RETURNING id INTO veiculo_id;

    INSERT INTO pecas (codigo, nome, preco_custo, preco_venda, estoque, estoque_minimo)
    VALUES ('TST-' || n, 'Peça de teste ' || n, 10.00, 25.00, p_estoque, p_minimo)
    RETURNING id, preco_venda INTO peca_id, preco;

    INSERT INTO ordens_servico (cliente_id, veiculo_id, mecanico_id, km_entrada, descricao_problema)
    VALUES (cliente_id, veiculo_id, mecanico_id, 1000, 'Problema de teste')
    RETURNING id INTO os_id;

    RETURN NEXT;
END $$;
