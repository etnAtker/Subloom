$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

# linux-x64 已通过浏览器和容器测试。其他目标共用 web/dist。
$targets = [ordered]@{
    'linux-x64'   = 'packages/amd64'
    'linux-arm64' = 'packages/arm64'
    'win-x64'     = 'packages/win-x64'
    'win-arm64'   = 'packages/win-arm64'
}

New-Item -ItemType Directory -Path release -Force | Out-Null
foreach ($rid in $targets.Keys) {
    $folder = Join-Path $PWD $targets[$rid]
    if ($rid -ne 'linux-x64') {
        dotnet publish src/Subloom.Host -c Release -r $rid --self-contained false -p:SkipWebBuild=true -o $folder
        Copy-Item LICENSE, THIRD-PARTY-NOTICES.txt -Destination $folder
    }
    $dll = Join-Path $folder 'Subloom.Contracts.dll'
    $product = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($dll).ProductVersion
    if ("v$($product.Split('+')[0])" -cne $env:GITHUB_REF_NAME) {
        throw "$rid 程序版本 $product 与标签 $env:GITHUB_REF_NAME 不一致"
    }
    $archive = Join-Path $PWD "release/Subloom-$env:GITHUB_REF_NAME-$rid.zip"
    [System.IO.Compression.ZipFile]::CreateFromDirectory($folder, $archive)
}
