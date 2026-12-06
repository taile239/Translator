<#
.SYNOPSIS
  Fake AI server for testing Translator without a real API key.

.DESCRIPTION
  Imitates the Anthropic, OpenAI and Google Gemini APIs on http://localhost:8787 and returns
  obviously fake "translations" such as "[mock Japanese] Good morning". Nothing leaves this PC.
  Uses only what ships with Windows (PowerShell 5.1 + .NET Framework HttpListener); no admin needed.

  The key you save in Translator's Settings chooses what the server does. Any key works; a key that
  CONTAINS one of these words triggers an error instead:

    bad        key rejected          (Anthropic/OpenAI 401, Gemini 400 API_KEY_INVALID)
    nocredit   no credit left        (Anthropic 400 credit balance, OpenAI/Gemini 429 quota)
    ratelimit  rate limited          (429)
    busy       provider overloaded   (Anthropic 529, others 503)
    nomodel    model not found       (404)
    refuse     the AI declines       (Anthropic refusal, OpenAI refusal, Gemini blockReason)
    slow       answers after 5 seconds (to try cancelling)

.EXAMPLE
  # Window 1: start the server (Ctrl+C to stop)
  powershell -ExecutionPolicy Bypass -File tools\mock-ai-server.ps1

  # Window 2: start Translator pointed at it (the title bar then shows TEST MODE)
  set TRANSLATOR_TEST_ENDPOINT=http://localhost:8787
  bin\Release\Translator.exe
#>
param([int]$Port = 8787)

$ErrorActionPreference = 'Stop'

function Send-Json($ctx, [int]$status, $object) {
    $json = $object | ConvertTo-Json -Depth 10 -Compress
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($json)
    $ctx.Response.StatusCode = $status
    $ctx.Response.ContentType = 'application/json; charset=utf-8'
    $ctx.Response.ContentLength64 = $bytes.Length
    $ctx.Response.OutputStream.Write($bytes, 0, $bytes.Length)
    $ctx.Response.OutputStream.Close()
    Write-Host ("    -> {0}" -f $status) -ForegroundColor $(if ($status -lt 400) { 'Green' } else { 'Yellow' })
}

function Send-Error($ctx, $provider, [int]$status, [string]$message, [string]$code) {
    switch ($provider) {
        'anthropic' { $type = @{ 400 = 'invalid_request_error'; 401 = 'authentication_error'; 404 = 'not_found_error'; 429 = 'rate_limit_error'; 529 = 'overloaded_error' }[$status]
                      Send-Json $ctx $status @{ type = 'error'; error = @{ type = $type; message = $message } } }
        'openai'    { Send-Json $ctx $status @{ error = @{ message = $message; type = 'invalid_request_error'; code = $code } } }
        'gemini'    { Send-Json $ctx $status @{ error = @{ code = $status; message = $message; status = $code; details = @(@{ reason = $code }) } } }
    }
}

