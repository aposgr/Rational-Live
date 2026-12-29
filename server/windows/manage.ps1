# Adds customers and sends notifications through the server running on this PC.
$ErrorActionPreference = 'Stop'
$api = 'http://localhost:5243/api/admin'
$keyFile = Join-Path $PSScriptRoot 'admin-key.txt'
if (-not (Test-Path $keyFile)) { Write-Host 'Run start-server.cmd first.'; return }
$headers = @{ 'X-Api-Key' = [IO.File]::ReadAllText($keyFile).Trim() }

function Invoke-Api($method, $path, $body) {
    $call = @{ Uri = $api + $path; Method = $method; Headers = $headers }
    if ($body) {
        $call.ContentType = 'application/json; charset=utf-8'
        $call.Body = [Text.Encoding]::UTF8.GetBytes(($body | ConvertTo-Json))
    }
    Invoke-RestMethod @call
}

function Show-Error($failure) {
    if ($failure.ErrorDetails -and $failure.ErrorDetails.Message) { Write-Host "Refused: $($failure.ErrorDetails.Message)" }
    else { Write-Host "Failed: $($failure.Exception.Message). Is the server running?" }
}

while ($true) {
    Write-Host ''
    Write-Host '1  Add a customer'
    Write-Host '2  List customers'
    Write-Host '3  Send a notification'
    Write-Host '4  Quit'
    $choice = Read-Host 'Choose'
    try {
        switch ($choice) {
            '1' {
                $username = Read-Host 'Username'
                $password = Read-Host 'Password (at least 8 characters)'
                $name = Read-Host 'Name shown in the app'
                $null = Invoke-Api 'Post' '/customers' @{ username = $username; password = $password; displayName = $name }
                Write-Host 'Added.'
            }
            '2' {
                foreach ($c in (Invoke-Api 'Get' '/customers')) {
                    $state = if ($c.isActive) { '' } else { ' [blocked]' }
                    Write-Host "$($c.username) - $($c.displayName)$state, phones registered for push: $($c.phones)"
                }
            }
            '3' {
                $to = Read-Host 'Username (type * for all customers)'
                $body = @{ title = (Read-Host 'Title'); body = (Read-Host 'Message') }
                if ($to -eq '*') { $body.all = $true } else { $body.usernames = @($to) }
                $sent = Invoke-Api 'Post' '/notifications' $body
                Write-Host "Sent to $($sent.recipients) customer(s). Phones registered for push: $($sent.phones)."
            }
            '4' { return }
        }
    }
    catch { Show-Error $_ }
}
