-- =============================================================================
-- Oficina Digital — 01: extensões, papéis e permissões de schema
-- Executado como superusuário (POSTGRES_USER) pelo docker-entrypoint.
-- =============================================================================

CREATE EXTENSION IF NOT EXISTS pg_trgm;

-- Papéis de grupo (NOLOGIN). Os papéis de login são criados em 99_papeis_login.sh
-- com senhas vindas de variáveis de ambiente, nunca versionadas.
--   oficina_dono      : dono de todos os objetos (não é superusuário).
--   oficina_app       : usado pela API, com privilégio mínimo.
--   oficina_relatorio : somente leitura das views de relatório.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'oficina_dono') THEN
        CREATE ROLE oficina_dono NOLOGIN;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'oficina_app') THEN
        CREATE ROLE oficina_app NOLOGIN;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'oficina_relatorio') THEN
        CREATE ROLE oficina_relatorio NOLOGIN;
    END IF;
END
$$;

-- Ninguém além do dono cria objetos no schema public.
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE, CREATE ON SCHEMA public TO oficina_dono;
GRANT USAGE ON SCHEMA public TO oficina_app, oficina_relatorio;

-- Conexão ao banco somente para os papéis da aplicação.
DO $$
BEGIN
    EXECUTE format('REVOKE ALL ON DATABASE %I FROM PUBLIC', current_database());
    EXECUTE format('GRANT CONNECT, TEMPORARY ON DATABASE %I TO oficina_dono', current_database());
    EXECUTE format('GRANT CONNECT ON DATABASE %I TO oficina_app, oficina_relatorio', current_database());
END
$$;

-- Rotinas criadas pelo dono não ficam executáveis por PUBLIC automaticamente;
-- cada EXECUTE é concedido explicitamente em 07_privilegios.sql.
ALTER DEFAULT PRIVILEGES FOR ROLE oficina_dono REVOKE EXECUTE ON ROUTINES FROM PUBLIC;
