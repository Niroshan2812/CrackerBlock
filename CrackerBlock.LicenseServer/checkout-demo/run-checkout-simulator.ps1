# CrackerBlock Local Checkout & Zero-Account PayHere Webhook Simulator
# Tests the REAL AWS EC2 /cb/v1/checkout-init and /wh/{slug}/payhere endpoints end-to-end
# without requiring a live PayHere merchant account first.
param(
    [string]$ServerUrl = "https://13-211-165-133.sslip.io",
    [int]$Port = 8088,
    [string]$MerchantId = "",
    [string]$MerchantSecret = "",
    [string]$WebhookSlug = "",
    [string]$SshKey = "C:\Users\Niroshan\Downloads\Crackblock.pem",
    [string]$Ec2Host = "ubuntu@13.211.165.133",
    [switch]$FetchFromEc2
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Net.Http
[System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12

if ($FetchFromEc2 -or [string]::IsNullOrWhiteSpace($MerchantId) -or [string]::IsNullOrWhiteSpace($MerchantSecret) -or [string]::IsNullOrWhiteSpace($WebhookSlug)) {
    Write-Host "Fetching PayHere test config from EC2 .env via SSH..." -ForegroundColor Cyan
    $envLines = ssh -i $SshKey $Ec2Host "grep -E '^(PAYHERE_MERCHANT_ID|PAYHERE_MERCHANT_SECRET|PAYHERE_WEBHOOK_SLUG)=' ~/CrackerBlock.LicenseServer/.env"
    foreach ($line in $envLines) {
        if ($line -match '^PAYHERE_MERCHANT_ID=(.+)$')     { $MerchantId     = $Matches[1].Trim() }
        if ($line -match '^PAYHERE_MERCHANT_SECRET=(.+)$') { $MerchantSecret = $Matches[1].Trim() }
        if ($line -match '^PAYHERE_WEBHOOK_SLUG=(.+)$')    { $WebhookSlug    = $Matches[1].Trim() }
    }
}

if ([string]::IsNullOrWhiteSpace($MerchantId) -or [string]::IsNullOrWhiteSpace($MerchantSecret) -or [string]::IsNullOrWhiteSpace($WebhookSlug)) {
    Write-Error "Missing PAYHERE_MERCHANT_ID, PAYHERE_MERCHANT_SECRET, or PAYHERE_WEBHOOK_SLUG in EC2 .env (or pass them as parameters)."
    exit 1
}

function Get-Md5HexUpper([string]$text) {
    $md5 = [System.Security.Cryptography.MD5]::Create()
    try {
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($text)
        $hash = $md5.ComputeHash($bytes)
        return ([System.BitConverter]::ToString($hash) -replace '-', '').ToUpperInvariant()
    }
    finally {
        $md5.Dispose()
    }
}

function Compute-PayHereWebhookMd5([string]$mid, [string]$oid, [string]$amt, [string]$curr, [string]$status, [string]$secret) {
    $secretHash = Get-Md5HexUpper $secret
    return Get-Md5HexUpper "$mid$oid$amt$curr$status$secretHash"
}

function Send-JsonResponse($resp, [int]$statusCode, $obj) {
    $json = $obj | ConvertTo-Json -Depth 6
    $buf = [System.Text.Encoding]::UTF8.GetBytes($json)
    $resp.StatusCode = $statusCode
    $resp.ContentType = "application/json; charset=utf-8"
    $resp.ContentLength64 = $buf.Length
    $resp.OutputStream.Write($buf, 0, $buf.Length)
    $resp.OutputStream.Close()
}

$buyHtmlPath = Join-Path $PSScriptRoot "buy.html"
$basePrefix = "http://127.0.0.1:$Port/"
$listener = New-Object System.Net.HttpListener
$listener.Prefixes.Add($basePrefix)
$listener.Start()

$handler = New-Object System.Net.Http.HttpClientHandler
$handler.UseProxy = $false
$httpClient = New-Object System.Net.Http.HttpClient($handler, $true)
$httpClient.Timeout = [TimeSpan]::FromSeconds(15)

Write-Host "================================================================" -ForegroundColor Green
Write-Host " CrackerBlock Checkout & PayHere Simulator Running!" -ForegroundColor Green
Write-Host " Buy Page URL : http://127.0.0.1:$Port/buy.html" -ForegroundColor Yellow
Write-Host " Target AWS   : $ServerUrl" -ForegroundColor Cyan
Write-Host " Merchant ID  : $MerchantId" -ForegroundColor DarkGray
Write-Host " Press Ctrl+C to stop." -ForegroundColor DarkGray
Write-Host "================================================================" -ForegroundColor Green

try {
    while ($listener.IsListening) {
        $ctx = $listener.GetContext()
        $req = $ctx.Request
        $resp = $ctx.Response
        $path = $req.Url.AbsolutePath

        try {
            if ($req.HttpMethod -eq "GET" -and ($path -eq "/" -or $path -eq "/buy.html")) {
                $html = [System.IO.File]::ReadAllBytes($buyHtmlPath)
                $resp.StatusCode = 200
                $resp.ContentType = "text/html; charset=utf-8"
                $resp.ContentLength64 = $html.Length
                $resp.OutputStream.Write($html, 0, $html.Length)
                $resp.OutputStream.Close()
                continue
            }

            if ($req.HttpMethod -eq "POST" -and $path -eq "/api/checkout-init") {
                $reader = New-Object System.IO.StreamReader($req.InputStream, [System.Text.Encoding]::UTF8)
                $body = $reader.ReadToEnd()
                $reader.Dispose()

                $url = "$($ServerUrl.TrimEnd('/'))/cb/v1/checkout-init"
                $content = New-Object System.Net.Http.StringContent($body, [System.Text.Encoding]::UTF8, "application/json")
                $awsResp = $httpClient.PostAsync($url, $content).GetAwaiter().GetResult()
                $awsBody = $awsResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()

                if ($awsResp.IsSuccessStatusCode) {
                    $parsed = $awsBody | ConvertFrom-Json
                    $parsed | Add-Member -NotePropertyName "notifyUrl" -NotePropertyValue "$($ServerUrl.TrimEnd('/'))/wh/$WebhookSlug/payhere" -Force
                    Send-JsonResponse $resp ([int]$awsResp.StatusCode) $parsed
                } else {
                    Send-JsonResponse $resp ([int]$awsResp.StatusCode) @{ error = "AWS returned HTTP $([int]$awsResp.StatusCode): $awsBody" }
                }
                continue
            }

            if ($req.HttpMethod -eq "POST" -and $path -eq "/api/simulate-webhook") {
                $reader = New-Object System.IO.StreamReader($req.InputStream, [System.Text.Encoding]::UTF8)
                $payload = ($reader.ReadToEnd()) | ConvertFrom-Json
                $reader.Dispose()

                $sig = if ($payload.tamperSignature) {
                    "00000000000000000000000000000000"
                } else {
                    Compute-PayHereWebhookMd5 $MerchantId $payload.orderId $payload.amountFormatted $payload.currency $payload.statusCode $MerchantSecret
                }

                $formDict = New-Object 'System.Collections.Generic.Dictionary[string,string]'
                $formDict["merchant_id"]      = $MerchantId
                $formDict["order_id"]         = [string]$payload.orderId
                $formDict["payment_id"]       = [string]$payload.paymentId
                $formDict["payhere_amount"]   = [string]$payload.amountFormatted
                $formDict["payhere_currency"] = [string]$payload.currency
                $formDict["status_code"]      = [string]$payload.statusCode
                $formDict["md5sig"]           = $sig
                $formDict["custom_1"]         = [string]$payload.planCode
                $formDict["custom_2"]         = [string]$payload.customerEmail
                $formDict["email"]            = [string]$payload.customerEmail

                $webhookUrl = "$($ServerUrl.TrimEnd('/'))/wh/$WebhookSlug/payhere"
                $formContent = New-Object System.Net.Http.FormUrlEncodedContent($formDict)
                $awsResp = $httpClient.PostAsync($webhookUrl, $formContent).GetAwaiter().GetResult()
                $awsBody = $awsResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()

                $parsedAws = $null
                try { $parsedAws = $awsBody | ConvertFrom-Json } catch { $parsedAws = @{ raw = $awsBody } }

                Send-JsonResponse $resp ([int]$awsResp.StatusCode) @{
                    httpStatus     = [int]$awsResp.StatusCode
                    webhookUrl     = "$($ServerUrl.TrimEnd('/'))/wh/<secret-slug>/payhere"
                    serverResponse = $parsedAws
                }
                continue
            }

            $resp.StatusCode = 404
            $resp.OutputStream.Close()
        }
        catch {
            Write-Host "[Simulator Error] $_" -ForegroundColor Red
            try { Send-JsonResponse $resp 500 @{ error = $_.Exception.Message } } catch { }
        }
    }
}
finally {
    $httpClient.Dispose()
    $listener.Stop()
}
