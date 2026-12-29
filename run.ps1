param([string]$Urls = 'http://127.0.0.1:5180')
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot/build.ps1"
Push-Location $PSScriptRoot
try {
    dotnet ./dist/Subloom.Host.dll server --urls $Urls
    if ($LASTEXITCODE) { throw "Subloom exited ($LASTEXITCODE)" }
} finally {
    Pop-Location
}
