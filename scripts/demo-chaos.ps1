# SolidarityGrid chaos demo
# Requires: Docker Desktop running + PowerShell

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

Write-Host "==> Ensuring stack is up..." -ForegroundColor Cyan
docker compose up -d --build
if ($LASTEXITCODE -ne 0) {
    throw "docker compose up failed (exit $LASTEXITCODE). Check Docker Desktop is running and you have network access to pull images."
}

Write-Host "==> Waiting for nginx on :8080..." -ForegroundColor Cyan
$ready = $false
for ($i = 0; $i -lt 60; $i++) {
    try {
        $r = Invoke-WebRequest -Uri "http://localhost:8080/health" -UseBasicParsing -TimeoutSec 2
        if ($r.StatusCode -eq 200) { $ready = $true; break }
    } catch { }
    Start-Sleep -Seconds 2
}
if (-not $ready) { throw "Stack did not become ready in time. Is Docker Desktop running?" }

$txId = "TX-chaos-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
Write-Host "==> Sending payment $txId (this takes ~10s if no failure)..." -ForegroundColor Cyan

$payJob = Start-Job -ScriptBlock {
    param($id)
    try {
        $body = @{
            externalTransactionId = $id
            amount = 10.5
            currency = "EUR"
        } | ConvertTo-Json
        Invoke-RestMethod -Uri "http://localhost:8080/pay" -Method Post -Body $body -ContentType "application/json" -TimeoutSec 120
    } catch {
        $_.Exception.Message
    }
} -ArgumentList $txId

Write-Host "==> Waiting a few seconds so a node owns the transaction..." -ForegroundColor Cyan
Start-Sleep -Seconds 4

# Prefer stopping whichever node is logging progress; fall back to node1.
$target = "node1"
foreach ($n in @("node1", "node2", "node3")) {
    $logs = docker logs $n --since 30s 2>$null
    if ($logs -match [regex]::Escape($txId) -and $logs -match "Processing") {
        $target = $n
        break
    }
}

Write-Host "==> Stopping $target mid-flight..." -ForegroundColor Yellow
docker stop $target | Out-Host

Write-Host "==> Waiting for client response / recovery..." -ForegroundColor Cyan
$result = Receive-Job -Job $payJob -Wait
Remove-Job $payJob

Write-Host "`n==> Client result:" -ForegroundColor Green
$result | Format-List | Out-Host

Write-Host "==> Recent logs (survivors):" -ForegroundColor Cyan
foreach ($n in @("node1", "node2", "node3")) {
    Write-Host "`n----- $n -----" -ForegroundColor DarkGray
    docker logs $n --since 2m 2>$null | Select-String -Pattern $txId, "offline", "orphan", "claimed", "completed", "canceled" | ForEach-Object { $_.Line }
}

Write-Host "`nTip: docker start $target   # bring the killed node back" -ForegroundColor DarkGray
