param(
    [string]$GameDir = 'C:\Games\Steam\steamapps\common\Dyson Sphere Program',
    [switch]$SkipBuild
)

# 打包 Thunderstore 结构：
#   manifest.json / icon.png / README.md / CHANGELOG.md
#   plugins/DSP-DispenserEverywhere/DSP-DispenserEverywhere.dll
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$stage = Join-Path $dist 'stage'

$manifest = Get-Content (Join-Path $root 'manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$ver = $manifest.version_number
Write-Host ("[pack] version " + $ver)

if (-not $SkipBuild) {
    $env:DSPGameDir = $GameDir
    Push-Location $root
    try {
        & dotnet build -c Release --nologo -v m
        if ($LASTEXITCODE -ne 0) { throw "dotnet build failed (exit $LASTEXITCODE)" }
    }
    finally {
        Pop-Location
    }
}

$dll = Join-Path $root 'bin\Release\DSP-DispenserEverywhere.dll'
if (-not (Test-Path $dll)) { throw "dll not found: $dll" }

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
$pluginDir = Join-Path $stage 'plugins\DSP-DispenserEverywhere'
New-Item -ItemType Directory -Force -Path $pluginDir | Out-Null
Copy-Item (Join-Path $root 'manifest.json') $stage
Copy-Item (Join-Path $root 'icon.png') $stage
Copy-Item (Join-Path $root 'README.md') $stage
Copy-Item (Join-Path $root 'CHANGELOG.md') $stage
Copy-Item $dll $pluginDir

$zip = Join-Path $dist ("DSP-DispenserEverywhere-" + $ver + '.zip')
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip

Write-Host ("[pack] staged files:")
Get-ChildItem $stage -Recurse -File | ForEach-Object {
    Write-Host ("  " + $_.FullName.Substring($stage.Length + 1) + "  (" + $_.Length + " B)")
}
Write-Host ("[pack] output: " + $zip + "  (" + (Get-Item $zip).Length + " B)")
Write-Host ("[pack] sha256: " + (Get-FileHash $zip -Algorithm SHA256).Hash)
