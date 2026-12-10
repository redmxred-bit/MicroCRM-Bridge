param(
    [Parameter(Mandatory=$true)][string]$BrokerUrl,
    [Parameter(Mandatory=$true)][string]$AdminApiKey,
    [Parameter(Mandatory=$true)][string]$ManagerId
)
$ErrorActionPreference = 'Stop'
$base = $BrokerUrl.TrimEnd('/')
if (-not $base.StartsWith('https://', [StringComparison]::OrdinalIgnoreCase)) { throw 'BrokerUrl must use HTTPS.' }
Invoke-RestMethod -Method Post -Uri "$base/admin/managers/$ManagerId/revoke" -Headers @{ 'X-MicroCRM-Admin' = $AdminApiKey } -ContentType 'application/json' -Body '{}'
Write-Host "Manager $ManagerId has been revoked." -ForegroundColor Yellow
