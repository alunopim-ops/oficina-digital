-- =============================================================================
-- Oficina Digital — 10: PIN pessoal para bater ponto
--
--  * cada funcionário tem o próprio usuário e um PIN de 4 a 6 dígitos;
--  * ao bater ponto, a API confere o PIN de quem está logado: mesmo com o
--    celular de outra pessoa aberto, só quem sabe o PIN registra;
--  * o PIN é guardado com hash (PBKDF2, como a senha); a API não lê a coluna
--    pin_hash: usa fn_pin_usuario (SECURITY DEFINER);
--  * 5 erros seguidos bloqueiam o PIN por 15 minutos (o admin desbloqueia
--    definindo um PIN novo);
--  * hashes nunca vão para a auditoria.
--
-- Autocontido: num banco já existente, aplique só este arquivo.
-- =============================================================================
SET ROLE oficina_dono;

ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS pin_hash text;
ALTER TABLE usuarios DROP CONSTRAINT IF EXISTS ck_usuarios_pin_hash;
ALTER TABLE usuarios ADD CONSTRAINT ck_usuarios_pin_hash
    CHECK (pin_hash IS NULL OR pin_hash ~ '^PBKDF2-SHA256\$[0-9]+\$[A-Za-z0-9+/=]+\$[A-Za-z0-9+/=]+$');

-- Tentativas erradas ficam fora de "usuarios" para não poluir a auditoria.
CREATE TABLE IF NOT EXISTS ponto_pin_tentativas (
    usuario_id    bigint      NOT NULL,
    falhas        smallint    NOT NULL DEFAULT 0,
    bloqueado_ate timestamptz,
    atualizado_em timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT pk_ponto_pin_tentativas PRIMARY KEY (usuario_id),
    CONSTRAINT fk_pin_tentativas_usuario FOREIGN KEY (usuario_id) REFERENCES usuarios (id) ON DELETE RESTRICT,
    CONSTRAINT ck_pin_tentativas_falhas CHECK (falhas >= 0)
);

-- Mesma função de 04_triggers.sql, repetida aqui para bancos já existentes:
-- remove senha_hash e pin_hash do que vai para a auditoria.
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
    IF TG_OP IN ('UPDATE', 'DELETE') THEN
        v_antigo := to_jsonb(OLD) - 'senha_hash' - 'pin_hash';
    END IF;
    IF TG_OP IN ('INSERT', 'UPDATE') THEN
        v_novo := to_jsonb(NEW) - 'senha_hash' - 'pin_hash';
    END IF;
    IF TG_OP = 'UPDATE' AND (v_antigo - 'atualizado_em') = (v_novo - 'atualizado_em') THEN
        RETURN NULL;
    END IF;
    INSERT INTO auditoria (tabela, operacao, registro_id, usuario_app, dados_antigos, dados_novos)
    VALUES (TG_TABLE_NAME, left(TG_OP, 1), (coalesce(v_novo, v_antigo) ->> 'id')::bigint,
            nullif(current_setting('app.usuario', true), ''), v_antigo, v_novo);
    RETURN NULL;
END
$$;

-- -----------------------------------------------------------------------------
-- PIN: leitura do hash (só por esta função), falhas e desbloqueio
-- -----------------------------------------------------------------------------
-- bloqueio: preenchido só enquanto o bloqueio estiver valendo.
CREATE OR REPLACE FUNCTION fn_pin_usuario(p_usuario_id bigint)
RETURNS TABLE (pin_hash text, bloqueio timestamptz)
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
    SELECT u.pin_hash,
           CASE WHEN t.bloqueado_ate > now() THEN t.bloqueado_ate END
      FROM usuarios u
      LEFT JOIN ponto_pin_tentativas t ON t.usuario_id = u.id
     WHERE u.id = p_usuario_id AND u.ativo;
$$;

-- Registra um PIN errado. Na 5ª falha seguida, bloqueia por 15 minutos.
CREATE OR REPLACE FUNCTION fn_falha_pin(p_usuario_id bigint)
RETURNS TABLE (restantes integer, bloqueio timestamptz)
LANGUAGE plpgsql
VOLATILE
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
#variable_conflict use_column
DECLARE
    v_falhas smallint;
    v_bloq   timestamptz;
