#!/usr/bin/env bash
# =============================================================================
# Oficina Digital — 99: papéis de LOGIN com senha vinda do ambiente
# Executado pelo docker-entrypoint do PostgreSQL somente na criação do volume.
#   oficina_api -> membro de oficina_app       (usado pela API)
#   oficina_bi  -> membro de oficina_relatorio (ferramentas de relatório)
# =============================================================================
# Sem "set -euo pipefail": o entrypoint faz "source" deste arquivo quando ele não
# é executável, e as opções vazariam para o shell do entrypoint. As checagens
# abaixo abortam a inicialização se as senhas não forem informadas.
: "${APP_DB_PASSWORD:?defina APP_DB_PASSWORD}"
: "${RELATORIO_DB_PASSWORD:?defina RELATORIO_DB_PASSWORD}"

psql -v ON_ERROR_STOP=1 \
     --username "$POSTGRES_USER" \
     --dbname "$POSTGRES_DB" \
     -v app_senha="$APP_DB_PASSWORD" \
     -v bi_senha="$RELATORIO_DB_PASSWORD" <<'SQL'
CREATE ROLE oficina_api LOGIN PASSWORD :'app_senha' IN ROLE oficina_app CONNECTION LIMIT 50;
CREATE ROLE oficina_bi  LOGIN PASSWORD :'bi_senha'  IN ROLE oficina_relatorio CONNECTION LIMIT 5;
-- Tempo máximo de comando/ociosidade para a API (protege contra consultas presas).
ALTER ROLE oficina_api SET statement_timeout = '15s';
ALTER ROLE oficina_api SET idle_in_transaction_session_timeout = '30s';
ALTER ROLE oficina_bi  SET statement_timeout = '60s';
ALTER ROLE oficina_bi  SET default_transaction_read_only = on;
SQL
