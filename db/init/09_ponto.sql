-- =============================================================================
-- Oficina Digital — 09: controle de ponto (entrada, almoço, volta e saída)
--
-- Regras:
--  * o horário da marcação é SEMPRE o do servidor (now()), nunca o do aparelho;
--  * cada dia tem no máximo uma marcação de cada tipo, na ordem
--    entrada → saida_almoco → volta_almoco → saida;
--  * marcações são somente de inserção: ninguém altera nem apaga. Esquecimentos
--    são corrigidos pelo admin com uma marcação de AJUSTE, com justificativa;
--  * o horário previsto e a tolerância vigentes são gravados em cada marcação,
--    então mudar a jornada não altera atrasos já registrados;
--  * tolerância por marcação (padrão 5 min, como o art. 58 §1º da CLT).
--
-- Este arquivo é autocontido: num banco já existente, aplique só ele
-- (psql -f db/init/09_ponto.sql) para instalar o controle de ponto.
-- =============================================================================
SET ROLE oficina_dono;

-- -----------------------------------------------------------------------------
-- Jornada padrão (uma única linha, editável pelo admin no painel)
-- -----------------------------------------------------------------------------
CREATE TABLE jornada (
    id                 smallint    NOT NULL DEFAULT 1,
    entrada            time(0)     NOT NULL DEFAULT '08:00',
    saida_almoco       time(0)     NOT NULL DEFAULT '11:30',
    volta_almoco       time(0)     NOT NULL DEFAULT '12:30',   -- almoço de 1h (11:30–12:30); jornada de 8h
    saida              time(0)     NOT NULL DEFAULT '17:00',
    tolerancia_minutos smallint    NOT NULL DEFAULT 5,
    atualizado_em      timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT pk_jornada PRIMARY KEY (id),
    CONSTRAINT ck_jornada_unica CHECK (id = 1),
    CONSTRAINT ck_jornada_ordem CHECK (entrada < saida_almoco AND saida_almoco < volta_almoco AND volta_almoco < saida),
    CONSTRAINT ck_jornada_tolerancia CHECK (tolerancia_minutos BETWEEN 0 AND 30)
);
INSERT INTO jornada (id) VALUES (1);

-- -----------------------------------------------------------------------------
-- Marcações de ponto
-- -----------------------------------------------------------------------------
CREATE TABLE marcacoes_ponto (
    id                 bigint GENERATED ALWAYS AS IDENTITY,
    usuario_id         bigint       NOT NULL,
    data               date         NOT NULL,
    tipo               varchar(13)  NOT NULL,
    registrado_em      timestamptz  NOT NULL,
    horario_previsto   time(0)      NOT NULL,
    tolerancia_minutos smallint     NOT NULL,
    origem             varchar(6)   NOT NULL,
    justificativa      varchar(300),
    registrado_por     bigint       NOT NULL,
    criado_em          timestamptz  NOT NULL DEFAULT now(),
    CONSTRAINT pk_marcacoes_ponto PRIMARY KEY (id),
    CONSTRAINT fk_ponto_usuario   FOREIGN KEY (usuario_id)     REFERENCES usuarios (id) ON DELETE RESTRICT,
    CONSTRAINT fk_ponto_registro  FOREIGN KEY (registrado_por) REFERENCES usuarios (id) ON DELETE RESTRICT,
    CONSTRAINT uq_ponto_dia_tipo UNIQUE (usuario_id, data, tipo),
    CONSTRAINT ck_ponto_tipo CHECK (tipo IN ('entrada', 'saida_almoco', 'volta_almoco', 'saida')),
    CONSTRAINT ck_ponto_origem CHECK (origem IN ('app', 'painel', 'ajuste')),
    CONSTRAINT ck_ponto_ajuste CHECK (origem <> 'ajuste' OR length(btrim(coalesce(justificativa, ''))) >= 5),
    CONSTRAINT ck_ponto_data CHECK (data = (registrado_em AT TIME ZONE 'America/Sao_Paulo')::date),
    CONSTRAINT ck_ponto_tolerancia CHECK (tolerancia_minutos BETWEEN 0 AND 30)
);
CREATE INDEX ix_ponto_data_usuario ON marcacoes_ponto (data, usuario_id);

-- -----------------------------------------------------------------------------
-- Funções de apoio
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION fn_ordem_tipo_ponto(p_tipo text)
RETURNS integer
LANGUAGE sql IMMUTABLE PARALLEL SAFE
AS $$
    SELECT CASE p_tipo WHEN 'entrada' THEN 1 WHEN 'saida_almoco' THEN 2
                       WHEN 'volta_almoco' THEN 3 WHEN 'saida' THEN 4 END;
$$;

