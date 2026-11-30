param(
    [ValidateSet("x64")]
    [string]$Arch = "x64"
)

$ErrorActionPreference = "Stop"

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
$configPath = Join-Path $repoRoot "packaging\store.config.json"
$templatePath = Join-Path $repoRoot "packaging\msix\AppxManifest.template.xml"
$projPath = Join-Path $repoRoot "src\PartnerPulse\PartnerPulse.csproj"
$distDir = Join-Path $repoRoot "dist"
$publishDir = Join-Path $distDir "_publish_${Arch}_$PID"
$toolsDir = Join-Path $repoRoot ".tools\winsdk-buildtools"

$config = Get-Content $configPath -Raw -Encoding UTF8 | ConvertFrom-Json
$msixPath = Join-Path $distDir "PartnerPulse_$($config.Version)_${Arch}_Store.msix"
New-Item -ItemType Directory -Force -Path $distDir | Out-Null

try {
    Write-Host "[1/3] Publishing self-contained win-$Arch binary..."
    dotnet publish $projPath -c Release -r "win-$Arch" --self-contained true -o $publishDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE"
    }

    Write-Host "[2/3] Writing AppxManifest.xml..."
    $xmlEsc = { param([string]$s) [System.Security.SecurityElement]::Escape($s) }
    $manifest = Get-Content $templatePath -Raw -Encoding UTF8
    $manifest = $manifest.Replace("{{IDENTITY_NAME}}", (& $xmlEsc $config.IdentityName))
    $manifest = $manifest.Replace("{{PUBLISHER}}", (& $xmlEsc $config.Publisher))
    $manifest = $manifest.Replace("{{PUBLISHER_DISPLAY_NAME}}", (& $xmlEsc $config.PublisherDisplayName))
    $manifest = $manifest.Replace("{{DISPLAY_NAME}}", (& $xmlEsc $config.DisplayName))
    $manifest = $manifest.Replace("{{DESCRIPTION}}", (& $xmlEsc $config.Description))
    $manifest = $manifest.Replace("{{VERSION}}", (& $xmlEsc $config.Version))
    $manifest = $manifest.Replace("{{ARCH}}", (& $xmlEsc $Arch))

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText((Join-Path $publishDir "AppxManifest.xml"), $manifest, $utf8NoBom)

    $assetsSrc = Join-Path $repoRoot "packaging\msix\Assets"
    if (Test-Path $assetsSrc) {
        Copy-Item -Path $assetsSrc -Destination (Join-Path $publishDir "Assets") -Recurse -Force
    }

    function Find-MakeAppx {
        $kits = "C:\Program Files (x86)\Windows Kits\10\bin"
        if (Test-Path $kits) {
            $found = Get-ChildItem -Path $kits -Filter "makeappx.exe" -Recurse -ErrorAction SilentlyContinue |
                Where-Object { $_.FullName -match "\\x64\\" } |
                Sort-Object FullName -Descending | Select-Object -First 1
            if ($found) { return $found.FullName }
        }
        if (Test-Path $toolsDir) {
            $found = Get-ChildItem -Path $toolsDir -Filter "makeappx.exe" -Recurse -ErrorAction SilentlyContinue |
                Where-Object { $_.FullName -match "\\x64\\" } |
                Sort-Object FullName -Descending | Select-Object -First 1
            if ($found) { return $found.FullName }
        }
        return $null
    }

    $makeappx = Find-MakeAppx
    if (-not $makeappx) {
        throw "makeappx.exe not found. Install Windows SDK Build Tools or copy into .tools\winsdk-buildtools."
    }

    Write-Host "[3/3] Packing Store MSIX -> $msixPath"
    & $makeappx pack /d $publishDir /p $msixPath /o
    if ($LASTEXITCODE -ne 0) {
        throw "makeappx pack failed with exit code $LASTEXITCODE"
    }
    Write-Host "MSIX ready: $msixPath"
}
finally {
    if (Test-Path $publishDir) {
        Remove-Item $publishDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
