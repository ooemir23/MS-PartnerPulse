$ErrorActionPreference = "Stop"

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
$slnPath = Join-Path $repoRoot "PartnerPulse.sln"

Write-Host "[1/3] Building PartnerPulse.sln (Release)..."
dotnet build $slnPath -c Release --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE"
}

$testExe = Join-Path $repoRoot "tests\PartnerPulse.Tests\bin\Release\net10.0-windows\PartnerPulse.Tests.exe"
if (-not (Test-Path $testExe)) {
    throw "Test runner not found: $testExe"
}

Write-Host "[2/3] Running PartnerPulse.Tests.exe..."
& $testExe
if ($LASTEXITCODE -ne 0) {
    throw "PartnerPulse.Tests.exe failed with exit code $LASTEXITCODE"
}

$appExe = Join-Path $repoRoot "src\PartnerPulse\bin\Release\net10.0-windows\PartnerPulse.exe"
if (-not (Test-Path $appExe)) {
    throw "App executable not found: $appExe"
}

Write-Host "[3/3] Running PartnerPulse.exe --smoke-test..."
& $appExe --smoke-test
if ($LASTEXITCODE -ne 0) {
    throw "PartnerPulse.exe --smoke-test failed with exit code $LASTEXITCODE"
}

Write-Host "ALL CHECKS PASSED."
