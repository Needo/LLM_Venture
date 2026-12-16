#Requires -Version 5.1
<#
.SYNOPSIS
    Bootstraps the first Application + gateway API key using the Admin
    bootstrap secret (Admin:BootstrapKey in appsettings.Development.json).

.DESCRIPTION
    Creates an Application, then an API key scoped to it, and saves the
    plaintext key to scripts\.gateway-api-key.txt (gitignored) so
    Test-GatewayChat.ps1 can pick it up automatically. The gateway only
    ever stores a hash of this key — this is the one and only time it is
    shown in plaintext, so don't lose the saved file.

.EXAMPLE
    .\scripts\Bootstrap-GatewayApiKey.ps1

.EXAMPLE
    .\scripts\Bootstrap-GatewayApiKey.ps1 -AppName "dev2030-tests" -Scopes "llm.chat","llm.embeddings"
#>
param(
    [string]$BaseUrl = "http://localhost:5080",
    [string]$AdminKey = "dev-bootstrap-key-change-me",
    [string]$AppName = "my-first-app",
    [string[]]$Scopes = @("llm.chat"),
    [switch]$LocalOnly
)

$ErrorActionPreference = "Stop"
$headers = @{ "X-Admin-Key" = $AdminKey; "Content-Type" = "application/json" }

Write-Host "Creating application '$AppName'..." -ForegroundColor Cyan
$appBody = @{ name = $AppName } | ConvertTo-Json
try {
    $app = Invoke-RestMethod -Uri "$BaseUrl/api/admin/applications" -Method Post -Headers $headers -Body $appBody
}
catch {
    Write-Host "Failed to create application. Is the gateway running at $BaseUrl, and does Admin:BootstrapKey match '$AdminKey'?" -ForegroundColor Red
    throw
}
Write-Host "  Application id: $($app.id)" -ForegroundColor Green

Write-Host "Creating API key (scopes: $($Scopes -join ', '))..." -ForegroundColor Cyan
$keyBody = @{ scopes = $Scopes; local_only = [bool]$LocalOnly } | ConvertTo-Json
$key = Invoke-RestMethod -Uri "$BaseUrl/api/admin/applications/$($app.id)/keys" -Method Post -Headers $headers -Body $keyBody

Write-Host ""
Write-Host "  API key (shown once): $($key.api_key)" -ForegroundColor Green
Write-Host ""

$keyFile = Join-Path $PSScriptRoot ".gateway-api-key.txt"
Set-Content -Path $keyFile -Value $key.api_key -NoNewline
Write-Host "Saved to $keyFile (gitignored) so Test-GatewayChat.ps1 can find it automatically." -ForegroundColor DarkGray
