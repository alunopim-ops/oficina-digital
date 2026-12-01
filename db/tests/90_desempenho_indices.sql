-- =============================================================================
-- Medição do ganho dos índices com EXPLAIN ANALYZE
--  1. Busca de cliente por nome (ILIKE '%termo%')  -> GIN pg_trgm
--  2. Busca de peça por nome                        -> GIN pg_trgm
--  3. OS abertas de um mecânico (app do mecânico)   -> B-tree (status, mecanico_id)
-- Cada consulta roda 5 vezes com e sem índice; vale o menor tempo.
-- Tudo dentro de uma transação desfeita no final.
-- =============================================================================
\set ON_ERROR_STOP on
BEGIN;

-- Carga rápida: auditoria desligada só nesta transação (o ROLLBACK desfaz).
ALTER TABLE clientes       DISABLE TRIGGER trg_clientes_auditoria;
ALTER TABLE pecas          DISABLE TRIGGER trg_pecas_auditoria;
ALTER TABLE veiculos       DISABLE TRIGGER trg_veiculos_auditoria;
ALTER TABLE ordens_servico DISABLE TRIGGER trg_os_auditoria;

-- 50.000 clientes com nomes combinados + 25 com sobrenome raro.
INSERT INTO clientes (nome, tipo_pessoa, documento)
SELECT (ARRAY['Ana','Bruno','Carla','Diego','Elaine','Fábio','Gabriela','Hugo','Isabel','João',
              'Karina','Lucas','Marta','Nelson','Olívia','Paulo','Queila','Rafael','Sônia','Tiago'])[1 + g % 20]
       || ' ' ||
       (ARRAY['Silva','Santos','Oliveira','Souza','Lima','Pereira','Costa','Ferreira','Rodrigues','Almeida',
              'Nascimento','Carvalho','Gomes','Martins','Araújo','Ribeiro','Barbosa','Rocha','Dias','Teixeira'])[1 + (g / 20) % 20]
       || ' ' ||
       (ARRAY['Moura','Cardoso','Correia','Pinto','Mendes','Freitas','Castro','Campos','Nunes','Monteiro'])[1 + (g / 400) % 10]
       || ' ' || g,
       'F',
       teste.cpf(300000000 + g)
  FROM generate_series(1, 50000) AS g;

INSERT INTO clientes (nome, tipo_pessoa, documento)
SELECT 'Teodoro Vasconcellos Prado ' || g, 'F', teste.cpf(310000000 + g)
  FROM generate_series(1, 25) AS g;

-- 20.000 peças.
INSERT INTO pecas (codigo, nome, preco_custo, preco_venda, estoque, estoque_minimo)
SELECT 'PERF-' || g,
       (ARRAY['Filtro','Pastilha','Disco','Vela','Correia','Bomba','Sensor','Amortecedor','Junta','Rolamento'])[1 + g % 10]
       || ' modelo ' || g,
       10, 20, 100, 1
  FROM generate_series(1, 20000) AS g;
INSERT INTO pecas (codigo, nome, preco_custo, preco_venda, estoque, estoque_minimo)
SELECT 'PERF-TURBO-' || g, 'Turbocompressor Garrett ' || g, 1000, 2000, 5, 1
  FROM generate_series(1, 10) AS g;

-- 30.000 OS distribuídas entre 20 mecânicos; 90% já entregues.
-- O argumento depende de g, então novo_cenario() roda uma vez por linha.
CREATE TEMP TABLE perf_mecanicos ON COMMIT DROP AS
SELECT g AS n, c.mecanico_id AS id
  FROM generate_series(1, 20) AS g
 CROSS JOIN LATERAL teste.novo_cenario(10 + g, 2) AS c;

CREATE TEMP TABLE perf_veiculo ON COMMIT DROP AS
SELECT cliente_id, veiculo_id FROM teste.novo_cenario();

-- km_entrada igual ao do veículo (1000): não atualiza a linha do veículo 30 mil vezes.
INSERT INTO ordens_servico (cliente_id, veiculo_id, mecanico_id, km_entrada, descricao_problema)
SELECT pv.cliente_id, pv.veiculo_id, m.id, 1000, 'Carga de teste ' || g
  FROM generate_series(1, 30000) AS g
  JOIN perf_mecanicos m ON m.n = 1 + g % 20
 CROSS JOIN perf_veiculo pv;

