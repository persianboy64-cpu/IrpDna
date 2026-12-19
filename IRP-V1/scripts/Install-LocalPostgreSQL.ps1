param(
    [Parameter(Mandatory = $true)][string]$InstallerPath,
    [string]$ConfigPath = "$env:ProgramData\AryaContractorManagement\database.json"
)
$ErrorActionPreference = "Stop"
$serviceName = "AryaPostgreSQL"
$installRoot = Join-Path $env:ProgramFiles "PostgreSQL\18"
$dataRoot = Join-Path $env:ProgramData "AryaContractorManagement\PostgreSQL"
$port = 54329
$database = "arya"
$dbUser = "arya_app"

function New-StrongPassword {
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $bytes = New-Object byte[] 36
        $rng.GetBytes($bytes)
        return [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+','A').Replace('/','B')
    } finally { $rng.Dispose() }
}
function Invoke-Psql([string]$Exe, [string]$Sql, [string]$Password) {
    $env:PGPASSWORD = $Password
    try {
        & $Exe -h 127.0.0.1 -p $port -U postgres -d postgres -v ON_ERROR_STOP=1 -c $Sql
        if ($LASTEXITCODE -ne 0) { throw "PostgreSQL command failed with exit code $LASTEXITCODE." }
    } finally { Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue }
}
New-Item -ItemType Directory -Force (Split-Path $ConfigPath) | Out-Null
if (Test-Path $ConfigPath) {
    $existing = Get-Content $ConfigPath -Raw | ConvertFrom-Json
    if ([string]::IsNullOrWhiteSpace([string]$existing.connectionString)) { throw "Existing PostgreSQL connection configuration is invalid." }
    $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($null -eq $service) { throw "Saved database configuration exists but PostgreSQL service '$serviceName' is missing. Repair PostgreSQL before continuing." }
    if ($service.Status -ne "Running") { Start-Service $serviceName }
    Write-Host "Existing Arya PostgreSQL service and data are retained."
    exit 0
}
if (!(Test-Path -LiteralPath $InstallerPath)) { throw "Bundled PostgreSQL installer was not found: $InstallerPath" }
$signature = Get-AuthenticodeSignature -FilePath $InstallerPath
if ($signature.Status -ne "Valid" -or $signature.SignerCertificate.Subject -notmatch "EnterpriseDB") {
    throw "PostgreSQL installer signature could not be verified as an authentic EnterpriseDB package."
}
$superPassword = New-StrongPassword
$appPassword = New-StrongPassword
$service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($null -eq $service) {
    $arguments = @(
        "--mode", "unattended", "--unattendedmodeui", "none",
        "--prefix", "`"$installRoot`"", "--datadir", "`"$dataRoot`"",
        "--serverport", "$port", "--servicename", $serviceName,
        "--superaccount", "postgres", "--superpassword", $superPassword,
        "--servicepassword", $superPassword,
        "--disable-components", "pgAdmin,stackbuilder"
    )
    $process = Start-Process -FilePath $InstallerPath -ArgumentList $arguments -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "PostgreSQL installer failed with exit code $($process.ExitCode)." }
}
$service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($null -eq $service) { throw "PostgreSQL service was not registered by the installer." }
if ($service.Status -ne "Running") { Start-Service $serviceName }
$psql = Join-Path $installRoot "bin\psql.exe"
if (!(Test-Path $psql)) { throw "PostgreSQL command-line tools were not installed: $psql" }
$ready = $false
for ($i=0; $i -lt 60; $i++) {
    try {
        $env:PGPASSWORD = $superPassword
        & $psql -h 127.0.0.1 -p $port -U postgres -d postgres -tAc "SELECT 1" *> $null
        if ($LASTEXITCODE -eq 0) { $ready = $true; break }
    } catch { }
    finally { Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue }
    Start-Sleep -Seconds 2
}
if (!$ready) { throw "PostgreSQL did not become ready within 120 seconds." }
$escapedPassword = $appPassword.Replace("'","''")
Invoke-Psql $psql "CREATE ROLE $dbUser LOGIN PASSWORD '$escapedPassword';" $superPassword
Invoke-Psql $psql "CREATE DATABASE $database OWNER $dbUser ENCODING 'UTF8';" $superPassword
Invoke-Psql $psql "ALTER SYSTEM SET listen_addresses = '127.0.0.1';" $superPassword
Invoke-Psql $psql "ALTER SYSTEM SET max_connections = '150';" $superPassword
Restart-Service $serviceName -Force
$ready = $false
for ($i=0; $i -lt 60; $i++) {
    try {
        $env:PGPASSWORD = $superPassword
        & $psql -h 127.0.0.1 -p $port -U postgres -d postgres -tAc "SELECT 1" *> $null
        if ($LASTEXITCODE -eq 0) { $ready = $true; break }
    } catch { }
    finally { Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue }
    Start-Sleep -Seconds 2
}
if (!$ready) { throw "PostgreSQL did not restart successfully after local-only network configuration." }
$connectionString = "Host=127.0.0.1;Port=$port;Database=$database;Username=$dbUser;Password=$appPassword;Pooling=true;Minimum Pool Size=2;Maximum Pool Size=100;Timeout=10;Command Timeout=30;SSL Mode=Disable"
$config = [ordered]@{ provider="PostgreSQL"; version="18"; connectionString=$connectionString; createdAtUtc=[DateTime]::UtcNow.ToString("o") } | ConvertTo-Json
[IO.File]::WriteAllText($ConfigPath, $config, [Text.UTF8Encoding]::new($false))
& icacls.exe $ConfigPath /inheritance:r /grant:r "*S-1-5-18:F" "*S-1-5-32-544:F" "*S-1-5-32-545:R" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Could not secure the PostgreSQL connection configuration ACL." }
Write-Host "Arya PostgreSQL was installed and initialized successfully."