BEGIN
    INSERT INTO ponto_pin_tentativas AS t (usuario_id, falhas)
    VALUES (p_usuario_id, 1)
    ON CONFLICT (usuario_id) DO UPDATE
       SET falhas = CASE WHEN t.bloqueado_ate IS NOT NULL AND t.bloqueado_ate <= now() THEN 1 ELSE t.falhas + 1 END,
           bloqueado_ate = CASE WHEN t.bloqueado_ate IS NOT NULL AND t.bloqueado_ate <= now() THEN NULL ELSE t.bloqueado_ate END,
           atualizado_em = now()
    RETURNING t.falhas, t.bloqueado_ate INTO v_falhas, v_bloq;

    IF v_falhas >= 5 THEN
        UPDATE ponto_pin_tentativas
           SET bloqueado_ate = now() + interval '15 minutes', falhas = 0, atualizado_em = now()
         WHERE usuario_id = p_usuario_id
        RETURNING bloqueado_ate INTO v_bloq;
        restantes := 0;
        bloqueio := v_bloq;
    ELSE
        restantes := 5 - v_falhas;
        bloqueio := NULL;
    END IF;
    RETURN NEXT;
END
$$;

-- PIN certo ou PIN novo definido pelo admin: zera falhas e bloqueio.
CREATE OR REPLACE FUNCTION fn_zerar_falhas_pin(p_usuario_id bigint)
RETURNS void
LANGUAGE sql
VOLATILE
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
    DELETE FROM ponto_pin_tentativas WHERE usuario_id = p_usuario_id;
$$;

-- Lista de funcionários para o painel (sem hashes).
CREATE OR REPLACE VIEW vw_usuarios AS
SELECT u.id, u.nome, u.email, u.perfil, u.ativo, u.criado_em,
       (u.pin_hash IS NOT NULL)                                    AS tem_pin,
       CASE WHEN t.bloqueado_ate > now() THEN t.bloqueado_ate END  AS pin_bloqueado_ate
  FROM usuarios u
  LEFT JOIN ponto_pin_tentativas t ON t.usuario_id = u.id;

-- -----------------------------------------------------------------------------
-- Privilégios: a API grava o hash do PIN, mas não lê a coluna.
-- -----------------------------------------------------------------------------
GRANT INSERT (pin_hash), UPDATE (pin_hash) ON usuarios TO oficina_app;
GRANT SELECT ON vw_usuarios TO oficina_app;
GRANT EXECUTE ON FUNCTION fn_pin_usuario(bigint), fn_falha_pin(bigint), fn_zerar_falhas_pin(bigint) TO oficina_app;

-- -----------------------------------------------------------------------------
-- PIN de demonstração "1234" para os 3 usuários do seed (só se ainda não têm PIN).
-- ATENÇÃO: troque junto com a senha de demonstração (ver README).
-- -----------------------------------------------------------------------------
SELECT set_config('app.usuario', 'seed', false);
UPDATE usuarios SET pin_hash = 'PBKDF2-SHA256$210000$b7mLcptBXD6LUC/zTTgrhQ==$3uBGsajVVfxiB3Byio6aGPknJLTj0TRXL5xqKbv+j8U='
 WHERE email = 'admin@oficina.local' AND pin_hash IS NULL;
UPDATE usuarios SET pin_hash = 'PBKDF2-SHA256$210000$T360zR+z4HDl/ViIOj7ZPQ==$33nnHeY+TlClXTaG7m4HtJW48PQOiM6wEsbbBFcDRVg='
 WHERE email = 'atendente@oficina.local' AND pin_hash IS NULL;
UPDATE usuarios SET pin_hash = 'PBKDF2-SHA256$210000$kNmTnvPvx/r4af8VapMlcQ==$b1mj/XPA07BfvNCcRrbiRDh2W5jMP7EZ/peWCyGRkbI='
 WHERE email = 'mecanico@oficina.local' AND pin_hash IS NULL;
SELECT set_config('app.usuario', '', false);
