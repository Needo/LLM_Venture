#Requires -Version 5.1
<#
.SYNOPSIS
    Sends a test chat completion through the Universal LLM Gateway.

.DESCRIPTION
    Non-streaming by default; pass -Stream to watch Server-Sent Event chunks
    arrive live, the same shape OpenAI's streaming API uses.

    Ctrl+C works properly in the streaming path (it's implemented with a
    polling wait rather than a raw blocking .NET call, since PowerShell can't
    interrupt a synchronous GetAwaiter().GetResult() with Ctrl+C). There's
    also a -TimeoutSeconds safety net in case a model hangs.

.EXAMPLE
    .\scripts\Test-GatewayChat.ps1
    Uses the key saved by Bootstrap-GatewayApiKey.ps1 and the "local-fast" alias.

.EXAMPLE
    .\scripts\Test-GatewayChat.ps1 -Model "auto" -Message "Explain quantum entanglement in one sentence."

.EXAMPLE
    .\scripts\Test-GatewayChat.ps1 -Model "mistral:latest" -Stream

.EXAMPLE
    .\scripts\Test-GatewayChat.ps1 -ApiKey "gw_live_xxxxx" -Model "local-large" -TimeoutSeconds 300
#>
param(
    [string]$BaseUrl = "http://localhost:5080",
    [string]$ApiKey,
    [string]$Model = "local-fast",
    [string]$Message = "Say hi in five words.",
    [switch]$Stream,
    [int]$TimeoutSeconds = 180
)

$ErrorActionPreference = "Stop"

if (-not $ApiKey) {
    $keyFile = Join-Path $PSScriptRoot ".gateway-api-key.txt"
    if (Test-Path $keyFile) {
        $ApiKey = (Get-Content $keyFile -Raw).Trim()
    }
    else {
        Write-Host "No -ApiKey given and no saved key found at $keyFile." -ForegroundColor Red
        Write-Host "Run .\scripts\Bootstrap-GatewayApiKey.ps1 first, or pass -ApiKey explicitly." -ForegroundColor Yellow
        exit 1
    }
}

$bodyObject = @{
    model    = $Model
    stream   = [bool]$Stream
    messages = @(@{ role = "user"; content = $Message })
}
$bodyJson = $bodyObject | ConvertTo-Json -Depth 5

