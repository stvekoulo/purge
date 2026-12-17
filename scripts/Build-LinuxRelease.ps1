param(
    [switch]$SkipSelfTest,
    [switch]$NoRestore
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

$dotnet = if (Test-Path "E:\dev\dotnet\dotnet.exe") { "E:\dev\dotnet\dotnet.exe" } else { (Get-Command dotnet -ErrorAction Stop).Source }
if (Test-Path "E:\dev\dotnet") {
    $env:DOTNET_ROOT = "E:\dev\dotnet"
    $env:PATH = "E:\dev\dotnet;$env:PATH"
}
$pyCmd = Get-Command python -ErrorAction SilentlyContinue
if (-not $pyCmd) { $pyCmd = Get-Command python3 -ErrorAction Stop }
$python = $pyCmd.Source

$csproj = Join-Path $repoRoot "Linux\Purge.Linux.csproj"
$version = ([xml](Get-Content $csproj)).Project.PropertyGroup.Version | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($version)) { throw "Missing <Version> in $csproj" }

$nfpm = Get-Command nfpm -ErrorAction SilentlyContinue
if (-not $nfpm -and -not (Test-Path (Join-Path $repoRoot "artifacts\nfpm\nfpm.exe"))) {
    throw "nFPM not found in PATH or artifacts\nfpm\nfpm.exe"
}

Write-Host "=== Purge Linux local release pipeline ($version) ==="

if (-not $NoRestore) {
    Write-Host "-> Restoring Linux/Purge.Linux.csproj..."
    & $dotnet restore $csproj
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed ($LASTEXITCODE)" }
}

if (-not $SkipSelfTest) {
    Write-Host "-> Running Purge.Linux --self-test..."
    & $dotnet run --project $csproj -c Release -- --self-test
    if ($LASTEXITCODE -ne 0) { throw "Purge.Linux --self-test failed ($LASTEXITCODE)" }
}

foreach ($arch in @("x64", "arm64")) {
    $outDir = Join-Path $repoRoot "artifacts\purge-linux-$arch"
    if (Test-Path -LiteralPath $outDir) { Remove-Item -LiteralPath $outDir -Recurse -Force }
    Write-Host "-> Publishing linux-$arch..."
    & $dotnet publish $csproj -c Release -r "linux-$arch" --self-contained true -p:DebugType=None -o $outDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish linux-$arch failed ($LASTEXITCODE)" }
}

$pkgDir = Join-Path $repoRoot "artifacts\linux-$version"
if (Test-Path -LiteralPath $pkgDir) { Remove-Item -LiteralPath $pkgDir -Recurse -Force }

Write-Host "-> Packaging .deb, .rpm, .AppImage, .tar.gz and SHA256SUMS.txt..."
& $python "Linux\package.py" $version $pkgDir
if ($LASTEXITCODE -ne 0) { throw "Linux/package.py failed ($LASTEXITCODE)" }

Write-Host "-> Verifying ELF binaries, permissions, metadata and checksums..."
& $python "Linux\verify.py" $version $pkgDir
if ($LASTEXITCODE -ne 0) { throw "Linux/verify.py failed ($LASTEXITCODE)" }

$distDir = Join-Path $repoRoot "dist\linux-$version"
New-Item -ItemType Directory -Path $distDir -Force | Out-Null
Copy-Item "$pkgDir\*" $distDir -Force

Write-Host "=== Linux release ready: $distDir ==="
Get-ChildItem $distDir | Select-Object Name, Length | Sort-Object Name | Format-Table -AutoSize
