param(
    [string]$GameDir = 'C:\Games\Steam\steamapps\common\Dyson Sphere Program',
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$csproj = Join-Path $root 'DSP-DispenserEverywhere.csproj'
$expectedDspCoreSha = '47654DC8470826BDB4648B1E735C8A4829368491DBDE6490558E075AED3D7C2F'
$checks = 0

function Pass([string]$message) {
    $script:checks++
    Write-Host ('[PASS] ' + $message)
}

if (-not (Test-Path -LiteralPath (Join-Path $GameDir 'BepInEx\core\BepInEx.dll'))) {
    throw "BepInEx 5.4.17 runtime not found under GameDir: $GameDir"
}

$refHash = (Get-FileHash -LiteralPath (Join-Path $root 'refs\DSPCore.dll') -Algorithm SHA256).Hash
if ($refHash -ne $expectedDspCoreSha) { throw "refs/DSPCore.dll hash mismatch: $refHash" }
Pass "vendored DSPCore 0.3.0 reference matches the released 0.3.0 package ($($refHash.Substring(0,12))...)"

if (-not $SkipBuild) {
    $env:DSPGameDir = $GameDir
    Push-Location $root
    try {
        $buildOutput = @(& dotnet build -c Release --nologo -v m 2>&1 | ForEach-Object { "$_" })
        $buildExit = $LASTEXITCODE
    }
    finally { Pop-Location }
    if ($buildExit -ne 0) {
        $buildOutput | ForEach-Object { Write-Host $_ }
        throw "dotnet build failed with exit code $buildExit"
    }
    $buildOutput | Select-Object -Last 6 | ForEach-Object { Write-Host $_ }
    Pass 'Release build succeeded'
}

$dllPath = Join-Path $root 'bin\Release\DSP-DispenserEverywhere.dll'
if (-not (Test-Path -LiteralPath $dllPath)) { throw "Missing build output: $dllPath" }
$asm = [Reflection.Assembly]::LoadFile($dllPath)
$refs = @($asm.GetReferencedAssemblies() | Sort-Object Name)
$refNames = @($refs | ForEach-Object { $_.Name })
$forbiddenRefs = @($refNames | Where-Object { $_ -match 'CommonAPI|LDBTool|DSPModSave|RecipeSlots' })
if ($forbiddenRefs.Count -gt 0) { throw "Forbidden assembly references: $($forbiddenRefs -join ', ')" }
Pass 'built DLL has no CommonAPI / LDBTool / DSPModSave / RecipeSlots assembly references'

$dspCoreRef = @($refs | Where-Object { $_.Name -eq 'DSPCore' })
if ($dspCoreRef.Count -ne 1) { throw 'Built DLL does not reference DSPCore exactly once' }
Pass 'built DLL references DSPCore'

$bepRef = @($refs | Where-Object { $_.Name -eq 'BepInEx' })
$harmonyRef = @($refs | Where-Object { $_.Name -eq '0Harmony' })
if ($bepRef.Count -ne 1 -or $bepRef[0].Version.ToString() -ne '5.4.17.0') { throw "Expected BepInEx 5.4.17.0, got $($bepRef | ForEach-Object { $_.Version })" }
if ($harmonyRef.Count -ne 1 -or $harmonyRef[0].Version.ToString() -ne '2.5.5.0') { throw "Expected 0Harmony 2.5.5.0, got $($harmonyRef | ForEach-Object { $_.Version })" }
Pass 'BepInEx 5.4.17.0 / 0Harmony 2.5.5.0 references match the DSPCore 0.3.0 runtime baseline'

$manifest = Get-Content -LiteralPath (Join-Path $root 'manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$deps = @($manifest.dependencies)
if ($deps -notcontains 'DSPModding-DSPCore-0.3.0') { throw 'manifest.json is missing DSPModding-DSPCore-0.3.0 dependency' }
Pass 'Thunderstore manifest declares DSPModding-DSPCore-0.3.0'

$pluginText = Get-Content -LiteralPath (Join-Path $root 'Plugin.cs') -Raw -Encoding UTF8
$pluginVersion = [regex]::Match($pluginText, 'public const string Version = "([^"]+)"').Groups[1].Value
[xml]$projXml = Get-Content -LiteralPath $csproj -Raw -Encoding UTF8
$csprojVersion = [string](@($projXml.Project.PropertyGroup | ForEach-Object { [string]$_.Version } | Where-Object { $_ -match '^\d' })[0])
$pluginVersion = $pluginVersion.Trim()
$csprojVersion = $csprojVersion.Trim()
if ($pluginVersion -ne $manifest.version_number -or $pluginVersion -ne $csprojVersion) {
    throw "Version mismatch: Plugin=$pluginVersion csproj=$csprojVersion manifest=$($manifest.version_number)"
}
Pass "version consistent across Plugin.cs / csproj / manifest ($pluginVersion)"

$sourceFiles = @(Get-ChildItem -LiteralPath $root -Recurse -Filter '*.cs' -File | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' })
$legacyHits = @()
foreach ($f in $sourceFiles) {
    $lineNo = 0
    foreach ($line in [IO.File]::ReadAllLines($f.FullName)) {
        $lineNo++
        $trim = $line.Trim()
        if ($trim.StartsWith('//')) { continue }
        if ($trim -match '\bCommonAPI\b|\bLDBTool\b|\bFinshed\b|using\s+BepInEx\.Configuration|ConfigEntry<|\bConfig\.Bind\(|\bcfg\.Bind\(') {
            $legacyHits += ($f.FullName.Substring($root.Length + 1) + ':' + $lineNo + ': ' + $trim)
        }
        if ($trim -match 'ForSettingsPage\(|\.AsUpgrade\(|: CorePlanetSystem\b|mod\.PlanetSystem<|\bmod\.CreateProtos\(|\bmod\.FinalizeProtos\(|\.Localization\.Add\(') {
            $legacyHits += ($f.FullName.Substring($root.Length + 1) + ':' + $lineNo + ': ' + $trim)
        }
    }
}
if ($legacyHits.Count -gt 0) {
    $legacyHits | ForEach-Object { Write-Host $_ }
    throw "Legacy API usage found in source ($($legacyHits.Count) hit(s))"
}
Pass 'no live source usage of CommonAPI / LDBTool / BepInEx ConfigEntry / Config.Bind'

$required = @(
    @{ File = 'Plugin.cs'; Token = '[BepInDependency(DSPCorePlugin.PluginGuid)]'; Label = 'BepInDependency DSPCore' },
    @{ File = 'Plugin.cs'; Token = 'DspCore.Bind(this)'; Label = 'DspCore.Bind' },
    @{ File = 'Plugin.cs'; Token = 'Mod.Save.Register('; Label = 'DSPCore mod.Save registration' },
    @{ File = 'Plugin.cs'; Token = 'Lifecycle.OnUpdate(DispenserPlanetSystem.TickAll)'; Label = 'DSPCore frame lifecycle -> hidden queue' },
    @{ File = 'ModConfig.cs'; Token = 'OptionsSection('; Label = 'DSPCore OptionsSection' },
    @{ File = 'ModConfig.cs'; Token = '.ShowInSettings()'; Label = 'DSPCore options settings-page visibility' },
    @{ File = 'ModConfig.cs'; Token = 'BindBool('; Label = 'DSPCore typed option binding' },
    @{ File = 'Core\FlightControlTech.cs'; Token = 'data.CreateTech('; Label = 'DSPCore Data builder CreateTech' },
    @{ File = 'Core\FlightControlTech.cs'; Token = 'ResearchCost.Hash('; Label = 'DSPCore ResearchCost declaration' },
    @{ File = 'Core\FlightControlTech.cs'; Token = 'new ProtoStableId('; Label = 'DSPCore stable identity declaration' },
    @{ File = 'Core\FlightControlTech.cs'; Token = '.Page(TechPage.Upgrade)'; Label = 'DSPCore explicit upgrade page projection' },
    @{ File = 'Core\FlightControlTech.cs'; Token = 'mod.Data('; Label = 'DSPCore Data phase' },
    @{ File = 'Core\FlightControlTech.cs'; Token = 'mod.DataFinalFixes('; Label = 'DSPCore DataFinalFixes ID readback' },
    @{ File = 'Localization.cs'; Token = 'mod.Localization.SetText('; Label = 'DSPCore localization registration' },
    @{ File = 'Patches\PatchRegistry.cs'; Token = 'mod.Patch('; Label = 'DSPCore patch platform' },
    @{ File = 'Core\DispenserPlanetSystem.cs'; Token = 'ConditionalWeakTable<PlanetFactory, DispenserPlanetSystem>'; Label = 'MOD-managed per-factory system registry' },
    @{ File = 'Core\DispenserPlanetSystem.cs'; Token = 'internal static void SaveHiddenMappings(BinaryWriter'; Label = 'DSPCore mod.Save sidecar export' },
    @{ File = 'Core\DispenserPlanetSystem.cs'; Token = 'internal static void LoadHiddenMappings(BinaryReader'; Label = 'DSPCore mod.Save sidecar import' }
)
foreach ($item in $required) {
    $text = Get-Content -LiteralPath (Join-Path $root $item.File) -Raw -Encoding UTF8
    if ($text.IndexOf($item.Token, [StringComparison]::Ordinal) -lt 0) { throw "Missing DSPCore integration: $($item.Label) ($($item.Token)) in $($item.File)" }
}
Pass "all $($required.Count) required DSPCore integration points are present in source"

if (-not (Test-Path -LiteralPath (Join-Path $root 'Core\HiddenDispensers.cs')) -and
    -not (Test-Path -LiteralPath (Join-Path $root 'Core\VirtualStorages.cs'))) {
    Pass 'legacy global static registries (HiddenDispensers / VirtualStorages) are removed'
} else { throw 'Legacy static registry file still exists' }

Write-Host ""
Write-Host ("ALL CHECKS PASSED (" + $checks + ")")
Write-Host ("DLL: " + $dllPath + " (" + (Get-Item -LiteralPath $dllPath).Length + " bytes)")
Write-Host ("SHA256: " + (Get-FileHash -LiteralPath $dllPath -Algorithm SHA256).Hash)
