param(
    [int]$Port = 8765
)

$script:Base = "http://localhost:$Port/mcp"
$script:Passed = 0
$script:Failed = 0

function Send-Mcp {
    param(
        [string]$HttpMethod = 'POST',
        [string]$Body = $null,
        [hashtable]$Headers = @{},
        [string]$ContentType = 'application/json'
    )

    $request = [System.Net.HttpWebRequest]::Create($script:Base)
    $request.Method = $HttpMethod
    $request.KeepAlive = $false
    $request.Timeout = 10000

    foreach ($key in $Headers.Keys) {
        if ($key -eq 'Accept') { $request.Accept = $Headers[$key] }
        else { $request.Headers.Add($key, $Headers[$key]) }
    }

    if ($Body) {
        $request.ContentType = $ContentType
        $bytes = [Text.Encoding]::UTF8.GetBytes($Body)
        $request.ContentLength = $bytes.Length
        $stream = $request.GetRequestStream()
        $stream.Write($bytes, 0, $bytes.Length)
        $stream.Close()
    }

    try {
        $response = $request.GetResponse()
    }
    catch [System.Net.WebException] {
        if ($null -eq $_.Exception.Response) { throw }
        $response = $_.Exception.Response
    }

    $status = [int]$response.StatusCode
    $reader = New-Object IO.StreamReader($response.GetResponseStream(), [Text.Encoding]::UTF8)
    $text = $reader.ReadToEnd()
    $reader.Close()
    $response.Close()

    $json = $null
    if ($text) {
        try { $json = $text | ConvertFrom-Json } catch { }
    }
    return [pscustomobject]@{ Status = $status; Text = $text; Json = $json }
}

function New-Body {
    param(
        [string]$RpcMethod,
        [hashtable]$RpcParams = @{},
        [int]$Id = 1,
        [switch]$Notification
    )

    $request = @{
        jsonrpc = '2.0'
        method = $RpcMethod
        params = $RpcParams
    }
    if (-not $Notification) { $request['id'] = $Id }
    return ($request | ConvertTo-Json -Depth 10 -Compress)
}

function Check {
    param(
        [string]$Name,
        $Response,
        [int]$Status,
        [scriptblock]$Validate = $null
    )

    $ok = $Response.Status -eq $Status
    if ($ok -and $Validate) { $ok = [bool](& $Validate $Response) }
    if ($ok) {
        $script:Passed++
        Write-Host "PASS  $Name"
    }
    else {
        $script:Failed++
        Write-Host "FAIL  $Name (status=$($Response.Status), body=$($Response.Text))" -ForegroundColor Red
    }
}

function Test-Initialize {
    param([string]$Requested, [string]$Expected)

    $body = New-Body 'initialize' @{ protocolVersion = $Requested; capabilities = @{}; clientInfo = @{ name = 'smoke'; version = '1' } }
    $r = Send-Mcp -Headers @{ 'Accept' = 'application/json, text/event-stream' } -Body $body
    Check "initialize $Requested" $r 200 {
        param($x)
        $x.Json.result.protocolVersion -eq $Expected -and
        $x.Json.result.capabilities.tools.listChanged -eq $false -and
        $x.Json.result.serverInfo.name -eq 'LocalizationUE4' -and
        $null -eq $x.Json.result.resultType
    }
}

# --- Handshake ---

Test-Initialize '2025-03-26' '2025-03-26'
Test-Initialize '2024-11-05' '2024-11-05'
Test-Initialize '2025-06-18' '2025-06-18'
Test-Initialize '2025-11-25' '2025-11-25'
Test-Initialize '2020-01-01' '2025-11-25'

$r = Send-Mcp -Body '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}'
Check 'initialize without protocolVersion' $r 200 { param($x) $x.Json.error.code -eq -32602 }

$r = Send-Mcp -Body (New-Body 'notifications/initialized' -Notification)
Check 'notifications/initialized accepted' $r 202 { param($x) $x.Text -eq '' }

$r = Send-Mcp -Body (New-Body 'notifications/cancelled' @{ requestId = 1 } -Notification)
Check 'notifications/cancelled accepted' $r 202 { param($x) $x.Text -eq '' }

# --- Methods ---

$r = Send-Mcp -Headers @{ 'MCP-Protocol-Version' = '2025-06-18' } -Body (New-Body 'ping')
Check 'ping' $r 200 { param($x) $x.Json.result -ne $null }

$legacyHeaders = @{ 'Accept' = 'application/json, text/event-stream'; 'MCP-Protocol-Version' = '2025-03-26' }
$r = Send-Mcp -Headers $legacyHeaders -Body (New-Body 'tools/list')
Check 'tools/list' $r 200 {
    param($x)
    $x.Json.result.tools.Count -ge 1 -and
    $null -eq $x.Json.result.ttlMs -and
    $null -eq $x.Json.result.cacheScope
}

$r = Send-Mcp -Body (New-Body 'tools/list')
Check 'tools/list without version header' $r 200 { param($x) $x.Json.result.tools.Count -ge 1 }