CREATE OR REPLACE FUNCTION fn_rotulo_tipo_ponto(p_tipo text)
RETURNS text
LANGUAGE sql IMMUTABLE PARALLEL SAFE
AS $$
    SELECT CASE p_tipo WHEN 'entrada' THEN 'Entrada' WHEN 'saida_almoco' THEN 'Saída para almoço'
                       WHEN 'volta_almoco' THEN 'Volta do almoço' WHEN 'saida' THEN 'Saída' ELSE p_tipo END;
$$;

-- Próxima marcação esperada do usuário no dia (NULL = jornada do dia encerrada).
CREATE OR REPLACE FUNCTION fn_proxima_marcacao(p_usuario_id bigint, p_data date)
RETURNS text
LANGUAGE sql STABLE
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
    SELECT CASE coalesce(max(fn_ordem_tipo_ponto(tipo)), 0)
               WHEN 0 THEN 'entrada' WHEN 1 THEN 'saida_almoco'
               WHEN 2 THEN 'volta_almoco' WHEN 3 THEN 'saida' END
      FROM marcacoes_ponto
     WHERE usuario_id = p_usuario_id AND data = p_data;
$$;

-- Tabelas somente de inserção (marcações de ponto).
CREATE OR REPLACE FUNCTION fn_somente_insercao()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    RAISE EXCEPTION 'A tabela % é somente de inserção (% bloqueado)', TG_TABLE_NAME, TG_OP
        USING ERRCODE = 'P0001';
END
$$;

CREATE TRIGGER trg_ponto_imutavel
    BEFORE UPDATE OR DELETE ON marcacoes_ponto
    FOR EACH ROW EXECUTE FUNCTION fn_somente_insercao();
CREATE TRIGGER trg_ponto_sem_truncate
    BEFORE TRUNCATE ON marcacoes_ponto
    FOR EACH STATEMENT EXECUTE FUNCTION fn_somente_insercao();
CREATE TRIGGER trg_ponto_auditoria
    AFTER INSERT ON marcacoes_ponto
    FOR EACH ROW EXECUTE FUNCTION fn_auditoria();
CREATE TRIGGER trg_jornada_auditoria
    AFTER UPDATE ON jornada
    FOR EACH ROW EXECUTE FUNCTION fn_auditoria();
CREATE TRIGGER trg_jornada_atualizado_em
    BEFORE UPDATE ON jornada
    FOR EACH ROW EXECUTE FUNCTION fn_atualizado_em();

-- -----------------------------------------------------------------------------
-- sp_registrar_ponto: o próprio funcionário bate o ponto (horário do servidor).
-- p_tipo é o tipo que o aparelho mostrou ao usuário; se não for o esperado (ex.:
-- toque duplo), a marcação é recusada em vez de registrar o tipo seguinte.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE PROCEDURE sp_registrar_ponto(
    p_usuario_id        bigint,
    p_tipo              text,
    p_origem            text        DEFAULT 'app',
    INOUT p_id          bigint      DEFAULT NULL,
    INOUT p_registrado_em timestamptz DEFAULT NULL)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
DECLARE
    v_ativo     boolean;
    v_data      date := (now() AT TIME ZONE 'America/Sao_Paulo')::date;
    v_esperado  text;
    v_existente timestamptz;
    v_ultima    timestamptz;
    v_previsto  time;
    v_tolerancia smallint;
BEGIN
    IF p_origem NOT IN ('app', 'painel') THEN
        RAISE EXCEPTION 'Origem de marcação inválida: %', p_origem USING ERRCODE = 'P0001';
    END IF;
    IF fn_ordem_tipo_ponto(p_tipo) IS NULL THEN
        RAISE EXCEPTION 'Tipo de marcação inválido: %', coalesce(p_tipo, '(vazio)') USING ERRCODE = 'P0001';
    END IF;

    -- Trava o usuário: dois toques simultâneos não geram duas marcações.
    SELECT ativo INTO v_ativo FROM usuarios WHERE id = p_usuario_id FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Usuário % não encontrado', p_usuario_id USING ERRCODE = 'P0002';
    END IF;
    IF NOT v_ativo THEN
        RAISE EXCEPTION 'Usuário inativo não registra ponto' USING ERRCODE = 'P0001';
    END IF;

    v_esperado := fn_proxima_marcacao(p_usuario_id, v_data);
    IF v_esperado IS NULL THEN
        SELECT registrado_em INTO v_ultima FROM marcacoes_ponto
         WHERE usuario_id = p_usuario_id AND data = v_data AND tipo = 'saida';
        RAISE EXCEPTION 'A jornada de hoje já foi encerrada (saída registrada às %).',
            to_char(v_ultima AT TIME ZONE 'America/Sao_Paulo', 'HH24:MI')
            USING ERRCODE = 'P0001';
    END IF;

    IF p_tipo <> v_esperado THEN
        SELECT registrado_em INTO v_existente FROM marcacoes_ponto
         WHERE usuario_id = p_usuario_id AND data = v_data AND tipo = p_tipo;
        IF FOUND THEN
            RAISE EXCEPTION 'A marcação "%" de hoje já foi registrada às %.',
                fn_rotulo_tipo_ponto(p_tipo), to_char(v_existente AT TIME ZONE 'America/Sao_Paulo', 'HH24:MI')
                USING ERRCODE = 'P0001';
        END IF;
        RAISE EXCEPTION 'A próxima marcação de hoje é "%".', fn_rotulo_tipo_ponto(v_esperado)
            USING ERRCODE = 'P0001';
    END IF;

    SELECT CASE p_tipo WHEN 'entrada' THEN entrada WHEN 'saida_almoco' THEN saida_almoco
                       WHEN 'volta_almoco' THEN volta_almoco ELSE saida END,
           tolerancia_minutos
      INTO v_previsto, v_tolerancia
      FROM jornada WHERE id = 1;

    INSERT INTO marcacoes_ponto (usuario_id, data, tipo, registrado_em, horario_previsto, tolerancia_minutos, origem, registrado_por)
    VALUES (p_usuario_id, v_data, p_tipo, now(), v_previsto, v_tolerancia, p_origem, p_usuario_id)
    RETURNING id, registrado_em INTO p_id, p_registrado_em;
