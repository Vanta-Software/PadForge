<#
.SYNOPSIS
  Publishes a PadForge version on GitHub: build, then a release with the installer, the portable zip
  and SHA256SUMS.txt. Installed copies of PadForge then offer the update.

.DESCRIPTION
  1. Set the new version in Directory.Build.props (<Version>1.0.1</Version>), commit and push.
  2. Run:  powershell -ExecutionPolicy Bypass -File release.ps1 -Notes "What changed"
  The GitHub CLI must be signed in to the account that owns the repository (gh auth status / gh auth switch).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File release.ps1 -Notes "Stick → souris, corrections"
  powershell -ExecutionPolicy Bypass -File release.ps1 -NotesFile notes.md -SkipBuild
#>
param(
    [string]$Notes = "",
    [string]$NotesFile = "",
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'

$props = [xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)
$version = $props.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$repo = $props.Project.PropertyGroup.PadForgeUpdateRepository | Where-Object { $_ } | Select-Object -First 1
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Version invalide dans Directory.Build.props : $version" }
if (-not $repo) { throw 'PadForgeUpdateRepository est vide dans Directory.Build.props.' }
$tag = "v$version"

# Windows PowerShell 5.1 turns a native tool's stderr into errors: run git / gh with errors not fatal, check exit codes.
function Invoke-Tool {
    $ErrorActionPreference = 'Continue'
    $rest = @($args | Select-Object -Skip 1 | ForEach-Object { $_ })
    & $args[0] @rest 2>&1 | ForEach-Object { "$_" }
}

$gh = (Get-Command gh -ErrorAction SilentlyContinue).Source
if (-not $gh) { $gh = "$env:ProgramFiles\GitHub CLI\gh.exe" }
if (-not (Test-Path $gh)) { throw 'GitHub CLI (gh) introuvable.' }

Invoke-Tool $gh release view $tag --repo $repo | Out-Null
if ($LASTEXITCODE -eq 0) { throw "La version $tag existe déjà sur $repo. Augmentez <Version> dans Directory.Build.props." }

$status = git -C $root status --porcelain
if ($status) { throw "Des modifications ne sont pas enregistrées (git commit) : la version publiée doit correspondre au code du dépôt." }
$branch = (git -C $root rev-parse --abbrev-ref HEAD).Trim()
Invoke-Tool git -C $root push origin $branch
if ($LASTEXITCODE -ne 0) { throw 'git push a échoué.' }
$commit = (git -C $root rev-parse HEAD).Trim()

if (-not $SkipBuild) {
    & (Join-Path $root 'build.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'La compilation a échoué.' }
}

$files = @(
    (Join-Path $artifacts "PadForge-$version-setup-x64.exe"),
    (Join-Path $artifacts 'PadForge-setup-x64.exe'),
    (Join-Path $artifacts "PadForge-$version-portable-x64.zip"),
    (Join-Path $artifacts 'SHA256SUMS.txt')
)
foreach ($f in $files) { if (-not (Test-Path $f)) { throw "Fichier manquant : $f" } }

$notesArgs = if ($NotesFile) { @('--notes-file', $NotesFile) } elseif ($Notes) { @('--notes', $Notes) } else { @('--notes', "PadForge $version") }
Invoke-Tool $gh release create $tag @files --repo $repo --target $commit --title "PadForge $version TEST-VERSION BUGS ARE POSSIBLE" @notesArgs
if ($LASTEXITCODE -ne 0) { throw 'La création de la version GitHub a échoué.' }

Write-Host "`nVersion publiée : https://github.com/$repo/releases/tag/$tag" -ForegroundColor Green
Write-Host "Lien permanent pour un site : https://github.com/$repo/releases/latest/download/PadForge-setup-x64.exe"
