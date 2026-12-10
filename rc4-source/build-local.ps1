$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $root
try {
    dotnet --info | Out-Null
    dotnet publish .\src\MicroCRM.Bridge.csproj -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true -o .\publish
    New-Item -ItemType Directory -Force .\artifacts\installer | Out-Null
    dotnet publish .\broker\MicroCRM.Broker.csproj -c Release -o .\broker\publish
    Write-Host 'Desktop and broker publish completed.' -ForegroundColor Green
    Write-Host 'Install Inno Setup, then run: iscc .\installer\MicroCRM-Bridge.iss' -ForegroundColor Cyan
}
finally { Pop-Location }
