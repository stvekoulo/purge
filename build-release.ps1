#Requires -Version 7.2
param(
    [switch]$SkipStartupTest,
    [switch]$NoRestore,
    [switch]$AllowUntracked,
    [string]$SigningKeyFile = (Join-Path $PSScriptRoot "..\purge-update-signing-key.pem")
)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = $PSScriptRoot
if (Test-Path "E:\dev\dotnet\dotnet.exe") {
    $env:DOTNET_ROOT = "E:\dev\dotnet"
    $env:PATH = "E:\dev\dotnet;$env:PATH"
}
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$iscc = if (Test-Path "E:\dev\inno-setup\tools\ISCC.exe") { "E:\dev\inno-setup\tools\ISCC.exe" } else { (Get-Command ISCC -ErrorAction Stop).Source }
$csproj = Join-Path $root "PurgeWin.csproj"
$issFile = Join-Path $root "installer\PurgeSetup.iss"
$version = ([xml](Get-Content $csproj)).Project.PropertyGroup.Version | Select-Object -First 1
$distDir = Join-Path $root "dist"
$repo = "stvekoulo/purge"

New-Item -ItemType Directory -Path $distDir -Force | Out-Null

# GitHub Actions is not used: these local checks replace the CI. No release
# is built when one fails, and no release is built without the signing key.
if (!(Test-Path -LiteralPath $SigningKeyFile) -and [string]::IsNullOrWhiteSpace($env:PURGE_UPDATE_SIGNING_KEY)) {
    throw "Update signing key not found: $SigningKeyFile"
}
# A published version is never rebuilt: clients would not be offered it, and
# replacing its assets would change binaries behind the same version.
if (Get-Command gh -ErrorAction SilentlyContinue) {
    gh release view "v$version" --repo $repo *> $null
    if ($LASTEXITCODE -eq 0) { throw "Release v$version already exists on GitHub: bump <Version> in PurgeWin.csproj" }
}
# Untracked sources mean the committed tree would not build what is released.
$untracked = git -C $root status --porcelain --untracked-files=all -- "*.cs" "*.xaml" "*.ps1" "*.iss" | Where-Object { $_.StartsWith("?? ") }
if ($untracked -and !$AllowUntracked) { throw "Untracked source files (git add them, or pass -AllowUntracked):`n$($untracked -join "`n")" }

Write-Host "=== Running regression tests ==="
& $dotnet run --project (Join-Path $root "Tests\UpdateTests.csproj") -v quiet
if ($LASTEXITCODE -ne 0) { throw "Regression tests failed (exit $LASTEXITCODE)" }

$buildArch = {
    param($arch, $platform)
    Write-Host "=== Building $arch ($platform) ==="
    $targetDir = Join-Path $root "bin\$platform\Release\net10.0-windows10.0.19041.0\win-$arch"
    $outDir = Join-Path $targetDir "publish-$version"
    if (Test-Path -LiteralPath $outDir) { Remove-Item -LiteralPath $outDir -Recurse -Force }

    $restoreArgs = @(if ($NoRestore) { "--no-restore" })
    # No .pdb in the release: it only carries local source paths.
    & $dotnet publish @restoreArgs $csproj -c Release -r win-$arch --self-contained true -p:Platform=$platform -p:DebugType=None -o $outDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $arch (exit $LASTEXITCODE)" }

    # Ensure PRI and XBF resources are co-located in the publish directory
    foreach ($pri in @("Purge.pri", "resources.pri")) {
        if (Test-Path "$targetDir\$pri") { Copy-Item "$targetDir\$pri" "$outDir\$pri" -Force }
    }
    # Only XBF of views that still exist: a deleted view must not ship.
    foreach ($folder in @("Views", "Controls", "Theme")) {
        $srcFolder = Join-Path $targetDir $folder
        if (!(Test-Path $srcFolder)) { continue }
        $destFolder = Join-Path $outDir $folder
        New-Item -ItemType Directory -Path $destFolder -Force | Out-Null
        Get-ChildItem $srcFolder -Filter *.xbf | Where-Object { Test-Path (Join-Path $root "$folder\$($_.BaseName).xaml") } |
            Copy-Item -Destination $destFolder -Force
    }

    foreach ($required in @("Purge.exe", "Purge.dll", "Purge.pri", "Microsoft.UI.Xaml.dll", "Resources\windows-cache-catalog.json")) {
        if (!(Test-Path -LiteralPath (Join-Path $outDir $required) -PathType Leaf)) {
            throw "Missing publish file for ${arch}: $required"
        }
    }
    if (!$SkipStartupTest -and [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant() -eq $arch) {
        & (Join-Path $root "scripts\Test-Startup.ps1") -Executable "$outDir\Purge.exe" -ExpectedVersion "$version.0"
    }

    Write-Host "  -> Compiling Inno Setup for $arch..."
    & $iscc "/DMyAppVersion=$version" "/DMyArch=$arch" "/DSourceDir=$outDir" $issFile
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed for $arch (exit $LASTEXITCODE)" }
    & (Join-Path $root "scripts\Sign-Update.ps1") -Installer "$distDir\Purge-$version-win-$arch-Setup.exe" -KeyFile $SigningKeyFile

    Write-Host "  -> Creating portable ZIP for $arch..."
    $zipPath = "$distDir\Purge-$version-win-$arch.zip"
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($outDir, $zipPath)
}

& $buildArch "x64" "x64"
& $buildArch "arm64" "ARM64"
& $buildArch "x86" "x86"

Write-Host "=== Computing SHA256 checksums ==="
foreach ($arch in @("x64", "arm64", "x86")) {
    if (!(Test-Path -LiteralPath "$distDir\Purge-$version-win-$arch-Setup.exe.sig")) { throw "Missing signature for $arch installer" }
}
# Without its .sig, an installer is refused by the in-app updater.
$assets = Get-ChildItem "$distDir\Purge-$version-win-*" | Where-Object { $_.Name -match '(-Setup\.exe(\.sig)?|\.zip)$' }
$assets | ForEach-Object { "$((Get-FileHash -Algorithm SHA256 $_.FullName).Hash.ToLower())  $($_.Name)" } |
    Out-File -FilePath "$distDir\SHA256SUMS.txt" -Encoding utf8NoBOM
$assets = @($assets) + (Get-Item "$distDir\SHA256SUMS.txt")

Write-Host "=== v$version build and package complete! ==="
Write-Host ""
Write-Host "Files to attach to the GitHub release v$version (the .sig files are mandatory):" -ForegroundColor Yellow
$assets | ForEach-Object { Write-Host "  $($_.Name)" }
Write-Host ""
Write-Host "Publish with GitHub CLI (add the Linux packages to the same release if any):"
Write-Host "  gh release create v$version --repo $repo --title `"Purge $version`" --generate-notes --latest $(($assets | ForEach-Object { '"' + $_.FullName + '"' }) -join ' ')"
