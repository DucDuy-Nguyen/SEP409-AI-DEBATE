<#
.SYNOPSIS
  Dump the Azure databases (schema + all data) to plain .sql files:
    - Azure SQL (SystemService)       -> sqlserver_<db>.sql   (CREATE TABLE ... + INSERT, FK order)
    - Azure Postgres (AI services)    -> postgres_<db>.sql    (pg_dump, one per database)

.DESCRIPTION
  Connection strings come from .azure-db.env at the repo root (never committed):
    SYSTEM_SQL_CONNECTION   ADO.NET connection string of the Azure SQL database
    OPPONENT_DATABASE_URL   postgresql(+asyncpg)://user:pass@host:5432/ai_generation?ssl=require
    RAG_DATABASE_URL        postgresql://user:pass@host:5432/ai_evaluation?sslmode=require
  Output goes to db-export/<timestamp>/ (git-ignored). The files hold real user data: do not commit or share them.

  Needs:
    - your IP allowed on both Azure firewalls (Scripts/allow-my-ip.ps1)
    - SQL Server: PowerShell module "SqlServer" (installed for the current user on first run)
    - Postgres: pg_dump on PATH, or Docker Desktop running (uses the postgres:17 image)

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File Scripts/export-azure-db.ps1
  powershell -ExecutionPolicy Bypass -File Scripts/export-azure-db.ps1 -SkipPostgres
#>
param(
    [string]$EnvFile = (Join-Path $PSScriptRoot "..\.azure-db.env"),
    [string]$OutRoot = (Join-Path $PSScriptRoot "..\db-export"),
    [switch]$SkipSqlServer,
    [switch]$SkipPostgres
)

$ErrorActionPreference = "Stop"

function Read-EnvFile([string]$path) {
    if (-not (Test-Path $path)) { throw "Missing $path (copy .azure-db.env.example and fill it in)." }
    $values = @{}
    foreach ($line in Get-Content $path -Encoding UTF8) {
        $t = $line.Trim()
        if ($t -eq "" -or $t.StartsWith("#")) { continue }
        $i = $t.IndexOf("=")
        if ($i -lt 1) { continue }
        $values[$t.Substring(0, $i).Trim()] = $t.Substring($i + 1).Trim().Trim('"')
    }
    return $values
}

$envValues = Read-EnvFile $EnvFile
$outDir = Join-Path $OutRoot (Get-Date -Format "yyyyMMdd-HHmmss")
New-Item -ItemType Directory -Force $outDir | Out-Null
$outDir = (Resolve-Path $outDir).Path
Write-Host "Output: $outDir"

# ---------------------------------------------------------------- Azure SQL
function Export-SqlServer([string]$connectionString, [string]$dir) {
    if (-not (Get-Module -ListAvailable SqlServer)) {
        Write-Host "Installing PowerShell module SqlServer (current user)..."
        Install-Module SqlServer -Scope CurrentUser -Force -AllowClobber
    }
    Import-Module SqlServer -DisableNameChecking

    $csb = New-Object Microsoft.Data.SqlClient.SqlConnectionStringBuilder $connectionString
    $dbName = $csb.InitialCatalog
    $sqlConnection = New-Object Microsoft.Data.SqlClient.SqlConnection $connectionString
    $serverConnection = New-Object Microsoft.SqlServer.Management.Common.ServerConnection $sqlConnection
    $server = New-Object Microsoft.SqlServer.Management.Smo.Server $serverConnection
    $db = $server.Databases[$dbName]
    if ($null -eq $db) { throw "Database $dbName not found on $($csb.DataSource)." }

    $file = Join-Path $dir "sqlserver_$dbName.sql"
    $scripter = New-Object Microsoft.SqlServer.Management.Smo.Scripter $server
    $o = $scripter.Options
    $o.ScriptSchema = $true
    $o.ScriptData = $true            # INSERT for every row
    $o.WithDependencies = $true      # tables in foreign-key order
    $o.DriAll = $true                # keys, defaults, checks, foreign keys
    $o.Indexes = $true
    $o.Triggers = $true
    $o.SchemaQualify = $true
    $o.NoCollation = $true
    $o.IncludeHeaders = $false
    $o.ScriptBatchTerminator = $true
    $o.AnsiPadding = $true
    $o.ToFileOnly = $true
    $o.AppendToFile = $false
    $o.Encoding = New-Object System.Text.UTF8Encoding $true
    $o.FileName = $file

    $objects = @()
    $objects += $db.Schemas | Where-Object { -not $_.IsSystemObject -and $_.Name -ne "dbo" }
    $objects += $db.Sequences
    $objects += $db.Tables | Where-Object { -not $_.IsSystemObject }
    $objects += $db.Views | Where-Object { -not $_.IsSystemObject }
    $objects += $db.UserDefinedFunctions | Where-Object { -not $_.IsSystemObject }
    $objects += $db.StoredProcedures | Where-Object { -not $_.IsSystemObject }
    $urns = [Microsoft.SqlServer.Management.Sdk.Sfc.Urn[]]($objects | ForEach-Object { $_.Urn })

    Write-Host "SQL Server: scripting $($urns.Count) objects of $dbName (schema + data)..."
    $scripter.EnumScript($urns) | Out-Null
    $sqlConnection.Dispose()
    Write-Host ("  -> {0} ({1:N1} MB)" -f $file, ((Get-Item $file).Length / 1MB))
}

