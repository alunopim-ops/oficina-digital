# =============================================================================
# Oficina Digital — execução local sem Docker (piloto / desenvolvimento)
#   Requisitos: PostgreSQL 16 instalado, .NET 10 SDK, Node.js 20+ e o arquivo .env
#   na raiz do projeto (copie de .env.example).
#
#   Primeira vez (cria o banco "oficina" e os papéis de login com as senhas do .env):
#     powershell -ExecutionPolicy Bypass -File deploy\iniciar-local.ps1 -CriarBanco
#   Demais vezes:
#     powershell -ExecutionPolicy Bypass -File deploy\iniciar-local.ps1
#
#   A senha do superusuário "postgres" é pedida só com -CriarBanco (ou lida de
#   $env:PGPASSWORD). Um banco "oficina" já existente NUNCA é apagado.
# =============================================================================
param(
    [switch]$CriarBanco,
    [string]$PastaBinPostgres = "C:\Program Files\PostgreSQL\16\bin",
    [int]$PortaApi = 5090
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8   # acentos da saída do Node/.NET
$raiz = Split-Path -Parent $PSScriptRoot
Set-Location $raiz

# --- .env ----------------------------------------------------------------------
$arquivoEnv = Join-Path $raiz '.env'
if (-not (Test-Path $arquivoEnv)) { throw "Arquivo .env não encontrado. Copie .env.example para .env e troque as senhas." }
$cfg = @{}
foreach ($linha in Get-Content $arquivoEnv) {
    if ($linha -match '^\s*([A-Z_]+)\s*=\s*(.*)$') { $cfg[$Matches[1]] = $Matches[2].Trim() }
}
foreach ($chave in 'APP_DB_PASSWORD', 'RELATORIO_DB_PASSWORD', 'JWT_CHAVE') {
    if (-not $cfg[$chave] -or $cfg[$chave] -like 'troque*') { throw "Defina $chave no .env (não use o valor de exemplo)." }
}

# --- Banco (opcional) ----------------------------------------------------------
if ($CriarBanco) {
    $psql = Join-Path $PastaBinPostgres 'psql.exe'
    if (-not (Test-Path $psql)) { throw "psql.exe não encontrado em $PastaBinPostgres" }
    if (-not $env:PGPASSWORD) {
        $seguro = Read-Host -AsSecureString 'Senha do superusuário postgres'
        $env:PGPASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($seguro))
    }
    $env:PGHOST = 'localhost'; $env:PGUSER = 'postgres'; $env:PGCLIENTENCODING = 'UTF8'
    function Invoke-Psql([string[]]$a) {
        $linha = '"' + $psql + '" ' + (($a | ForEach-Object { '"' + $_ + '"' }) -join ' ') + ' 2>&1'
        $o = & cmd.exe /d /c $linha
        if ($LASTEXITCODE -ne 0) { $o | Write-Output; throw "psql falhou." }
        $o
    }
    $existe = (Invoke-Psql @('-X', '-t', '-A', '-d', 'postgres', '-c', "SELECT count(*) FROM pg_database WHERE datname = 'oficina'")) -join ''
    if ($existe.Trim() -eq '1') {
        Write-Output 'Banco "oficina" já existe: nada foi alterado no banco.'
    } else {
        Invoke-Psql @('-X', '-q', '-d', 'postgres', '-c', "CREATE DATABASE oficina ENCODING 'UTF8' TEMPLATE template0") | Out-Null
        foreach ($f in Get-ChildItem (Join-Path $raiz 'db\init') -Filter '*.sql' | Sort-Object Name) {
            Invoke-Psql @('-X', '-q', '-t', '-A', '-v', 'ON_ERROR_STOP=1', '-d', 'oficina', '-f', $f.FullName) | Out-Null
            Write-Output "  aplicado: $($f.Name)"
        }
    }
    # Papéis de login (mesmo efeito do 99_papeis_login.sh); cria ou atualiza a senha.
    $sql = @"
DO `$`$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'oficina_api') THEN
        CREATE ROLE oficina_api LOGIN IN ROLE oficina_app CONNECTION LIMIT 50;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'oficina_bi') THEN
        CREATE ROLE oficina_bi LOGIN IN ROLE oficina_relatorio CONNECTION LIMIT 5;
    END IF;
END
`$`$;
ALTER ROLE oficina_api PASSWORD :'app_senha';
ALTER ROLE oficina_bi  PASSWORD :'bi_senha';
ALTER ROLE oficina_api SET statement_timeout = '15s';
ALTER ROLE oficina_api SET idle_in_transaction_session_timeout = '30s';
ALTER ROLE oficina_bi  SET statement_timeout = '60s';
ALTER ROLE oficina_bi  SET default_transaction_read_only = on;
"@
    $tmp = [IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllText($tmp, $sql, [Text.UTF8Encoding]::new($false))
        Invoke-Psql @('-X', '-q', '-v', 'ON_ERROR_STOP=1', '-d', 'oficina', '-v', "app_senha=$($cfg['APP_DB_PASSWORD'])", '-v', "bi_senha=$($cfg['RELATORIO_DB_PASSWORD'])", '-f', $tmp) | Out-Null
    } finally { Remove-Item $tmp -ErrorAction SilentlyContinue }
    Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
    Write-Output 'Papéis de login oficina_api e oficina_bi prontos.'
}

# --- API + servidor local --------------------------------------------------------
$env:ASPNETCORE_URLS = "http://127.0.0.1:$PortaApi"
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$env:Jwt__Chave = $cfg['JWT_CHAVE']
$env:ConnectionStrings__Oficina = "Host=localhost;Port=5432;Database=oficina;Username=oficina_api;Password=$($cfg['APP_DB_PASSWORD']);Timeout=5"
$env:API_URL = "http://127.0.0.1:$PortaApi"
$env:PORTA_HTTP = if ($cfg['PORTA_HTTP']) { $cfg['PORTA_HTTP'] } else { '8080' }

Write-Output 'Compilando e iniciando a API…'
dotnet build backend\src\OficinaDigital.Api -c Release --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar a API.' }
# A pasta de trabalho é a do binário: é lá que está o appsettings.json (níveis de log etc.).
$pastaApi = Join-Path $raiz 'backend\src\OficinaDigital.Api\bin\Release\net10.0'
$api = Start-Process -FilePath 'dotnet' -ArgumentList 'OficinaDigital.Api.dll' -WorkingDirectory $pastaApi -NoNewWindow -PassThru
try {
    $pronta = $false
    for ($i = 0; $i -lt 40 -and -not $pronta; $i++) {
        Start-Sleep -Milliseconds 500
        try { $pronta = (Invoke-WebRequest -UseBasicParsing "http://127.0.0.1:$PortaApi/health/ready" -TimeoutSec 2).StatusCode -eq 200 } catch { }
    }
    if (-not $pronta) { throw 'A API não ficou pronta (confira o PostgreSQL e as senhas do .env).' }
    node deploy\servidor-local.mjs
} finally {
    if (-not $api.HasExited) { Stop-Process -Id $api.Id }
}
