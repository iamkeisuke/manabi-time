# Publishes ManabiTime as a self-contained single file and builds the Inno Setup installer.
$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$project = Join-Path $root 'src\ManabiTime\ManabiTime.csproj'
$publishDir = Join-Path $root 'artifacts\publish'
$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) {
    throw 'ManabiTime.csproj に Version がありません。'
}

$iscc = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source,
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) {
    throw 'Inno Setup 6 が見つかりません。winget install --id JRSoftware.InnoSetup -e でインストールしてください。'
}

if (Test-Path $publishDir) {
    Remove-Item $publishDir -Recurse -Force
}

dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none `
    -o $publishDir
if ($LASTEXITCODE -ne 0) {
    throw 'dotnet publish に失敗しました。'
}

& $iscc "/DMyAppVersion=$version" "/DPublishDir=$publishDir" (Join-Path $root 'installer\ManabiTime.iss')
if ($LASTEXITCODE -ne 0) {
    throw 'インストーラの作成に失敗しました。'
}

Get-Item (Join-Path $root "artifacts\installer\ManabiTime-Setup-$version.exe")
