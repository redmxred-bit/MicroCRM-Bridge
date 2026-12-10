$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$required = @(
  'README.md',
  'CHANGELOG.md',
  'src\MicroCRM.Bridge.csproj',
  'src\Program.cs',
  'broker\MicroCRM.Broker.csproj',
  'broker\Program.cs',
  'broker\appsettings.example.env',
  'installer\MicroCRM-Bridge.iss',
  'scripts\Admin-Console.ps1',
  'scripts\New-OrganizationProfile.ps1',
  'scripts\New-ManagerInvitation.ps1',
  'scripts\Get-Managers.ps1',
  'scripts\Revoke-Manager.ps1',
  'scripts\Test-Broker.ps1',
  'scripts\Verify-Package.ps1',
  'build-local.ps1'
)
foreach ($file in $required) {
  if (-not (Test-Path (Join-Path $root $file))) { throw "Missing required file: $file" }
}
$profile = Get-Content (Join-Path $root 'profiles\organization-profile.example.mcbprofile') -Raw | ConvertFrom-Json
if ($profile.schemaVersion -ne 3) { throw 'Organization profile must use schemaVersion 3.' }
if ($profile.PSObject.Properties.Name -contains 'enrollmentKey') { throw 'Organization profile must not contain a shared enrollment secret.' }
$envText = Get-Content (Join-Path $root 'broker\appsettings.example.env') -Raw
if ($envText -match 'BROKER_ENROLLMENT_KEY') { throw 'Broker environment example still references the removed enrollment key.' }
$brokerText = Get-Content (Join-Path $root 'broker\Program.cs') -Raw
if ($brokerText -match 'X-MicroCRM-Enrollment|BROKER_ENROLLMENT_KEY') { throw 'Broker still requires the removed shared enrollment secret.' }
if ($brokerText -notmatch 'OwnsRefreshToken\(manager.Id, host, request.RefreshToken\)') { throw 'Refresh tokens are not bound to the authenticated manager and tenant.' }
if ($brokerText -notmatch 'RotateRefreshToken\(manager.Id, host, request.RefreshToken, refreshed.RefreshToken\)') { throw 'Rotated refresh tokens are not persisted for the manager.' }
if ($brokerText -notmatch 'BindOAuth\(auth.ManagerId, auth.AccountHost, token.RefreshToken\)') { throw 'Initial OAuth refresh token is not bound to the manager.' }
$clientText = Get-Content (Join-Path $root 'src\Program.cs') -Raw
if ($clientText -match 'EnrollmentKey|X-MicroCRM-Enrollment') { throw 'Desktop client still references the removed shared enrollment secret.' }
if ($clientText -match 'extras\.Controls\.Add\(importProfile\)') { throw 'Found stale importProfile control reference.' }
if ($clientText -notmatch 'RunDiagnosticsAsync') { throw 'Desktop diagnostics feature is missing.' }
if ($clientText -notmatch 'new HelpForm\(\)') { throw 'Built-in help entry point is missing.' }
if ($clientText -notmatch 'ИНСТРУКЦИЯ ДЛЯ МЕНЕДЖЕРА' -or $clientText -notmatch 'ИНСТРУКЦИЯ ДЛЯ АДМИНИСТРАТОРА') { throw 'Built-in manager/admin guides are missing.' }
if ($clientText -notmatch 'Text = "MicroCRM Bridge 1.0.0-rc4"') { throw 'Desktop version string is not 1.0.0-rc4.' }
$brokerTextVersion = Get-Content (Join-Path $root 'broker\Program.cs') -Raw
if ($brokerTextVersion -notmatch 'version = "1.0.0-rc4"' -or $brokerTextVersion -notmatch 'MicroCRM OAuth Broker 1.0.0-rc4') { throw 'Broker runtime version is not 1.0.0-rc4.' }
$brokerProject = Get-Content (Join-Path $root 'broker\MicroCRM.Broker.csproj') -Raw
if ($brokerProject -notmatch '<Version>1.0.0-rc4</Version>') { throw 'Broker assembly version is not 1.0.0-rc4.' }
if ($clientText -match 'extras\.Controls\.Add\(_importProfileButton') { throw 'Import profile button must remain in the first-run onboarding section.' }
if ($clientText -notmatch 'BrowserOpener.TryOpen\(startResponse.Headers.Location.ToString\(\), settings') { throw 'OAuth browser selection is not used.' }
if ($clientText -notmatch '/api/v4/contacts/\{contactId\}/links') { throw 'Contact-specific links endpoint is missing.' }
$profileCryptoText = Get-Content (Join-Path $root 'src\OrganizationProfileSecurity.cs') -Raw
if ($profileCryptoText -notmatch 'AesGcm\(key, 16\)' -or $profileCryptoText -notmatch 'Rfc2898DeriveBytes\.Pbkdf2') { throw 'Encrypted organization profile crypto is missing.' }
if ($clientText -notmatch 'OAuthStatePending' -or $clientText -notmatch 'CryptographicOperations\.FixedTimeEquals') { throw 'Direct OAuth state validation is missing.' }
if ($profileCryptoText -notmatch 'MicroCRM-Encrypted-Profile') { throw 'Encrypted local organization profile format is missing.' }
if (-not (Test-Path (Join-Path $root 'oauth-callback.html'))) { throw 'Static OAuth callback page is missing.' }
if ($clientText -match '/api/v4/leads/links\?filter%5Bto_entity_id%5D') { throw 'Invalid bulk lead-links query remains.' }
Write-Host 'Package structure, profile-secret, UI-reference, and diagnostics checks passed.' -ForegroundColor Green
Write-Host 'This is a static packaging check, not a .NET compile or live integration test.' -ForegroundColor Yellow