Write-Host "POST $BaseUrl/v1/chat/completions  (model: $Model, stream: $([bool]$Stream))" -ForegroundColor Cyan
Write-Host "  `"$Message`"" -ForegroundColor DarkGray
Write-Host ""

if (-not $Stream) {
    $headers = @{ "Authorization" = "Bearer $ApiKey"; "Content-Type" = "application/json" }
    try {
        $response = Invoke-RestMethod -Uri "$BaseUrl/v1/chat/completions" -Method Post -Headers $headers -Body $bodyJson -TimeoutSec $TimeoutSeconds
    }
    catch {
        Write-Host "Request failed:" -ForegroundColor Red
        if ($_.ErrorDetails.Message) { Write-Host $_.ErrorDetails.Message -ForegroundColor Red }
        throw
    }

    Write-Host "Provider: $($response.provider)   Model: $($response.model)   Finish: $($response.choices[0].finish_reason)" -ForegroundColor DarkGray
    if ($response.usage) {
        Write-Host "Usage: $($response.usage.prompt_tokens) prompt + $($response.usage.completion_tokens) completion = $($response.usage.total_tokens) tokens" -ForegroundColor DarkGray
    }
    Write-Host ""
    Write-Host $response.choices[0].message.content -ForegroundColor White
    return
}

# --- Streaming path -------------------------------------------------------
# Every wait below polls a short-lived Task instead of blocking on
# GetAwaiter().GetResult(), so Ctrl+C (caught here as a Console.CancelKeyPress
# handler) and the -TimeoutSeconds safety net can both interrupt cleanly —
# a raw synchronous .NET call can't be interrupted by PowerShell's Ctrl+C.

Add-Type -AssemblyName System.Net.Http -ErrorAction SilentlyContinue

$script:cancelled = $false
$cancelHandler = [ConsoleCancelEventHandler] {
    param($sender, $e)
    $e.Cancel = $true
    $script:cancelled = $true
    Write-Host ""
    Write-Host "Cancelling..." -ForegroundColor Yellow
}
[Console]::add_CancelKeyPress($cancelHandler)

function Wait-TaskWithCancellation {
    param([System.Threading.Tasks.Task]$Task, [int]$TimeoutSeconds)

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $completed = $false
    while (-not $completed) {
        try {
            $completed = $Task.Wait(200)
        }
        catch [System.AggregateException] {
            # Task.Wait wraps the task's own fault (e.g. a cancelled/timed-out
            # HttpClient request) in an AggregateException — unwrap it so the
            # caller sees the real cause instead of a raw PowerShell wrapper.
            throw $_.Exception.InnerException
        }
        if (-not $completed) {
            if ($script:cancelled) { throw [System.OperationCanceledException]::new("Cancelled by user (Ctrl+C).") }
            if ((Get-Date) -gt $deadline) { throw [System.TimeoutException]::new("No response within $TimeoutSeconds seconds.") }
        }
    }
    if ($Task.IsFaulted) { throw $Task.Exception.InnerException }
}

$client = $null
$responseMessage = $null
$reader = $null

try {
    $client = [System.Net.Http.HttpClient]::new()
    # HttpClient defaults to a 100-second Timeout even when you never set it
    # explicitly — set it to infinite so our own -TimeoutSeconds polling loop
    # above is the only thing that can time this request out.
    $client.Timeout = [System.Threading.Timeout]::InfiniteTimeSpan

    $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, "$BaseUrl/v1/chat/completions")
    $request.Headers.Add("Authorization", "Bearer $ApiKey")
    $request.Content = [System.Net.Http.StringContent]::new($bodyJson, [System.Text.Encoding]::UTF8, "application/json")

    $sendTask = $client.SendAsync($request, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead)
    Wait-TaskWithCancellation -Task $sendTask -TimeoutSeconds $TimeoutSeconds
    $responseMessage = $sendTask.Result

    if (-not $responseMessage.IsSuccessStatusCode) {
        $errorBody = $responseMessage.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        Write-Host "Request failed with HTTP $([int]$responseMessage.StatusCode):" -ForegroundColor Red
        Write-Host $errorBody -ForegroundColor Red
        exit 1
    }

    $httpStream = $responseMessage.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
    $reader = [System.IO.StreamReader]::new($httpStream)

    while (-not $reader.EndOfStream) {
        $lineTask = $reader.ReadLineAsync()
        Wait-TaskWithCancellation -Task $lineTask -TimeoutSeconds $TimeoutSeconds
        $line = $lineTask.Result

        if ([string]::IsNullOrWhiteSpace($line) -or -not $line.StartsWith("data:")) { continue }

        $payload = $line.Substring(5).Trim()
        if ($payload -eq "[DONE]") { break }

        try {
            $chunk = $payload | ConvertFrom-Json
            $delta = $chunk.choices[0].delta.content
            if ($delta) { Write-Host $delta -NoNewline -ForegroundColor White }
            if ($chunk.choices[0].finish_reason) {
                Write-Host ""
                Write-Host ""
                Write-Host "Finish: $($chunk.choices[0].finish_reason)" -ForegroundColor DarkGray
            }
        }
        catch {
            # Ignore malformed/partial lines rather than aborting the whole stream.
        }
    }

    Write-Host ""
}
catch [System.OperationCanceledException] {
    Write-Host "Stream cancelled." -ForegroundColor Yellow
}
catch [System.TimeoutException] {
    Write-Host $_.Exception.Message -ForegroundColor Red
    Write-Host "Tip: some dev2030 models (e.g. qwen3.5:latest) support 'thinking' and can take a while before visible content arrives. Try a bigger -TimeoutSeconds, or test with a small model like gemma3:1b first." -ForegroundColor Yellow
}
finally {
    [Console]::remove_CancelKeyPress($cancelHandler)
    if ($reader) { $reader.Dispose() }
    if ($responseMessage) { $responseMessage.Dispose() }
    if ($client) { $client.Dispose() }
}
