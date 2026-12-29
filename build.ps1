$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    bun install --cwd web --frozen-lockfile
    if ($LASTEXITCODE) { throw "bun install failed ($LASTEXITCODE)" }
    dotnet publish src/Subloom.Host -c Release
    if ($LASTEXITCODE) { throw "dotnet publish failed ($LASTEXITCODE)" }
} finally {
    Pop-Location
}