$r = Send-Mcp -Body (New-Body 'tools/list')
Check 'tools/list exposes document tools' $r 200 {
    param($x)
    $tools = @($x.Json.result.tools)
    $getRecord = @($tools | Where-Object { $_.name -eq 'get_record' })[0]
    $tools.Count -eq 12 -and
    @($tools | Where-Object { $_.name -eq 'set_translations' }).Count -eq 1 -and
    @($tools | Where-Object { $_.name -eq 'save_document' }).Count -eq 1 -and
    $getRecord.inputSchema.required -notcontains 'namespace'
}

$r = Send-Mcp -Headers $legacyHeaders -Body (New-Body 'tools/call' @{ name = 'get_document_info'; arguments = @{} })
Check 'tools/call get_document_info' $r 200 {
    param($x)
    $x.Json.result.isError -eq $false -and
    $x.Json.result.content[0].text -like '*"has_document"*'
}

$r = Send-Mcp -Headers $legacyHeaders -Body (New-Body 'tools/call' @{ name = 'ping_editor'; arguments = @{} })
Check 'tools/call ping_editor' $r 200 {
    param($x)
    $x.Json.result.isError -eq $false -and
    $x.Json.result.content[0].text -like '*LocalizationUE4 MCP Server*' -and
    $null -eq $x.Json.result.resultType
}

$r = Send-Mcp -Headers $legacyHeaders -Body (New-Body 'tools/call' @{ name = 'ping_editor' })
Check 'tools/call ping_editor without arguments' $r 200 { param($x) $x.Json.result.isError -eq $false }

$r = Send-Mcp -Headers @{ 'Mcp-Session-Id' = 'ignored-session' } -Body (New-Body 'ping')
Check 'bad session header tolerated' $r 200 { param($x) $x.Json.result -ne $null }

$r = Send-Mcp -Body (New-Body 'unknown/method')
Check 'unknown method' $r 200 { param($x) $x.Json.error.code -eq -32601 }

$r = Send-Mcp -Body (New-Body 'tools/call' @{ name = 'missing_tool' })
Check 'unknown tool' $r 200 { param($x) $x.Json.error.code -eq -32602 }

$r = Send-Mcp -Body (New-Body 'tools/call' @{ arguments = @{} })
Check 'tools/call without name' $r 200 { param($x) $x.Json.error.code -eq -32602 }

$r = Send-Mcp -Body (New-Body 'tools/call' @{ name = 'ping_editor'; arguments = 'bad' })
Check 'tools/call with non-object arguments' $r 200 { param($x) $x.Json.error.code -eq -32602 }

# --- Envelope errors ---

$r = Send-Mcp -Body '{bad json'
Check 'parse error' $r 400 { param($x) $x.Json.error.code -eq -32700 }

$r = Send-Mcp -Body '{"jsonrpc":"2.0","id":null,"method":"ping","params":{}}'
Check 'id null rejected' $r 400 { param($x) $x.Json.error.code -eq -32600 }

$r = Send-Mcp -Body '{"jsonrpc":"1.0","id":1,"method":"ping","params":{}}'
Check 'wrong jsonrpc version rejected' $r 400 { param($x) $x.Json.error.code -eq -32600 }

$r = Send-Mcp -Body '{"jsonrpc":"2.0","id":1,"method":"ping","params":[]}'
Check 'non-object params rejected' $r 200 { param($x) $x.Json.error.code -eq -32602 }

# --- Edge cases ---

$r = Send-Mcp -Body '{"jsonrpc":"2.0","id":"req-abc","method":"ping"}'
Check 'string id and omitted params' $r 200 { param($x) $x.Json.id -eq 'req-abc' -and $null -ne $x.Json.result }

$r = Send-Mcp -Body '{"jsonrpc":"2.0","id":0,"method":"ping"}'
Check 'zero id preserved' $r 200 { param($x) $x.Json.id -eq 0 -and $null -ne $x.Json.result }

$r = Send-Mcp -Body (New-Body 'notifications/custom_unknown' -Notification)
Check 'unknown notification ignored with 202' $r 202 { param($x) $x.Text -eq '' }

$r = Send-Mcp -Body '[1, 2, 3]'
Check 'non-object root json rejected' $r 400 { param($x) $x.Json.error.code -eq -32600 }

# --- HTTP errors ---

$headers = @{ 'Origin' = 'http://example.com' }
$r = Send-Mcp -Headers $headers -Body (New-Body 'ping')
Check 'Origin rejected' $r 403

$r = Send-Mcp -HttpMethod 'GET'
Check 'GET rejected' $r 405

$r = Send-Mcp -HttpMethod 'DELETE'
Check 'DELETE rejected' $r 405

$r = Send-Mcp -Body (New-Body 'ping') -ContentType 'text/plain'
Check 'bad Content-Type rejected' $r 415

$r = Send-Mcp -Headers @{ 'Accept' = 'text/plain' } -Body (New-Body 'ping')
Check 'bad Accept rejected' $r 406

$r = Send-Mcp -Body (New-Body 'ping')
Check 'missing Accept header allowed' $r 200 { param($x) $x.Json.result -ne $null }

$bigBody = '{"jsonrpc":"2.0","id":1,"method":"ping","params":{"pad":"' + ('x' * (4 * 1024 * 1024)) + '"}}'
$r = Send-Mcp -Body $bigBody
Check 'oversized body rejected' $r 413

Write-Host ""
Write-Host "Passed: $($script:Passed), Failed: $($script:Failed)"
if ($script:Failed -gt 0) { exit 1 }
