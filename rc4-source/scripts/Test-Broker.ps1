param(
  [Parameter(Mandatory=$true)][string]$BrokerUrl
)
$ErrorActionPreference = 'Stop'
$base = $BrokerUrl.TrimEnd('/')
if (-not $base.StartsWith('https://', [StringComparison]::OrdinalIgnoreCase)) { throw 'BrokerUrl must use HTTPS.' }
$result = Invoke-RestMethod -Method Get -Uri "$base/health" -TimeoutSec 15
if ($result.status -ne 'ok') { throw 'Broker health check returned an unexpected status.' }
Write-Host "Broker is reachable: $($result.service) version $($result.version)" -ForegroundColor Green
Write-Host "Server UTC: $($result.utc)"
