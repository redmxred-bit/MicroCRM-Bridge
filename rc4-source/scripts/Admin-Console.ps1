$ErrorActionPreference = 'Stop'
$broker = (Read-Host 'Broker HTTPS URL').Trim().TrimEnd('/')
if (-not $broker.StartsWith('https://', [StringComparison]::OrdinalIgnoreCase)) { throw 'Broker URL must use HTTPS.' }
$secure = Read-Host 'Admin API key' -AsSecureString
$ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try { $adminKey = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) }
finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
$headers = @{ 'X-MicroCRM-Admin' = $adminKey }

function Test-Broker {
  $r = Invoke-RestMethod -Method Get -Uri "$broker/health" -TimeoutSec 15
  if ($r.status -ne 'ok') { throw 'Broker health check failed.' }
  Write-Host "Broker OK: $($r.service), version $($r.version)" -ForegroundColor Green
}
function New-Invitation {
  $label = Read-Host 'Manager label/name'
  $hoursText = Read-Host 'Invitation lifetime in hours [72]'
  $hours = 72
  if ($hoursText) { $hours = [int]$hoursText }
  if ($hours -lt 1 -or $hours -gt 720) { throw 'Lifetime must be from 1 to 720 hours.' }
  $body = @{ label = $label; expiresInHours = $hours } | ConvertTo-Json
  $r = Invoke-RestMethod -Method Post -Uri "$broker/admin/invitations" -Headers $headers -ContentType 'application/json' -Body $body
  Write-Host "Invitation for $($r.label), expires $($r.expiresAtUtc) UTC" -ForegroundColor Yellow
  Write-Host 'ONE-TIME CODE (displayed once):' -ForegroundColor Yellow
  Write-Host $r.invitationCode -ForegroundColor Green
  try { Set-Clipboard -Value $r.invitationCode; Write-Host 'Code copied to clipboard.' -ForegroundColor Green } catch { }
}
function Show-Managers {
  $r = Invoke-RestMethod -Method Get -Uri "$broker/admin/managers" -Headers $headers
  $r | Format-Table managerId,label,active,createdAtUtc,revokedAtUtc -AutoSize
}
function Revoke-Manager {
  Show-Managers
  $id = Read-Host 'Manager ID to revoke'
  if (-not $id) { return }
  $confirm = Read-Host "Type REVOKE to disable $id"
  if ($confirm -cne 'REVOKE') { Write-Host 'Cancelled.'; return }
  Invoke-RestMethod -Method Post -Uri "$broker/admin/managers/$id/revoke" -Headers $headers -ContentType 'application/json' -Body '{}' | Out-Null
  Write-Host "Manager $id revoked." -ForegroundColor Yellow
}

try {
  while ($true) {
    Write-Host ''
    Write-Host 'MicroCRM Bridge - Admin Console' -ForegroundColor Cyan
    Write-Host '1. Check broker health'
    Write-Host '2. Create manager invitation'
    Write-Host '3. List managers'
    Write-Host '4. Revoke manager'
    Write-Host '0. Exit'
    $choice = Read-Host 'Choose'
    try {
      switch ($choice) {
        '1' { Test-Broker }
        '2' { New-Invitation }
        '3' { Show-Managers }
        '4' { Revoke-Manager }
        '0' { break }
        default { Write-Host 'Unknown option.' -ForegroundColor DarkYellow }
      }
    } catch { Write-Host $_.Exception.Message -ForegroundColor Red }
    if ($choice -eq '0') { break }
  }
}
finally {
  $adminKey = $null
  $headers = $null
  $secure.Dispose()
  [GC]::Collect()
}
