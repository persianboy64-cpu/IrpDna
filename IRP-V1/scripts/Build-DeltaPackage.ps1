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
$payloadSize = (Get-Item $payload).Length
$index = [System.Collections.Generic.List[object]]::new()
$headers = @{ 'User-Agent'='Arya-Release-Builder'; 'Accept'='application/vnd.github+json' }
$releases = @()
try {
  $releases = Invoke-RestMethod -Headers $headers -Uri 'https://api.github.com/repos/persianboy64-cpu/IrpDna/releases?per_page=100'
} catch {
  Write-Warning ("Unable to enumerate previous releases; no compatible deltas will be produced: " + $_.Exception.Message)
}
$releaseCandidates = @($releases | Where-Object {
  !$_.draft -and $_.tag_name -match '^arya-windows-v(.+)$' -and
  ($_.assets | Where-Object { $_.name -eq 'arya-payload.zip' }).Count -gt 0
} | Sort-Object published_at -Descending)
$counter = 0
foreach ($release in $releaseCandidates) {
  $baseVersion = $release.tag_name -replace '^arya-windows-v',''
  if ($baseVersion -eq $Version) { continue }
  $asset = $release.assets | Where-Object { $_.name -eq 'arya-payload.zip' } | Select-Object -First 1
  $counter++
  $baseDir = Join-Path $env:RUNNER_TEMP ("arya-base-" + $counter)
  $baseZip = Join-Path $env:RUNNER_TEMP ("arya-base-" + $counter + ".zip")
  $stage = Join-Path $env:RUNNER_TEMP ("arya-delta-stage-" + $counter)
  try {
    Invoke-WebRequest -Headers $headers -Uri $asset.browser_download_url -OutFile $baseZip
    Expand-Archive -Path $baseZip -DestinationPath $baseDir -Force
    $changed = [System.Collections.Generic.List[object]]::new()
    $deleted = [System.Collections.Generic.List[string]]::new()
    $entries = [System.Collections.Generic.List[string]]::new()
    Get-ChildItem -Path $CurrentDirectory -File -Recurse | ForEach-Object {
      $relative = [IO.Path]::GetRelativePath($CurrentDirectory, $_.FullName).Replace('\','/')
      $old = Join-Path $baseDir $relative
      $hash = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
      if (!(Test-Path $old) -or (Get-FileHash $old -Algorithm SHA256).Hash -ne $hash) {
        $changed.Add([ordered]@{ Path=$relative; Sha256=$hash })
        $entries.Add($_.FullName)
      }
    }
    Get-ChildItem -Path $baseDir -File -Recurse | ForEach-Object {
      $relative = [IO.Path]::GetRelativePath($baseDir, $_.FullName).Replace('\','/')
      if (!(Test-Path (Join-Path $CurrentDirectory $relative))) { $deleted.Add($relative) }
    }
    if ($changed.Count -eq 0 -and $deleted.Count -eq 0) { continue }
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
    New-Item -ItemType Directory -Force $stage | Out-Null
    foreach ($file in $entries) {
      $relative = [IO.Path]::GetRelativePath($CurrentDirectory, $file)
      $dest = Join-Path $stage $relative
      New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
      Copy-Item $file $dest
    }
    $deltaManifest = [ordered]@{ Version=$Version; BaseVersion=$baseVersion; Files=@($changed); Deleted=@($deleted) } | ConvertTo-Json -Depth 8
    Set-Content -Path (Join-Path $stage 'arya-delta.json') -Value $deltaManifest -Encoding utf8NoBOM
    $deltaName = "Arya-Delta-Windows-x64-v$Version-from-v$baseVersion.zip"
    $deltaPath = Join-Path $OutputDirectory $deltaName
    if (Test-Path $deltaPath) { Remove-Item $deltaPath -Force }
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $deltaPath -CompressionLevel Optimal
    $deltaSize = (Get-Item $deltaPath).Length
    if ($deltaSize -lt ($payloadSize * 0.95)) {
      $hash = (Get-FileHash $deltaPath -Algorithm SHA256).Hash.ToLowerInvariant()
      $index.Add([ordered]@{ baseVersion=$baseVersion; fileName=$deltaName; sha256=$hash; sizeBytes=[long]$deltaSize })
      Write-Host "Delta ready: $baseVersion -> $Version ($deltaSize bytes)"
    } else {
      Remove-Item $deltaPath -Force
      Write-Host "Delta skipped because it is not meaningfully smaller: $baseVersion"
    }
  } catch {
    Write-Warning ("Delta for base version $baseVersion failed: " + $_.Exception.Message)
  } finally {
    if (Test-Path $baseDir) { Remove-Item $baseDir -Recurse -Force -ErrorAction SilentlyContinue }
    if (Test-Path $baseZip) { Remove-Item $baseZip -Force -ErrorAction SilentlyContinue }
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue }
  }
}
$indexPath = Join-Path $OutputDirectory 'delta-index.json'
@($index) | ConvertTo-Json -Depth 6 | Set-Content -Path $indexPath -Encoding utf8NoBOM
"DELTA_COUNT=$($index.Count)" | Out-File -FilePath $env:GITHUB_OUTPUT -Append
"DELTA_INDEX=$indexPath" | Out-File -FilePath $env:GITHUB_OUTPUT -Append
