param(
    [Parameter(Mandatory=$true)][string]$BrokerUrl,
    [Parameter(Mandatory=$true)][string]$AdminApiKey,
    [Parameter(Mandatory=$true)][string]$ManagerLabel,
    [ValidateRange(1,720)][int]$ExpiresInHours = 72
)
$ErrorActionPreference = 'Stop'
$base = $BrokerUrl.TrimEnd('/')
if (-not $base.StartsWith('https://', [StringComparison]::OrdinalIgnoreCase)) { throw 'BrokerUrl must use HTTPS.' }
$headers = @{ 'X-MicroCRM-Admin' = $AdminApiKey }
$body = @{ label = $ManagerLabel; expiresInHours = $ExpiresInHours } | ConvertTo-Json
$result = Invoke-RestMethod -Method Post -Uri "$base/admin/invitations" -Headers $headers -ContentType 'application/json' -Body $body
Write-Host "Invitation created for: $($result.label)"
Write-Host "Expires UTC: $($result.expiresAtUtc)"
Write-Host 'Give this one-time code to the employee. It is shown only once:' -ForegroundColor Yellow
Write-Host $result.invitationCode -ForegroundColor Green
