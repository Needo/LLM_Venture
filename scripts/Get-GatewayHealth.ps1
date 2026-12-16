#Requires -Version 5.1
<#
.SYNOPSIS
    Checks the Universal LLM Gateway's health endpoint and prints per-provider status.

.EXAMPLE
    .\scripts\Get-GatewayHealth.ps1

.EXAMPLE
    .\scripts\Get-GatewayHealth.ps1 -BaseUrl "http://localhost:5080"
#>
param(
    [string]$BaseUrl = "http://localhost:5080"
)

$ErrorActionPreference = "Stop"

try {
    $response = Invoke-RestMethod -Uri "$BaseUrl/api/health" -Method Get
}
catch {
    Write-Host "Could not reach the gateway at $BaseUrl. Is 'dotnet run' still running?" -ForegroundColor Red
    throw
}

Write-Host "Gateway status: $($response.status)" -ForegroundColor $(if ($response.status -eq "healthy") { "Green" } else { "Yellow" })
Write-Host ""

foreach ($p in $response.providers) {
    $color = if ($p.isHealthy) { "Green" } else { "Red" }
    $latency = if ($p.latencyMs) { "{0:N0} ms" -f $p.latencyMs } else { "n/a" }
    Write-Host ("  [{0}] {1,-20} latency: {2}" -f ($(if ($p.isHealthy) { "OK" } else { "FAIL" })), $p.provider, $latency) -ForegroundColor $color
    if ($p.message) {
        Write-Host "        $($p.message)" -ForegroundColor DarkGray
    }
}
