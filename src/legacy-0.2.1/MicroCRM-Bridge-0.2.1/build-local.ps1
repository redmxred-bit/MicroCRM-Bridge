$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location (Join-Path $root 'src')
try {
    dotnet restore .\MicroCRM.Bridge.csproj -r win-x64
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore завершился с кодом $LASTEXITCODE" }
    dotnet publish .\MicroCRM.Bridge.csproj -c Release -r win-x64 --no-restore --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true -o (Join-Path $root 'publish')
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish завершился с кодом $LASTEXITCODE" }
} finally { Pop-Location }
if (Get-Command iscc -ErrorAction SilentlyContinue) {
    & iscc (Join-Path $root 'installer\MicroCRM-Bridge.iss')
} else {
    Write-Host 'EXE готов. Для установщика установи Inno Setup и выполни: iscc .\installer\MicroCRM-Bridge.iss'
}