# ---------------------------------------------------------------- Azure Postgres
function Export-Postgres([string]$url, [string]$dir) {
    # postgresql+asyncpg://user:pass@host:port/db?ssl=require -> parts (password via PGPASSWORD, not the command line)
    $uri = [System.Uri]($url -replace '^postgres(ql)?(\+\w+)?://', 'postgresql://')
    $userInfo = $uri.UserInfo.Split(":", 2)
    $user = [System.Uri]::UnescapeDataString($userInfo[0])
    $password = if ($userInfo.Count -gt 1) { [System.Uri]::UnescapeDataString($userInfo[1]) } else { "" }
    $dbName = $uri.AbsolutePath.TrimStart("/")
    $port = if ($uri.Port -gt 0) { $uri.Port } else { 5432 }
    $file = "postgres_$dbName.sql"

    $dumpArgs = @("--no-owner", "--no-privileges", "--clean", "--if-exists", "--encoding=UTF8")
    Write-Host "Postgres: dumping $dbName from $($uri.Host) (schema + data)..."

    $env:PGPASSWORD = $password
    $env:PGSSLMODE = "require"
    try {
        if (Get-Command pg_dump -ErrorAction SilentlyContinue) {
            & pg_dump -h $uri.Host -p $port -U $user -d $dbName @dumpArgs -f (Join-Path $dir $file)
        }
        elseif (Get-Command docker -ErrorAction SilentlyContinue) {
            & docker run --rm -e PGPASSWORD -e PGSSLMODE -v "${dir}:/out" postgres:17 `
                pg_dump -h $uri.Host -p $port -U $user -d $dbName @dumpArgs -f "/out/$file"
        }
        else {
            throw "Need pg_dump on PATH or Docker Desktop running for the Postgres dump."
        }
        if ($LASTEXITCODE -ne 0) { throw "pg_dump failed for $dbName (exit $LASTEXITCODE)." }
    }
    finally {
        Remove-Item Env:PGPASSWORD, Env:PGSSLMODE -ErrorAction SilentlyContinue
    }
    $path = Join-Path $dir $file
    Write-Host ("  -> {0} ({1:N1} MB)" -f $path, ((Get-Item $path).Length / 1MB))
}

if (-not $SkipSqlServer) {
    if (-not $envValues["SYSTEM_SQL_CONNECTION"]) { throw "SYSTEM_SQL_CONNECTION is not set in $EnvFile." }
    Export-SqlServer $envValues["SYSTEM_SQL_CONNECTION"] $outDir
}

if (-not $SkipPostgres) {
    foreach ($key in @("OPPONENT_DATABASE_URL", "RAG_DATABASE_URL")) {
        if ($envValues[$key]) { Export-Postgres $envValues[$key] $outDir }
        else { Write-Warning "$key is not set in $EnvFile; skipped." }
    }
}

Write-Host "Done. Files hold real user data: keep them out of git and do not share them."
