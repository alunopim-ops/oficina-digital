# =============================================================================
# Executa os testes do banco contra um PostgreSQL 16 real (versão Windows/PowerShell
# do executar_testes.sh; mesmo comportamento).
#  1. recria o banco de teste ($env:BANCO_TESTE, padrão: oficina_teste);
#  2. aplica db/init/*.sql na ordem;
#  3. carrega os helpers e roda db/tests/NN_*.sql.
# Conexão pelas variáveis do libpq: PGHOST, PGPORT, PGUSER, PGPASSWORD (ou pgpass.conf).
# Uso:  powershell -ExecutionPolicy Bypass -File db\tests\executar_testes.ps1 [-PastaBin "C:\Program Files\PostgreSQL\16\bin"]
# =============================================================================
param(
    [string]$PastaBin = "C:\Program Files\PostgreSQL\16\bin"
)

$ErrorActionPreference = 'Stop'
$raiz = Split-Path -Parent $PSScriptRoot
$banco = if ($env:BANCO_TESTE) { $env:BANCO_TESTE } else { 'oficina_teste' }
$psql = Join-Path $PastaBin 'psql.exe'
if (-not (Test-Path $psql)) { throw "psql.exe não encontrado em $PastaBin" }

# Arquivos SQL estão em UTF-8; a saída também é lida como UTF-8.
$env:PGCLIENTENCODING = 'UTF8'
# Mensagens do servidor em inglês ("NOTICE:"), iguais às do CI, qualquer que seja o
# idioma da instalação (em pt_BR o servidor escreveria "NOTA:"). Exige superusuário.
$env:PGOPTIONS = '-c lc_messages=C'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

function Invoke-Psql([string[]]$argumentos) {
    # cmd /c junta stdout e stderr sem o PowerShell 5.1 transformar stderr em erro.
    $linha = '"' + $psql + '" ' + (($argumentos | ForEach-Object { '"' + $_ + '"' }) -join ' ') + ' 2>&1'
    $saida = & cmd.exe /d /c $linha
    return [pscustomobject]@{ Codigo = $LASTEXITCODE; Saida = ($saida -join "`n") }
}

$versao = Invoke-Psql @('-X', '-t', '-A', '-d', 'postgres', '-c', 'SHOW server_version')
if ($versao.Codigo -ne 0) { Write-Output $versao.Saida; exit 1 }
Write-Output "PostgreSQL: $($versao.Saida.Trim())"
Write-Output "Recriando banco de teste: $banco"
$r = Invoke-Psql @('-X', '-q', '-d', 'postgres', '-v', 'ON_ERROR_STOP=1', '-c', "DROP DATABASE IF EXISTS $banco WITH (FORCE)", '-c', "CREATE DATABASE $banco ENCODING 'UTF8' TEMPLATE template0")
if ($r.Codigo -ne 0) { Write-Output $r.Saida; exit 1 }

foreach ($f in Get-ChildItem (Join-Path $raiz 'init') -Filter '*.sql' | Sort-Object Name) {
    Write-Output "  aplicando init/$($f.Name)"
    $r = Invoke-Psql @('-X', '-q', '-t', '-A', '-v', 'ON_ERROR_STOP=1', '-d', $banco, '-f', $f.FullName)
    if ($r.Codigo -ne 0) { Write-Output $r.Saida; Write-Output "FALHOU ao aplicar init/$($f.Name)"; exit 1 }
}

$r = Invoke-Psql @('-X', '-q', '-t', '-A', '-v', 'ON_ERROR_STOP=1', '-d', $banco, '-f', (Join-Path $PSScriptRoot '00_helpers.sql'))
if ($r.Codigo -ne 0) { Write-Output $r.Saida; exit 1 }

$total = 0; $arquivosOk = 0; $arquivosFalha = 0
foreach ($t in Get-ChildItem $PSScriptRoot -Filter '*.sql' | Where-Object { $_.Name -match '^\d\d_' -and $_.Name -ne '00_helpers.sql' } | Sort-Object Name) {
    Write-Output ''
    Write-Output "==> $($t.Name)"
    $r = Invoke-Psql @('-X', '-q', '-t', '-A', '-v', 'ON_ERROR_STOP=1', '-d', $banco, '-f', $t.FullName)
    $linhas = $r.Saida -split "`n"
    if ($r.Codigo -eq 0) {
        $oks = @($linhas | Where-Object { $_ -match 'NOTICE:\s+ok - ' })
        foreach ($l in $linhas) {
            if ($l -match 'NOTICE:\s+(ok - .*|medida - .*)$') { Write-Output "  $($Matches[1])" }
            elseif ($l -notmatch 'NOTICE:' -and $l.Trim()) { Write-Output "  $l" }
        }
        $total += $oks.Count; $arquivosOk++
        Write-Output "  -> $($oks.Count) asserções ok"
    } else {
        $linhas | ForEach-Object { Write-Output "  $_" }
        $arquivosFalha++
        Write-Output '  -> FALHOU'
    }
}

Write-Output ''
Write-Output "Resultado: $total asserções ok; arquivos ok: $arquivosOk; arquivos com falha: $arquivosFalha"
if ($arquivosFalha -gt 0) { exit 1 }
