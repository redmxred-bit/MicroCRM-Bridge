param(
  [Parameter(Mandatory=$true)][string]$OrganizationName,
  [Parameter(Mandatory=$true)][string]$BrokerUrl,
  [ValidateSet('List','Newest')][string]$DefaultMatchMode = 'List'
)
$ErrorActionPreference = 'Stop'
$uri = [Uri]$BrokerUrl
if ($uri.Scheme -ne 'https') { throw 'BrokerUrl must use HTTPS.' }
$profile = [ordered]@{
  schemaVersion = 3
  product = 'MicroCRM Bridge'
  organizationName = $OrganizationName.Trim()
  brokerUrl = $uri.GetLeftPart([UriPartial]::Authority).TrimEnd('/')
  defaultMatchMode = $DefaultMatchMode
  createdUtc = [DateTime]::UtcNow.ToString('o')
  securityNote = 'No shared secrets or OAuth tokens. Each employee receives a unique one-time invitation.'
}
$out = Join-Path (Get-Location) (($OrganizationName -replace '[^a-zA-Z0-9_-]','_') + '.mcbprofile')
$profile | ConvertTo-Json -Depth 4 | Set-Content -Encoding UTF8 $out
Write-Host "Organization profile created: $out"