UPDATE ordens_servico
   SET status = 'entregue', concluida_em = now(), entregue_em = now()
 WHERE descricao_problema LIKE 'Carga de teste %'
   AND id % 10 <> 0;

-- A carga em massa deixa as inserções na lista pendente dos índices GIN (fastupdate),
-- o que encarece a estimativa do índice e torna o plano instável. Em produção o
-- autovacuum esvazia essa lista; aqui fazemos o mesmo para medir o estado normal.
SELECT gin_clean_pending_list('ix_clientes_nome_trgm'::regclass) IS NOT NULL AS gin_clientes_ok,
       gin_clean_pending_list('ix_pecas_nome_trgm'::regclass) IS NOT NULL AS gin_pecas_ok;

ANALYZE clientes;
ANALYZE pecas;
ANALYZE ordens_servico;

CREATE TEMP TABLE resultado_desempenho (
    consulta   text,
    indice     text,
    com_indice numeric,
    sem_indice numeric
) ON COMMIT DROP;

DO $t$
DECLARE
    v_mecanico bigint := (SELECT id FROM perf_mecanicos WHERE n = 7);
    v_consultas text[][] := ARRAY[
        ARRAY['clientes: nome ILIKE ''%vasconcellos%''',
              'ix_clientes_nome_trgm',
              'SELECT id, nome FROM clientes WHERE nome ILIKE ''%vasconcellos%'''],
        ARRAY['pecas: nome ILIKE ''%turbocompressor%''',
              'ix_pecas_nome_trgm',
              'SELECT id, nome FROM pecas WHERE nome ILIKE ''%turbocompressor%'''],
        ARRAY['OS em aberto do mecânico',
              'ix_os_status_mecanico',
              format('SELECT id, status FROM ordens_servico WHERE mecanico_id = %s AND status IN (''aberta'', ''em_andamento'', ''aguardando_peca'')', v_mecanico)]
    ];
    v_com numeric;
    v_sem numeric;
    i     integer;
BEGIN
    FOR i IN 1 .. array_length(v_consultas, 1) LOOP
        EXECUTE v_consultas[i][3];  -- aquecimento do cache

        PERFORM teste.ok(teste.plano(v_consultas[i][3]) LIKE '%' || v_consultas[i][2] || '%',
                         'planner usa ' || v_consultas[i][2] || ' em ' || v_consultas[i][1]);
        v_com := teste.tempo_ms(v_consultas[i][3]);

        SET LOCAL enable_indexscan = off;
        SET LOCAL enable_bitmapscan = off;
        SET LOCAL enable_indexonlyscan = off;
        PERFORM teste.ok(teste.plano(v_consultas[i][3]) LIKE '%Seq Scan%',
                         'sem índices o planner faz Seq Scan em ' || v_consultas[i][1]);
        v_sem := teste.tempo_ms(v_consultas[i][3]);
        RESET enable_indexscan;
        RESET enable_bitmapscan;
        RESET enable_indexonlyscan;

        INSERT INTO resultado_desempenho VALUES (v_consultas[i][1], v_consultas[i][2], v_com, v_sem);
        RAISE NOTICE 'medida - %: com índice % ms | sem índice % ms | ganho %x',
            v_consultas[i][1], round(v_com, 3), round(v_sem, 3), round(v_sem / nullif(v_com, 0), 1);
        PERFORM teste.ok(v_com < v_sem, 'índice reduz o tempo de execução em ' || v_consultas[i][1]);
    END LOOP;
END $t$;

\echo
\echo 'Resumo (tempos em ms, menor de 5 execuções de EXPLAIN ANALYZE):'
SELECT consulta,
       indice,
       round(com_indice, 3)                          AS com_indice_ms,
       round(sem_indice, 3)                          AS sem_indice_ms,
       round(sem_indice / nullif(com_indice, 0), 1)  AS ganho_x
  FROM resultado_desempenho;

ROLLBACK;