END
$$;

-- -----------------------------------------------------------------------------
-- sp_ajustar_ponto: o admin inclui uma marcação esquecida (nunca altera/apaga).
-- -----------------------------------------------------------------------------
CREATE OR REPLACE PROCEDURE sp_ajustar_ponto(
    p_usuario_id    bigint,
    p_data          date,
    p_tipo          text,
    p_hora          time,
    p_justificativa text,
    p_admin_id      bigint,
    INOUT p_id      bigint DEFAULT NULL)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
DECLARE
    v_em         timestamptz;
    v_previsto   time;
    v_tolerancia smallint;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM usuarios WHERE id = p_admin_id AND perfil = 'admin' AND ativo) THEN
        RAISE EXCEPTION 'Somente um administrador ativo pode ajustar o ponto' USING ERRCODE = 'P0001';
    END IF;
    IF fn_ordem_tipo_ponto(p_tipo) IS NULL THEN
        RAISE EXCEPTION 'Tipo de marcação inválido: %', coalesce(p_tipo, '(vazio)') USING ERRCODE = 'P0001';
    END IF;
    IF length(btrim(coalesce(p_justificativa, ''))) < 5 THEN
        RAISE EXCEPTION 'Informe a justificativa do ajuste (mínimo de 5 caracteres)' USING ERRCODE = 'P0001';
    END IF;

    PERFORM 1 FROM usuarios WHERE id = p_usuario_id FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Usuário % não encontrado', p_usuario_id USING ERRCODE = 'P0002';
    END IF;

    v_em := (p_data + p_hora) AT TIME ZONE 'America/Sao_Paulo';
    IF v_em > now() THEN
        RAISE EXCEPTION 'Não é possível incluir marcação em horário futuro' USING ERRCODE = 'P0001';
    END IF;

    -- O horário precisa respeitar a ordem das marcações já existentes no dia.
    IF EXISTS (
        SELECT 1 FROM marcacoes_ponto
         WHERE usuario_id = p_usuario_id AND data = p_data
           AND ((fn_ordem_tipo_ponto(tipo) < fn_ordem_tipo_ponto(p_tipo) AND registrado_em >= v_em)
             OR (fn_ordem_tipo_ponto(tipo) > fn_ordem_tipo_ponto(p_tipo) AND registrado_em <= v_em))
    ) THEN
        RAISE EXCEPTION 'O horário % fica fora da ordem das outras marcações desse dia', to_char(p_hora, 'HH24:MI')
            USING ERRCODE = 'P0001';
    END IF;

    SELECT CASE p_tipo WHEN 'entrada' THEN entrada WHEN 'saida_almoco' THEN saida_almoco
                       WHEN 'volta_almoco' THEN volta_almoco ELSE saida END,
           tolerancia_minutos
      INTO v_previsto, v_tolerancia
      FROM jornada WHERE id = 1;

    INSERT INTO marcacoes_ponto (usuario_id, data, tipo, registrado_em, horario_previsto, tolerancia_minutos,
                                 origem, justificativa, registrado_por)
    VALUES (p_usuario_id, p_data, p_tipo, v_em, v_previsto, v_tolerancia, 'ajuste', btrim(p_justificativa), p_admin_id)
    RETURNING id INTO p_id;
END
$$;

