<#
.SYNOPSIS
  Builds PadForge: unit tests, self-contained publish, then the installer (if Inno Setup 6 is available).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File build.ps1
  powershell -ExecutionPolicy Bypass -File build.ps1 -SkipTests -Iscc "D:\Tools\Inno Setup 6\ISCC.exe"
#>
param(
    [switch]$SkipTests,
    [string]$Iscc = ""
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
$publish = Join-Path $artifacts 'publish'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

function Step($text) { Write-Host "`n=== $text ===" -ForegroundColor Cyan }

# Single source of the version: Directory.Build.props
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Version invalide dans Directory.Build.props : $version" }
Write-Host "PadForge $version"

if (-not $SkipTests) {
    Step 'Tests unitaires'
    dotnet test (Join-Path $root 'tests\PadForge.Core.Tests') -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Les tests ont échoué.' }
}

Step 'Publication autonome (win-x64)'
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish (Join-Path $root 'src\PadForge.App') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:DebugType=none -o $publish
if ($LASTEXITCODE -ne 0) { throw 'La publication de PadForge a échoué.' }
dotnet publish (Join-Path $root 'tools\PadForge.SelfTest') -c Release -r win-x64 --self-contained true `
    -p:DebugType=none -o $publish
if ($LASTEXITCODE -ne 0) { throw "La publication de l'autotest a échoué." }

# Official driver installers, shipped unmodified: pinned SHA-256 + Authenticode signature of the author.
$drivers = @(
    @{ Name = 'ViGEmBus_1.22.0_x64_x86_arm64.exe'
       Url = 'https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe'
       Sha256 = '89220A7865076B342892F98865F3499FB7C4CFD673159E89D352C360FD014C6A' },
    @{ Name = 'HidHide_1.5.230_x64.exe'
       Url = 'https://github.com/nefarius/HidHide/releases/download/v1.5.230.0/HidHide_1.5.230_x64.exe'
       Sha256 = 'F4BBBCB82E6258641B887C74BC81C4C5F66E4AA811808DFC304347687B7605F6' }
)
New-Item -ItemType Directory -Force (Join-Path $publish 'redist') | Out-Null
foreach ($driver in $drivers) {
    $redist = Join-Path $root "installer\redist\$($driver.Name)"
    if (-not (Test-Path $redist)) {
        Step "Téléchargement de $($driver.Name) (GitHub officiel)"
        New-Item -ItemType Directory -Force (Split-Path $redist) | Out-Null
        Invoke-WebRequest $driver.Url -OutFile $redist -UseBasicParsing
    }
    $hash = (Get-FileHash $redist -Algorithm SHA256).Hash
    if ($hash -ne $driver.Sha256) { throw "Empreinte inattendue pour $redist : $hash" }
    $sig = Get-AuthenticodeSignature $redist
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'Nefarius Software Solutions') {
        throw "Signature inattendue pour $redist : $($sig.Status) $($sig.SignerCertificate.Subject)"
    }
    Copy-Item $redist (Join-Path $publish 'redist') -Force
}

Step 'Archive portable'
$zip = Join-Path $artifacts "PadForge-$version-portable-x64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $zip
Write-Host "Archive : $zip"

Step 'Installateur'
if (-not $Iscc) {
    $candidates = @(
        (Join-Path $root '.tools\InnoSetup\ISCC.exe'),
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )
    $Iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $Iscc) {
    Write-Warning "Inno Setup 6 introuvable : installateur non généré. Installez-le (https://jrsoftware.org/isdl.php) ou passez -Iscc <chemin\ISCC.exe>."
    exit 0
}
& $Iscc "/DAppVersion=$version" (Join-Path $root 'installer\PadForge.iss')
if ($LASTEXITCODE -ne 0) { throw "La compilation de l'installateur a échoué." }
$setup = Join-Path $artifacts "PadForge-$version-setup-x64.exe"
# Same installer under a fixed name, for permanent links: .../releases/latest/download/PadForge-setup-x64.exe
Copy-Item $setup (Join-Path $artifacts 'PadForge-setup-x64.exe') -Force
$sums = foreach ($f in @($setup, (Join-Path $artifacts 'PadForge-setup-x64.exe'), $zip)) {
    "{0}  {1}" -f (Get-FileHash $f -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $f -Leaf)
}
[IO.File]::WriteAllLines((Join-Path $artifacts 'SHA256SUMS.txt'), $sums)
Write-Host "`nInstallateur : $setup" -ForegroundColor Green
