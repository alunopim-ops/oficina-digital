#!/usr/bin/env bash
# =============================================================================
# Executa os testes do banco contra um PostgreSQL 16 real.
#  1. recria o banco de teste ($BANCO_TESTE, padrão: oficina_teste);
#  2. aplica db/init/*.sql na ordem (o .sh de papéis de login não é necessário);
#  3. carrega os helpers e roda db/tests/NN_*.sql.
# Conexão pelas variáveis padrão do libpq: PGHOST, PGPORT, PGUSER, PGPASSWORD.
# O usuário precisa ser superusuário (os testes usam SET ROLE e ALTER TABLE).
# =============================================================================
set -euo pipefail

RAIZ="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BANCO="${BANCO_TESTE:-oficina_teste}"
PSQL=(psql -X -q -t -A -v ON_ERROR_STOP=1 -d "$BANCO")
# Mensagens do servidor em inglês ("NOTICE:") qualquer que seja o idioma da instalação.
export PGOPTIONS="${PGOPTIONS:-} -c lc_messages=C"
export PGCLIENTENCODING=UTF8

echo "PostgreSQL: $(psql -X -t -A -d postgres -c 'SHOW server_version')"
echo "Recriando banco de teste: $BANCO"
dropdb --if-exists "$BANCO"
createdb "$BANCO"

for f in "$RAIZ"/init/*.sql; do
    echo "  aplicando init/$(basename "$f")"
    "${PSQL[@]}" -f "$f" > /dev/null
done

"${PSQL[@]}" -f "$RAIZ/tests/00_helpers.sql" > /dev/null

total=0
arquivos_ok=0
arquivos_falha=0

for t in "$RAIZ"/tests/[0-9][0-9]_*.sql; do
    nome="$(basename "$t")"
    [[ "$nome" == "00_helpers.sql" ]] && continue
    echo
    echo "==> $nome"
    if saida="$("${PSQL[@]}" -f "$t" 2>&1)"; then
        n="$(grep -c 'NOTICE:  ok - ' <<< "$saida" || true)"
        sed -n -e 's/^.*NOTICE:  ok - /  ok - /p' -e 's/^.*NOTICE:  medida - /  medida - /p' <<< "$saida"
        grep -v 'NOTICE:' <<< "$saida" | sed '/^$/d; s/^/  /' || true
        total=$((total + n))
        arquivos_ok=$((arquivos_ok + 1))
        echo "  -> $n asserções ok"
    else
        echo "$saida" | sed 's/^/  /'
        arquivos_falha=$((arquivos_falha + 1))
        echo "  -> FALHOU"
    fi
done

echo
echo "Resultado: $total asserções ok; arquivos ok: $arquivos_ok; arquivos com falha: $arquivos_falha"
[[ "$arquivos_falha" -eq 0 ]]
