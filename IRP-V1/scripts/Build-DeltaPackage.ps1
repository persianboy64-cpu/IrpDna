param(
  [Parameter(Mandatory=$true)][string]$CurrentDirectory,
  [Parameter(Mandatory=$true)][string]$OutputDirectory,
  [Parameter(Mandatory=$true)][string]$Version
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$payload = Join-Path $OutputDirectory 'arya-payload.zip'
if (Test-Path $payload) { Remove-Item $payload -Force }
Compress-Archive -Path (Join-Path $CurrentDirectory '*') -DestinationPath $payload -CompressionLevel Optimal
$deltaPath = Join-Path $OutputDirectory ("Arya-Delta-Windows-x64-v{0}.zip" -f $Version)
$baseVersion = ''
$deltaReady = $false
try {
  $release = Invoke-RestMethod -Headers @{ 'User-Agent'='Arya-Release-Builder' } -Uri 'https://api.github.com/repos/persianboy64-cpu/IrpDna/releases/latest'
  $asset = $release.assets | Where-Object { $_.name -eq 'arya-payload.zip' } | Select-Object -First 1
  if ($asset -and $release.tag_name -match '^arya-windows-v(.+)$') {
    $baseVersion = $Matches[1]
    $baseDir = Join-Path $env:RUNNER_TEMP 'arya-base-payload'
    $baseZip = Join-Path $env:RUNNER_TEMP 'arya-base-payload.zip'
    if (Test-Path $baseDir) { Remove-Item $baseDir -Recurse -Force }
    Invoke-WebRequest -Headers @{ 'User-Agent'='Arya-Release-Builder' } -Uri $asset.browser_download_url -OutFile $baseZip
    Expand-Archive -Path $baseZip -DestinationPath $baseDir -Force
    $changed = @()
    $deleted = @()
    $entries = @()
    Get-ChildItem -Path $CurrentDirectory -File -Recurse | ForEach-Object {
      $relative = [IO.Path]::GetRelativePath($CurrentDirectory, $_.FullName).Replace('\','/')
      $old = Join-Path $baseDir $relative
      $hash = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
      if (!(Test-Path $old) -or (Get-FileHash $old -Algorithm SHA256).Hash -ne $hash) {
        $changed += [ordered]@{ Path=$relative; Sha256=$hash }
        $entries += $_.FullName
      }
    }
    Get-ChildItem -Path $baseDir -File -Recurse | ForEach-Object {
      $relative = [IO.Path]::GetRelativePath($baseDir, $_.FullName).Replace('\','/')
      if (!(Test-Path (Join-Path $CurrentDirectory $relative))) { $deleted += $relative }
    }
    if ($changed.Count -gt 0 -or $deleted.Count -gt 0) {
      if (Test-Path $deltaPath) { Remove-Item $deltaPath -Force }
      $stage = Join-Path $env:RUNNER_TEMP 'arya-delta-stage'
      if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
      New-Item -ItemType Directory -Force $stage | Out-Null
      foreach ($file in $entries) {
        $relative = [IO.Path]::GetRelativePath($CurrentDirectory, $file)
        $dest = Join-Path $stage $relative
        New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
        Copy-Item $file $dest
      }
      $manifest = [ordered]@{ Files=@($changed); Deleted=@($deleted) } | ConvertTo-Json -Depth 8
      Set-Content -Path (Join-Path $stage 'arya-delta.json') -Value $manifest -Encoding utf8NoBOM
      Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $deltaPath -CompressionLevel Optimal
      if ((Get-Item $deltaPath).Length -lt ((Get-Item $payload).Length * 0.8)) { $deltaReady = $true }
    }
  }
} catch {
  Write-Warning ("Delta package skipped; full installer remains available: " + $_.Exception.Message)
}
"DELTA_READY=$($deltaReady.ToString().ToLowerInvariant())" | Out-File -FilePath $env:GITHUB_OUTPUT -Append
"DELTA_BASE_VERSION=$baseVersion" | Out-File -FilePath $env:GITHUB_OUTPUT -Append
"DELTA_PATH=$deltaPath" | Out-File -FilePath $env:GITHUB_OUTPUT -Append