function Handle($ctx) {
    $req = $ctx.Request
    $path = $req.Url.AbsolutePath
    $reader = New-Object System.IO.StreamReader($req.InputStream, [System.Text.Encoding]::UTF8)
    $raw = $reader.ReadToEnd()

    # Which API is being called, and with which key?
    if ($path -like '/v1beta/*') { $provider = 'gemini'; $key = $req.Headers['x-goog-api-key'] }
    elseif ($req.Headers['Authorization']) { $provider = 'openai'; $key = $req.Headers['Authorization'] -replace '^Bearer\s+', '' }
    else { $provider = 'anthropic'; $key = $req.Headers['x-api-key'] }
    if (-not $key) { $key = '' }
    $shownKey = if ($key.Length -gt 4) { '...' + $key.Substring($key.Length - 4) } else { '(none)' }
    Write-Host ("{0:HH:mm:ss} {1} {2}  [{3}, key {4}]" -f (Get-Date), $req.HttpMethod, $path, $provider, $shownKey)

    # Basic request checks, so a wrong request from the app shows up as an error
    if ($key -eq '') { Send-Error $ctx $provider 401 'No API key sent' 'missing_key'; return }
    if ($provider -eq 'anthropic' -and -not $req.Headers['anthropic-version']) { Send-Error $ctx $provider 400 'anthropic-version header is required' ''; return }

    # Scenarios chosen by the key
    $k = $key.ToLowerInvariant()
    if ($k.Contains('slow')) { Write-Host '    (waiting 5 s)'; Start-Sleep -Seconds 5 }
    if ($k.Contains('bad')) {
        if ($provider -eq 'gemini') { Send-Error $ctx $provider 400 'API key not valid. Please pass a valid API key.' 'API_KEY_INVALID' }
        elseif ($provider -eq 'openai') { Send-Error $ctx $provider 401 'Incorrect API key provided.' 'invalid_api_key' }
        else { Send-Error $ctx $provider 401 'invalid x-api-key' '' }
        return
    }
    if ($k.Contains('nocredit')) {
        if ($provider -eq 'anthropic') { Send-Error $ctx $provider 400 'Your credit balance is too low to access the Anthropic API.' '' }
        elseif ($provider -eq 'openai') { Send-Error $ctx $provider 429 'You exceeded your current quota.' 'insufficient_quota' }
        else { Send-Error $ctx $provider 429 'Quota exceeded for this project.' 'RESOURCE_EXHAUSTED' }
        return
    }
    if ($k.Contains('ratelimit')) { Send-Error $ctx $provider 429 'Too many requests.' 'rate_limit_exceeded'; return }
    if ($k.Contains('busy')) { Send-Error $ctx $provider $(if ($provider -eq 'anthropic') { 529 } else { 503 }) 'Overloaded' 'UNAVAILABLE'; return }
    if ($k.Contains('nomodel')) { Send-Error $ctx $provider 404 'model not found' 'NOT_FOUND'; return }

    # Test connection: GET the model
    if ($req.HttpMethod -eq 'GET') {
        $model = $path.Substring($path.LastIndexOf('/') + 1)
        Send-Json $ctx 200 @{ id = $model; name = $model; display_name = "Mock $model" }
        return
    }

    # Translation request
    $body = $raw | ConvertFrom-Json
    switch ($provider) {
        'anthropic' {
            if ($body.fallbacks -and -not $req.Headers['anthropic-beta']) { Send-Error $ctx $provider 400 'fallbacks requires the anthropic-beta header' ''; return }
            $system = [string]$body.system; $text = [string]$body.messages[0].content
        }
        'openai' { $system = [string]$body.messages[0].content; $text = [string]$body.messages[1].content }
        'gemini' { $system = [string]$body.systemInstruction.parts[0].text; $text = [string]$body.contents[0].parts[0].text }
    }
    $language = 'unknown language'
    if ($system -match 'into (\w+)\.') { $language = $Matches[1] }
    $translation = "[mock $language] $text"
    $refuse = $k.Contains('refuse')

    switch ($provider) {
        'anthropic' {
            if ($refuse) { Send-Json $ctx 200 @{ id = 'msg_mock'; type = 'message'; role = 'assistant'; model = $body.model; content = @(); stop_reason = 'refusal' } }
            else {
                # An empty thinking block first, like real responses: the app must skip it.
                Send-Json $ctx 200 @{ id = 'msg_mock'; type = 'message'; role = 'assistant'; model = $body.model; stop_reason = 'end_turn'
                                     content = @(@{ type = 'thinking'; thinking = '' }, @{ type = 'text'; text = $translation }) }
            }
        }
        'openai' {
            if ($refuse) { $message = @{ role = 'assistant'; content = $null; refusal = "I can't help with that." } }
            else { $message = @{ role = 'assistant'; content = $translation; refusal = $null } }
            Send-Json $ctx 200 @{ id = 'chatcmpl-mock'; model = $body.model; choices = @(@{ index = 0; message = $message; finish_reason = 'stop' }) }
        }
        'gemini' {
            if ($refuse) { Send-Json $ctx 200 @{ promptFeedback = @{ blockReason = 'SAFETY' } } }
            else {
                # A thought part first, like real responses: the app must skip it.
                Send-Json $ctx 200 @{ candidates = @(@{ finishReason = 'STOP'; content = @{ role = 'model'
                                     parts = @(@{ text = 'thinking about it'; thought = $true }, @{ text = $translation }) } }) }
            }
        }
    }
}

$listener = New-Object System.Net.HttpListener
$listener.Prefixes.Add("http://localhost:$Port/")
$listener.Start()
Write-Host "Mock AI server listening on http://localhost:$Port  (Ctrl+C to stop)" -ForegroundColor Cyan
Write-Host "Start Translator with:  set TRANSLATOR_TEST_ENDPOINT=http://localhost:$Port" -ForegroundColor Cyan
try {
    while ($listener.IsListening) {
        $pending = $listener.GetContextAsync()
        while (-not $pending.Wait(500)) { }   # short waits keep Ctrl+C working
        $ctx = $pending.Result
        try { Handle $ctx }
        catch { Write-Host "    (request failed: $($_.Exception.Message))" -ForegroundColor DarkGray; try { $ctx.Response.Abort() } catch { } }
    }
}
finally {
    $listener.Stop()
    $listener.Close()
}
