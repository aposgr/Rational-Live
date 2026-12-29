# Starts the Rational Live server. Creates the secret admin key on the first run.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$keyFile = Join-Path $PSScriptRoot 'admin-key.txt'
if (-not (Test-Path $keyFile)) {
    $bytes = New-Object byte[] 32
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    $random.GetBytes($bytes)
    [IO.File]::WriteAllText($keyFile, [BitConverter]::ToString($bytes).Replace('-', ''))
    Write-Host 'Created admin-key.txt. Keep this file secret: it allows sending to all customers.'
}
$env:Admin__ApiKey = [IO.File]::ReadAllText($keyFile).Trim()

Write-Host ''
Write-Host 'Server address to type in the app (phone on the same Wi-Fi):'
[Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() |
    Where-Object { $_.OperationalStatus -eq 'Up' -and $_.GetIPProperties().GatewayAddresses.Count -gt 0 } |
    ForEach-Object { $_.GetIPProperties().UnicastAddresses } |
    Where-Object { $_.Address.AddressFamily -eq 'InterNetwork' } |
    ForEach-Object { Write-Host "    $($_.Address):5243" }
Write-Host ''
Write-Host 'Leave this window open. Press Ctrl+C to stop the server.'
Write-Host ''

& (Join-Path $PSScriptRoot 'RationalLive.Server.exe') --urls http://0.0.0.0:5243