-- -----------------------------------------------------------------------------
-- Views
-- -----------------------------------------------------------------------------
-- Cada marcação com a diferença (em minutos, truncada) em relação ao previsto:
--   entrada / volta do almoço: positivo além da tolerância = atrasado
--   saída para almoço / saída: negativo além da tolerância = antecipado
CREATE VIEW vw_ponto_marcacoes AS
SELECT p.id,
       p.usuario_id,
       p.data,
       p.tipo,
       fn_ordem_tipo_ponto(p.tipo)                                   AS ordem,
       p.registrado_em,
       to_char(p.registrado_em AT TIME ZONE 'America/Sao_Paulo', 'HH24:MI') AS hora,
       to_char(p.horario_previsto, 'HH24:MI')                         AS previsto,
       p.tolerancia_minutos,
       d.diferenca_min,
       CASE
           WHEN p.tipo IN ('entrada', 'volta_almoco') AND d.diferenca_min > p.tolerancia_minutos THEN 'atrasado'
           WHEN p.tipo IN ('saida_almoco', 'saida')   AND d.diferenca_min < -p.tolerancia_minutos THEN 'antecipado'
           ELSE 'no_horario'
       END                                                            AS situacao,
       p.origem,
       p.justificativa,
       p.registrado_por
  FROM marcacoes_ponto p
 CROSS JOIN LATERAL (
       SELECT trunc(extract(epoch FROM ((p.registrado_em AT TIME ZONE 'America/Sao_Paulo')::time - p.horario_previsto)) / 60)::integer
              AS diferenca_min
 ) d;

-- Um registro por funcionário e dia.
CREATE VIEW vw_ponto_diario AS
SELECT m.usuario_id,
       u.nome,
       u.perfil,
       m.data,
       max(m.hora) FILTER (WHERE m.tipo = 'entrada')      AS entrada,
       max(m.hora) FILTER (WHERE m.tipo = 'saida_almoco') AS saida_almoco,
       max(m.hora) FILTER (WHERE m.tipo = 'volta_almoco') AS volta_almoco,
       max(m.hora) FILTER (WHERE m.tipo = 'saida')        AS saida,
       coalesce(max(m.diferenca_min) FILTER (WHERE m.tipo = 'entrada' AND m.situacao = 'atrasado'), 0)      AS atraso_entrada_min,
       coalesce(max(m.diferenca_min) FILTER (WHERE m.tipo = 'volta_almoco' AND m.situacao = 'atrasado'), 0) AS atraso_volta_almoco_min,
       coalesce(-min(m.diferenca_min) FILTER (WHERE m.tipo = 'saida' AND m.situacao = 'antecipado'), 0)     AS saida_antecipada_min,
       bool_or(m.situacao = 'atrasado')                   AS atrasado,
       (coalesce(trunc(extract(epoch FROM (max(m.registrado_em) FILTER (WHERE m.tipo = 'saida_almoco')
                                         - max(m.registrado_em) FILTER (WHERE m.tipo = 'entrada'))) / 60), 0)
      + coalesce(trunc(extract(epoch FROM (max(m.registrado_em) FILTER (WHERE m.tipo = 'saida')
                                         - max(m.registrado_em) FILTER (WHERE m.tipo = 'volta_almoco'))) / 60), 0))::integer
                                                          AS minutos_trabalhados,
       trunc(extract(epoch FROM (max(m.registrado_em) FILTER (WHERE m.tipo = 'volta_almoco')
                               - max(m.registrado_em) FILTER (WHERE m.tipo = 'saida_almoco'))) / 60)::integer
                                                          AS minutos_almoco,
       count(*) = 4                                       AS completo,
       coalesce(array_agg(m.tipo ORDER BY m.ordem) FILTER (WHERE m.origem = 'ajuste'), '{}') AS tipos_ajustados
  FROM vw_ponto_marcacoes m
  JOIN usuarios u ON u.id = m.usuario_id
 GROUP BY m.usuario_id, u.nome, u.perfil, m.data;

-- -----------------------------------------------------------------------------
-- Privilégios (mesma política de 07_privilegios.sql)
-- -----------------------------------------------------------------------------
GRANT SELECT ON jornada, marcacoes_ponto, vw_ponto_marcacoes, vw_ponto_diario TO oficina_app;
GRANT UPDATE (entrada, saida_almoco, volta_almoco, saida, tolerancia_minutos) ON jornada TO oficina_app;
GRANT SELECT ON vw_ponto_diario TO oficina_relatorio;
GRANT EXECUTE ON FUNCTION fn_proxima_marcacao(bigint, date) TO oficina_app;
GRANT EXECUTE ON FUNCTION fn_ordem_tipo_ponto(text), fn_rotulo_tipo_ponto(text) TO oficina_app;
GRANT EXECUTE ON PROCEDURE sp_registrar_ponto(bigint, text, text, bigint, timestamptz) TO oficina_app;
GRANT EXECUTE ON PROCEDURE sp_ajustar_ponto(bigint, date, text, time, text, bigint, bigint) TO oficina_app;
