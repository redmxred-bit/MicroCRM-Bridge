$bytes = New-Object byte[] 48
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
$key = [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+','-').Replace('/','_')
Set-Clipboard -Value $key
Write-Host 'Generated a 64-character admin API key and copied it to the clipboard.' -ForegroundColor Green
Write-Host 'Store it in the server secret manager as BROKER_ADMIN_API_KEY. Never distribute it.' -ForegroundColor Yellow
