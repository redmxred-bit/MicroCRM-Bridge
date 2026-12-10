param(
    [Parameter(Mandatory=$true)][string]$BrokerUrl,
    [Parameter(Mandatory=$true)][string]$AdminApiKey
)
$ErrorActionPreference = 'Stop'
$base = $BrokerUrl.TrimEnd('/')
if (-not $base.StartsWith('https://', [StringComparison]::OrdinalIgnoreCase)) { throw 'BrokerUrl must use HTTPS.' }
Invoke-RestMethod -Method Get -Uri "$base/admin/managers" -Headers @{ 'X-MicroCRM-Admin' = $AdminApiKey } | Format-Table managerId,label,active,createdAtUtc,revokedAtUtc -AutoSize
