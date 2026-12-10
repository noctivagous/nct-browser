#Requires -Version 3.0
<#
.SYNOPSIS
    Stages the certified custom JavaScriptCore native DLLs into a checkout.

.DESCRIPTION
    Copies the 7-file certified delta set (JavaScriptCore.dll + 6 ICU 77
    DLLs) from a canonical build output folder into
    <Target>\src\Nct.Browser.Core\JavaScript\native\win-x64\.

    The source is asserted FIRST, before anything is copied: every delta
    file must exist in Source and Source's JavaScriptCore.dll must hash
    (SHA-256) to the certified value. On any failure the script writes an
    error, copies NOTHING, and exits non-zero. The staged copy is
    hash-asserted again after the copy.

    Run from anywhere:
        powershell -File tools/javascriptcore/stage-natives.ps1
    Stage another checkout:
        powershell -File tools/javascriptcore/stage-natives.ps1 -Target C:\dev\other-checkout
    Build output lives elsewhere:
        powershell -File tools/javascriptcore/stage-natives.ps1 -Source D:\jsc-out\bin

    Windows PowerShell 5.1 compatible. Dependency-free (stock PowerShell).
#>
param(
    [string]$Target = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..')),
    [string]$Source = 'C:\dev\jsc-build\build\bin'
)

$ErrorActionPreference = 'Stop'

$CertifiedHash = 'EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52'
$DeltaFiles = @(
    'JavaScriptCore.dll',
    'icudt77.dll',
    'icuin77.dll',
    'icuuc77.dll',
    'icuio77.dll',
    'icutest77.dll',
    'icutu77.dll'
)

function Fail([string]$Message) {
    Write-Error $Message -ErrorAction Continue
    exit 1
}

try {
    $Target = [System.IO.Path]::GetFullPath($Target)
    $Source = [System.IO.Path]::GetFullPath($Source)
    $Dest = Join-Path $Target 'src\Nct.Browser.Core\JavaScript\native\win-x64'

    Write-Host "Source:      $Source"
    Write-Host "Target:      $Target"
    Write-Host "Destination: $Dest"

    # 1. Assert the source BEFORE copying anything.
    $missing = @()
    foreach ($name in $DeltaFiles) {
        if (-not (Test-Path (Join-Path $Source $name) -PathType Leaf)) {
            $missing += $name
        }
    }
    if ($missing.Count -gt 0) {
        Fail ("Source check failed: missing file(s) in '{0}': {1}. Copying NOTHING." -f $Source, ($missing -join ', '))
    }

    $sourceJsc = Join-Path $Source 'JavaScriptCore.dll'
    $sourceHash = (Get-FileHash $sourceJsc -Algorithm SHA256).Hash
    if ($sourceHash -ne $CertifiedHash) {
        Fail ("Source check failed: '{0}' SHA-256 is {1}, expected certified {2}. Copying NOTHING." -f $sourceJsc, $sourceHash, $CertifiedHash)
    }
    Write-Host "Source OK: all 7 delta files present, JavaScriptCore.dll hashes to the certified value."

    # 2. Note the destination state before the copy.
    $destExisted = Test-Path $Dest -PathType Container
    $beforeCount = 0
    if ($destExisted) {
        $beforeCount = @(Get-ChildItem $Dest -File -Force).Count
        Write-Host "Destination exists with $beforeCount file(s)."
    } else {
        Write-Host "Destination does not exist yet; it will be created."
    }

    # 3. Copy the delta set, overwriting.
    New-Item -ItemType Directory -Force -Path $Dest | Out-Null
    foreach ($name in $DeltaFiles) {
        Copy-Item (Join-Path $Source $name) (Join-Path $Dest $name) -Force
    }

    # 4. Fresh worktrees hold no bundle files at all (git tracks none of
    #    the 52 bundle files, and this 7-file delta is not a full bundle).
    if ((-not $destExisted) -or ($beforeCount -eq 0)) {
        Write-Warning "The destination was absent or empty before this copy, so it now holds only the 7-file delta set, not the full native bundle. Copy the remaining bundle files from a full staged checkout (e.g. another worktree's win-x64 folder) before the engine can run."
    }

    # 5. Hash-assert the staged copy.
    $destJsc = Join-Path $Dest 'JavaScriptCore.dll'
    $destHash = (Get-FileHash $destJsc -Algorithm SHA256).Hash
    if ($destHash -ne $CertifiedHash) {
        Fail ("Staged check failed: '{0}' SHA-256 is {1}, expected certified {2}." -f $destJsc, $destHash, $CertifiedHash)
    }

    Write-Host "Copied 7 files:"
    foreach ($name in $DeltaFiles) {
        Write-Host "  $name"
    }
    Write-Host "From: $Source"
    Write-Host "To:   $Dest"
    Write-Host "Verified staged JavaScriptCore.dll SHA-256: $destHash"
    exit 0
}
catch {
    Fail ("stage-natives failed: {0}" -f $_.Exception.Message)
}
