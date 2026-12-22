$ErrorActionPreference = "Stop"
$root = (Get-Location).Path
$server = Join-Path $root "artifacts/local-server/IRP.Api.exe"
if (!(Test-Path $server)) { throw "Published local API executable was not found: $server" }

$temp = Join-Path $env:TEMP ("arya-smoke-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force $temp | Out-Null
$stdout = Join-Path $temp "api.out.log"
$stderr = Join-Path $temp "api.err.log"
$port = 5197
$url = "http://127.0.0.1:$port"
$env:ASPNETCORE_URLS = $url
$env:ASPNETCORE_ENVIRONMENT = "Production"
$databaseConfigPath = Join-Path $env:ProgramData "AryaContractorManagement\database.json"
if (!(Test-Path $databaseConfigPath)) { throw "Local PostgreSQL connection configuration is missing." }
$env:ConnectionStrings__Irp = (Get-Content $databaseConfigPath -Raw | ConvertFrom-Json).connectionString
$env:Jwt__Issuer = "Arya.Smoke"
$env:Jwt__Audience = "Arya.Smoke.Client"
$env:Jwt__SigningKey = "smoke-test-signing-key-which-is-longer-than-thirty-two-characters"
$env:IRP_ADMIN_USERNAME = "admin"
$env:IRP_ADMIN_PASSWORD = "SmokeAdmin@12345"
$process = $null

function Invoke-Api($Method, $Path, $Token, $Body = $null) {
    $headers = @{}
    if ($Token) { $headers.Authorization = "Bearer $Token" }
    $params = @{ Method = $Method; Uri = ($url + $Path); Headers = $headers; UseBasicParsing = $true }
    if ($null -ne $Body) {
        $params.ContentType = "application/json"
        $params.Body = ($Body | ConvertTo-Json -Depth 20 -Compress)
    }
    return Invoke-WebRequest @params
}

try {
    $process = Start-Process -FilePath $server -WorkingDirectory (Split-Path $server) -PassThru -WindowStyle Hidden -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    $ready = $false
    for ($i = 0; $i -lt 60; $i++) {
        if ($process.HasExited) { throw "Local API exited during startup. $((Get-Content $stderr -Raw -ErrorAction SilentlyContinue))" }
        try {
            $health = Invoke-WebRequest -Uri "$url/health/ready" -UseBasicParsing -TimeoutSec 2
            if ($health.StatusCode -eq 200) { $ready = $true; break }
        } catch { Start-Sleep -Milliseconds 500 }
    }
    if (!$ready) { throw "Local API did not become ready. $((Get-Content $stderr -Raw -ErrorAction SilentlyContinue))" }

    $login = Invoke-Api POST "/api/auth/login" $null @{ username = "admin"; password = "SmokeAdmin@12345" }
    $adminToken = ($login.Content | ConvertFrom-Json).accessToken
    if (!$adminToken) { throw "Admin login failed." }

    $seedWeights = Invoke-Api GET "/api/operations/weight" $adminToken
    $seedWeightRows = @($seedWeights.Content | ConvertFrom-Json)
    if ($seedWeights.StatusCode -ne 200 -or $seedWeightRows.Count -lt 300) {
        throw "The first-run PostgreSQL database must retain at least 300 permanent sample weight operations."
    }

    $users = Invoke-Api GET "/api/users" $adminToken
    if ($users.StatusCode -ne 200) { throw "Admin user list access failed." }

    $created = Invoke-Api POST "/api/users" $adminToken @{ username = "viewer"; password = "ViewerSmoke@12345"; role = "Viewer" }
    if ($created.StatusCode -ne 201) { throw "Admin could not create a Viewer account." }

    $managerCreated = Invoke-Api POST "/api/users" $adminToken @{ username = "manager"; password = "ManagerSmoke@12345"; role = "Manager" }
    if ($managerCreated.StatusCode -ne 201) { throw "Admin could not create a Manager account." }
    $managerLogin = Invoke-Api POST "/api/auth/login" $null @{ username = "manager"; password = "ManagerSmoke@12345" }
    $managerToken = ($managerLogin.Content | ConvertFrom-Json).accessToken
    if (!$managerToken) { throw "Manager login failed." }
    $managerContractor = Invoke-Api POST "/api/contractors" $managerToken @{ name = "Manager Smoke Contractor"; contractStartDate = "2026-12-09" }
    if ($managerContractor.StatusCode -ne 201) { throw "Manager should be able to manage contractor master data." }

    $managerContractorData = $managerContractor.Content | ConvertFrom-Json
    $contractorId = $managerContractorData.id
    $device = Invoke-Api POST "/api/devices" $managerToken @{
        code = "SMOKE-TRUCK"; name = "Smoke Truck"; type = "کامیون"; workRole = "بارگیرنده"; contractorId = $contractorId; identityMode = "name"
    }
    if ($device.StatusCode -ne 201) { throw "Manager could not register a contractor device." }
    $rate = Invoke-Api POST "/api/rates" $managerToken @{
        effectiveDate = "2026-12-09"; deviceCode = ""; rateType = "وزنی"; amount = 1000
    }
    if ($rate.StatusCode -ne 201) { throw "Manager could not register an effective weight rate." }

    $operatorCreated = Invoke-Api POST "/api/users" $adminToken @{ username = "operator"; password = "OperatorSmoke@12345"; role = "Operator" }
    if ($operatorCreated.StatusCode -ne 201) { throw "Admin could not create an Operator account." }
    $operatorLogin = Invoke-Api POST "/api/auth/login" $null @{ username = "operator"; password = "OperatorSmoke@12345" }
    $operatorToken = ($operatorLogin.Content | ConvertFrom-Json).accessToken
    if (!$operatorToken) { throw "Operator login failed." }

    $operatorOperationAllowed = $false
    try {
        Invoke-Api POST "/api/operations/weight" $operatorToken @{
            operationDate = "2026-12-09"; deviceCode = "UNKNOWN"; baseName = "Smoke"; workGroup = "Test"; weight = 1; services = 1
        } | Out-Null
    } catch {
        $status = [int]$_.Exception.Response.StatusCode
        if ($status -eq 400) { $operatorOperationAllowed = $true } elseif ($status -ne 403) { throw }
    }
    if (!$operatorOperationAllowed) { throw "Operator role should be allowed to submit operational entries." }

    $validOperation = Invoke-Api POST "/api/operations/weight" $operatorToken @{
        operationDate = "2026-12-09"; operationTime = "08:30"; deviceCode = "SMOKE-TRUCK";
        baseName = "Smoke Base"; workGroup = "Test"; cargoType = "کلینکر";
        origin = "معدن"; pella = "پله آزمایشی"; destination = "کارخانه"; weight = 2; services = 1
    }
    if ($validOperation.StatusCode -ne 201 -or ($validOperation.Content | ConvertFrom-Json).destination -ne "کارخانه") { throw "Operator could not create a valid weight operation with the new fields." }

    $hourV2 = Invoke-Api POST "/api/operations/hours" $operatorToken @{
        operationDate = "2026-12-09"; deviceCode = "SMOKE-TRUCK"; regularHours = 8; overtimeHours = 0;
        startTime = "07:00"; endTime = "16:00"; breakHours = 1; workType = "موظفی"; isApproved = $true; notes = "تست ساعات"
    }
    if ($hourV2.StatusCode -ne 201 -or !($hourV2.Content | ConvertFrom-Json).isApproved) { throw "New hours fields were not persisted." }

    $smokeFuelTypeName = "SMOKE-POSTGRESQL-" + [Guid]::NewGuid().ToString("N").Substring(0, 8)
    $smokeFuelType = Invoke-Api POST "/api/fuel/types" $managerToken @{ name = $smokeFuelTypeName }
    if ($smokeFuelType.StatusCode -ne 201) { throw "Manager could not create an isolated fuel type for inventory acceptance." }

    $financeBefore = Invoke-Api GET "/api/finance/summary" $managerToken
    $initialExpense = [decimal](($financeBefore.Content | ConvertFrom-Json).expense)

    $fuelPurchase = Invoke-Api POST "/api/fuel/purchases" $managerToken @{
        operationDate = "2026-12-09"; fuelType = $smokeFuelTypeName; quantity = 100; unitPrice = 1000; supplier = "SMOKE"
    }
    if ($fuelPurchase.StatusCode -ne 201) { throw "Manager could not add fuel to the central tank." }
    $fuelOperation = Invoke-Api POST "/api/operations/fuel" $operatorToken @{
        operationDate = "2026-12-09"; deviceCode = "SMOKE-TRUCK"; fuelType = $smokeFuelTypeName; purchase = 0; consumption = 10
    }
    if ($fuelOperation.StatusCode -ne 201) { throw "Operator could not create a fuel operation." }
    $fuelRows = Invoke-Api GET "/api/operations/fuel?from=2026-12-09&to=2026-12-09&deviceCode=SMOKE-TRUCK" $operatorToken
    $fuelData = @($fuelRows.Content | ConvertFrom-Json)
    if ($fuelRows.StatusCode -ne 200 -or $fuelData.Count -ne 1 -or [decimal]$fuelData[0].balance -ne 90) {
        throw "Fuel balance query did not return the expected filtered balance."
    }
    $fuelTypes = Invoke-Api GET "/api/fuel/types" $managerToken
    if (@($fuelTypes.Content | ConvertFrom-Json).Count -lt 3 -or @($fuelTypes.Content | ConvertFrom-Json | Where-Object name -eq $smokeFuelTypeName).Count -ne 1) { throw "Default or newly created fuel types were not persisted." }
    $financeSummary = Invoke-Api GET "/api/finance/summary" $managerToken
    if ([decimal](($financeSummary.Content | ConvertFrom-Json).expense) - $initialExpense -ne 100000) { throw "Fuel purchase was not recorded in finance expenses." }
    $incomeEntry = Invoke-Api POST "/api/finance/transactions" $managerToken @{
        transactionDate = "2026-12-09"; direction = "income"; category = "Smoke income"; amount = 250000; party = "SMOKE"
    }
    if ($incomeEntry.StatusCode -ne 201) { throw "Finance income entry failed." }

    $operatorMasterDataDenied = $false
    try { Invoke-Api POST "/api/contractors" $operatorToken @{ name = "Operator Must Not Create" } | Out-Null }
    catch { if ([int]$_.Exception.Response.StatusCode -eq 403) { $operatorMasterDataDenied = $true } else { throw } }
    if (!$operatorMasterDataDenied) { throw "Operator must not be allowed to create master-data contractors." }

    $viewerLogin = Invoke-Api POST "/api/auth/login" $null @{ username = "viewer"; password = "ViewerSmoke@12345" }
    $viewerToken = ($viewerLogin.Content | ConvertFrom-Json).accessToken
    if (!$viewerToken) { throw "Viewer login failed." }

    $read = Invoke-Api GET "/api/contractors" $viewerToken
    if ($read.StatusCode -ne 200) { throw "Viewer should be able to read contractor data." }

    $writeDenied = $false
    try { Invoke-Api POST "/api/contractors" $viewerToken @{ name = "Viewer Must Not Create" } | Out-Null }
    catch {
        $status = [int]$_.Exception.Response.StatusCode
        if ($status -eq 403) { $writeDenied = $true } else { throw }
    }
    if (!$writeDenied) { throw "Viewer write access was not denied." }

    $changePassword = Invoke-Api POST "/api/auth/change-password" $viewerToken @{ currentPassword = "ViewerSmoke@12345"; newPassword = "ViewerSmoke@67890" }
    if ($changePassword.StatusCode -ne 204) { throw "Self-service password change failed for Viewer role." }

    $report = Invoke-Api GET "/api/reports/contractor-monthly" $adminToken
    if ($report.StatusCode -ne 200) { throw "Monthly contractor report endpoint failed." }
    $reportRows = @($report.Content | ConvertFrom-Json)
    $contractorReport = $reportRows | Where-Object { $_.contractorName -eq "Manager Smoke Contractor" } | Select-Object -First 1
    if (!$contractorReport) { throw "Monthly report did not include the contractor's operation." }
    if ([decimal]$contractorReport.weight -ne 2 -or [int]$contractorReport.services -ne 1) { throw "Monthly report weight/service totals are incorrect." }
    if ([decimal]$contractorReport.grossAmount -ne 2000 -or [decimal]$contractorReport.retentionAmount -ne 200 -or [decimal]$contractorReport.netAmount -ne 1800) { throw "Monthly report gross, retention or net calculation is incorrect." }

    $xlsxReport = Invoke-WebRequest -Uri "$url/api/reports/contractor-monthly-xlsx" -Headers @{ Authorization = "Bearer $adminToken" } -UseBasicParsing
    if ($xlsxReport.StatusCode -ne 200 -or $xlsxReport.Headers["Content-Type"] -notlike "*spreadsheetml*") { throw "Monthly contractor Excel export failed." }

    $backupPath = Join-Path $temp "backup.json"
    $backup = Invoke-WebRequest -Uri "$url/api/admin/backup" -Headers @{ Authorization = "Bearer $adminToken" } -UseBasicParsing
    if ($backup.StatusCode -ne 200) { throw "Admin JSON backup export failed." }
    [System.IO.File]::WriteAllText($backupPath, $backup.Content)
    $backupJson = Get-Content $backupPath -Raw | ConvertFrom-Json
    if ($backupJson.format -ne "arya-json-backup-v1") { throw "Backup format marker is invalid." }
    if ($backupJson.users | Where-Object { $_.PSObject.Properties.Name -contains "PasswordHash" }) { throw "Backup must not export password hashes." }
    if (!$backupJson.fuelTypes -or !$backupJson.fuelPurchases -or !$backupJson.financialTransactions) { throw "Backup omitted fuel inventory or finance data." }

    # Verify the exact authentication-bypass mode used by the pre-release Windows desktop.
    if ($process -and !$process.HasExited) {
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
        $process.WaitForExit(5000)
    }
    $env:IRP_PREVIEW_AUTH_BYPASS = "true"
    $previewStdout = Join-Path $temp "preview-api.out.log"
    $previewStderr = Join-Path $temp "preview-api.err.log"
    $process = Start-Process -FilePath $server -WorkingDirectory (Split-Path $server) -PassThru -WindowStyle Hidden -RedirectStandardOutput $previewStdout -RedirectStandardError $previewStderr
    $previewReady = $false
    for ($i = 0; $i -lt 60; $i++) {
        if ($process.HasExited) { throw "Preview API exited during startup. $((Get-Content $previewStderr -Raw -ErrorAction SilentlyContinue))" }
        try {
            $health = Invoke-WebRequest -Uri "$url/health/ready" -UseBasicParsing -TimeoutSec 2
            if ($health.StatusCode -eq 200) { $previewReady = $true; break }
        } catch { Start-Sleep -Milliseconds 500 }
    }
    if (!$previewReady) { throw "Preview API did not become ready. $((Get-Content $previewStderr -Raw -ErrorAction SilentlyContinue))" }

    $previewStatus = Invoke-Api GET "/api/auth/preview-status" $null
    if ($previewStatus.StatusCode -ne 200 -or !(($previewStatus.Content | ConvertFrom-Json).enabled)) {
        throw "Preview authentication bypass was not enabled in the local API."
    }

    $previewLoginBlocked = $false
    try { Invoke-Api POST "/api/auth/login" $null @{ username = "admin"; password = "SmokeAdmin@12345" } | Out-Null }
    catch {
        if ([int]$_.Exception.Response.StatusCode -eq 403) { $previewLoginBlocked = $true } else { throw }
    }
    if (!$previewLoginBlocked) { throw "Password login must be blocked in preview mode." }

    $previewUsersBlocked = $false
    try { Invoke-Api GET "/api/users" $null | Out-Null }
    catch {
        if ([int]$_.Exception.Response.StatusCode -eq 403) { $previewUsersBlocked = $true } else { throw }
    }
    if (!$previewUsersBlocked) { throw "Preview Manager must not access user management." }

    $previewContractors = Invoke-Api GET "/api/contractors" $null
    if ($previewContractors.StatusCode -ne 200) { throw "Preview Manager should enter the application and read contractor data." }

    Write-Host "PASS: standard RBAC, reports, backup, and Windows preview mode (direct access, password login blocked, user management denied)."
}
finally {
    if ($process -and !$process.HasExited) { Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue }
    Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item Env:ASPNETCORE_URLS, Env:ASPNETCORE_ENVIRONMENT, Env:IRP_PREVIEW_AUTH_BYPASS, Env:ConnectionStrings__Irp, Env:Jwt__Issuer, Env:Jwt__Audience, Env:Jwt__SigningKey, Env:IRP_ADMIN_USERNAME, Env:IRP_ADMIN_PASSWORD -ErrorAction SilentlyContinue
}
