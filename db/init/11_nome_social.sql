-- =============================================================================
-- Oficina Digital — 11: nome social (clientes e usuários)
--
--  * coluna opcional nome_social (até 120 caracteres) em clientes e usuarios;
--  * quando preenchido, é o nome EXIBIDO em todo o sistema (listas, OS, ponto,
--    saudações): as views e o login passam a usar coalesce(nome_social, nome);
--  * o nome civil continua obrigatório e aparece só no cadastro;
--  * a auditoria registra as mudanças normalmente (não é dado secreto).
--
-- Autocontido: num banco já existente, aplique só este arquivo (depois do 09 e do 10).
-- =============================================================================
SET ROLE oficina_dono;

ALTER TABLE clientes ADD COLUMN IF NOT EXISTS nome_social varchar(120);
ALTER TABLE clientes DROP CONSTRAINT IF EXISTS ck_clientes_nome_social;
ALTER TABLE clientes ADD CONSTRAINT ck_clientes_nome_social
    CHECK (nome_social IS NULL OR length(btrim(nome_social)) >= 2);

ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS nome_social varchar(120);
ALTER TABLE usuarios DROP CONSTRAINT IF EXISTS ck_usuarios_nome_social;
ALTER TABLE usuarios ADD CONSTRAINT ck_usuarios_nome_social
    CHECK (nome_social IS NULL OR length(btrim(nome_social)) >= 2);

-- A busca por nome também encontra o nome social.
CREATE INDEX IF NOT EXISTS ix_clientes_nome_social_trgm ON clientes USING gin (nome_social gin_trgm_ops);

-- -----------------------------------------------------------------------------
-- Login: o nome devolvido (e gravado no token) é o nome de exibição.
-- Mesma assinatura de 05_procedures.sql; só o nome muda.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION fn_credenciais_usuario(p_email text)
RETURNS TABLE (id bigint, nome varchar, email varchar, perfil varchar, ativo boolean, senha_hash text)
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
    SELECT u.id, coalesce(u.nome_social, u.nome)::varchar, u.email, u.perfil, u.ativo, u.senha_hash
      FROM usuarios u
     WHERE u.email = lower(btrim(p_email));
$$;

-- -----------------------------------------------------------------------------
-- Views: nome de exibição
-- -----------------------------------------------------------------------------
-- Lista de funcionários: mantém as colunas de 10_pin_ponto.sql e acrescenta no fim
-- o nome social e o nome de exibição ("nome" continua sendo o nome civil).
CREATE OR REPLACE VIEW vw_usuarios AS
SELECT u.id, u.nome, u.email, u.perfil, u.ativo, u.criado_em,
       (u.pin_hash IS NOT NULL)                                    AS tem_pin,
       CASE WHEN t.bloqueado_ate > now() THEN t.bloqueado_ate END  AS pin_bloqueado_ate,
       u.nome_social,
       coalesce(u.nome_social, u.nome)::varchar(120)               AS nome_exibicao
  FROM usuarios u
  LEFT JOIN ponto_pin_tentativas t ON t.usuario_id = u.id;

-- Relatório de ponto: mesma definição de 09_ponto.sql, com "nome" = nome de exibição.
CREATE OR REPLACE VIEW vw_ponto_diario AS
SELECT m.usuario_id,
       coalesce(u.nome_social, u.nome)::varchar(120)      AS nome,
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
 GROUP BY m.usuario_id, u.nome, u.nome_social, u.perfil, m.data;

-- -----------------------------------------------------------------------------
-- Privilégios: a API lê e edita o nome social (clientes já têm SELECT na tabela).
-- -----------------------------------------------------------------------------
GRANT INSERT (nome_social), UPDATE (nome_social) ON clientes TO oficina_app;
GRANT SELECT (nome_social), INSERT (nome_social), UPDATE (nome_social) ON usuarios TO oficina_app;
