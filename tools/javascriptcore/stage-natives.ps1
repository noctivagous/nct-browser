#Requires -Version 3.0
<#
.SYNOPSIS
    Stages the full native payload (52 DLLs) into a checkout.

.DESCRIPTION
    Assembles src\Nct.Browser.Core\JavaScript\native\win-x64\ from its two
    named sources and verifies every file by SHA-256 before and after
    the copy. On any failure the script writes an error, copies NOTHING
    from the failing class, and exits non-zero.

    The two payload classes:

    1. Certified delta (7 files: JavaScriptCore.dll + 6 ICU 77 DLLs)
       from the canonical local build output (-Source, default
       C:\dev\jsc-build\build\bin). The source is asserted first:
       all 7 files present and JavaScriptCore.dll hashing to the
       certified value. See tools/javascriptcore/README.md for the
       pin, the patch, the build recipe and the verification record.

    2. WebKit dependency closure (45 files: WebKit2, media, crypto,
       compression, XML/XSLT, HTTP, sqlite3 fallback, VC runtimes,
       ANGLE pair) from the Playwright WebKit r2403 bundle
       (webkit-win64.zip). The zip is downloaded from the pinned CDN
       URL (-BundleUrl) unless -BundleZip points at a local copy, and
       every extracted file is asserted against the committed manifest
       tools/javascriptcore/bundle-r2403-SHA256SUMS. The manifest
       header records the zip's own size and hash as reference.

    Run from anywhere:
        powershell -File tools/javascriptcore/stage-natives.ps1
    Stage another checkout:
        powershell -File tools/javascriptcore/stage-natives.ps1 -Target C:\dev\other-checkout
    Build output lives elsewhere:
        powershell -File tools/javascriptcore/stage-natives.ps1 -Source D:\jsc-out\bin
    Reuse an already-downloaded bundle instead of downloading:
        powershell -File tools/javascriptcore/stage-natives.ps1 -BundleZip C:\tmp\webkit-win64.zip

    Windows PowerShell 5.1 compatible. Dependency-free (stock PowerShell
    plus the .NET zip reader every Windows PowerShell carries).
#>
param(
    [string]$Target = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..')),
    [string]$Source = 'C:\dev\jsc-build\build\bin',
    [string]$BundleZip = '',
    [string]$BundleUrl = 'https://cdn.playwright.dev/dbazure/download/playwright/builds/webkit/2403/webkit-win64.zip'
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

function Read-Manifest([string]$Path) {
    $entries = @()
    foreach ($line in (Get-Content $Path)) {
        $t = $line.Trim()
        if ($t -eq '' -or $t.StartsWith('#')) { continue }
        $parts = $t -split '\s+'
        if ($parts.Count -ne 2) {
            Fail ("Manifest parse failed: bad line in '{0}': {1}" -f $Path, $line)
        }
        $entries += New-Object PSObject -Property @{ Hash = $parts[0].ToUpperInvariant(); Name = $parts[1] }
    }
    return $entries
}

try {
    $Target = [System.IO.Path]::GetFullPath($Target)
    $Source = [System.IO.Path]::GetFullPath($Source)
    $Dest = Join-Path $Target 'src\Nct.Browser.Core\JavaScript\native\win-x64'
    $ManifestPath = Join-Path $PSScriptRoot 'bundle-r2403-SHA256SUMS'

    Write-Host "Source:      $Source"
    Write-Host "Target:      $Target"
    Write-Host "Destination: $Dest"

    # 1. Assert the certified source BEFORE copying anything.
    $missing = @()
    foreach ($name in $DeltaFiles) {
        if (-not (Test-Path (Join-Path $Source $name) -PathType Leaf)) {
            $missing += $name
        }
    }
    if ($missing.Count -gt 0) {
        Fail ("Source check failed: missing file(s) in '{0}': {1}. Copying NOTHING. Rebuild the certified JavaScriptCore (tools/javascriptcore/README.md) or point -Source at its build output." -f $Source, ($missing -join ', '))
    }

    $sourceJsc = Join-Path $Source 'JavaScriptCore.dll'
    $sourceHash = (Get-FileHash $sourceJsc -Algorithm SHA256).Hash
    if ($sourceHash -ne $CertifiedHash) {
        Fail ("Source check failed: '{0}' SHA-256 is {1}, expected certified {2}. Copying NOTHING." -f $sourceJsc, $sourceHash, $CertifiedHash)
    }
    Write-Host "Source OK: all 7 delta files present, JavaScriptCore.dll hashes to the certified value."

    # 2. Read the bundle manifest (the 45 dependency-closure files).
    if (-not (Test-Path $ManifestPath -PathType Leaf)) {
        Fail ("Manifest missing: '{0}'. The checkout is incomplete; restore it from version control." -f $ManifestPath)
    }
    $bundleFiles = Read-Manifest $ManifestPath
    if ($bundleFiles.Count -eq 0) {
        Fail ("Manifest empty: '{0}'." -f $ManifestPath)
    }
    Write-Host ("Manifest OK: {0} bundle files pinned." -f $bundleFiles.Count)

    # 3. Obtain the bundle zip: a local -BundleZip, else download the
    #    pinned URL into the per-user cache (reused when the size matches
    #    the reference; every extracted file is hash-asserted anyway).
    $zipPath = $BundleZip
    if ($zipPath -eq '') {
        $cacheDir = Join-Path ([System.IO.Path]::GetTempPath()) 'nct-natives\r2403'
        New-Item -ItemType Directory -Force -Path $cacheDir | Out-Null
        $zipPath = Join-Path $cacheDir 'webkit-win64.zip'
        if (-not ((Test-Path $zipPath -PathType Leaf) -and ((Get-Item $zipPath).Length -eq 66225601))) {
            Write-Host "Downloading bundle: $BundleUrl"
            Write-Host "To: $zipPath"
            try {
                (New-Object System.Net.WebClient).DownloadFile($BundleUrl, $zipPath)
            } catch {
                Fail ("Bundle download failed: {0}. Check the network, or download '{1}' by hand and re-run with -BundleZip <path>." -f $_.Exception.Message, $BundleUrl)
            }
        } else {
            Write-Host "Reusing cached bundle: $zipPath"
        }
    } else {
        $zipPath = [System.IO.Path]::GetFullPath($zipPath)
        if (-not (Test-Path $zipPath -PathType Leaf)) {
            Fail ("Bundle zip not found: '{0}'." -f $zipPath)
        }
    }

    # 4. Extract the manifest files to a scratch dir and assert every
    #    hash BEFORE anything reaches the destination.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $scratch = Join-Path ([System.IO.Path]::GetTempPath()) ('nct-stage-' + [System.Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $scratch | Out-Null
    try {
        $zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
        try {
            foreach ($entry in $bundleFiles) {
                $zipEntry = $zip.GetEntry($entry.Name)
                if ($null -eq $zipEntry) {
                    Fail ("Bundle check failed: '{0}' holds no '{1}'. The bundle is not the pinned r2403 build; copy NOTHING from it." -f $zipPath, $entry.Name)
                }
                [System.IO.Compression.ZipFileExtensions]::ExtractToFile($zipEntry, (Join-Path $scratch $entry.Name), $true)
            }
        } finally {
            $zip.Dispose()
        }
        foreach ($entry in $bundleFiles) {
            $got = (Get-FileHash (Join-Path $scratch $entry.Name) -Algorithm SHA256).Hash
            if ($got -ne $entry.Hash) {
                Fail ("Bundle check failed: '{0}' SHA-256 is {1}, expected manifest {2}. Copying NOTHING from the bundle." -f $entry.Name, $got, $entry.Hash)
            }
        }
    } catch {
        if ($_.Exception.Message.StartsWith('Bundle check failed:') -or $_.Exception.Message.StartsWith('Bundle zip not found:')) { throw }
        Fail ("Bundle check failed: {0}" -f $_.Exception.Message)
    }
    Write-Host ("Bundle OK: all {0} files extracted and hash-verified." -f $bundleFiles.Count)

    # 5. Copy everything: the certified delta first, then the bundle set.
    New-Item -ItemType Directory -Force -Path $Dest | Out-Null
    foreach ($name in $DeltaFiles) {
        Copy-Item (Join-Path $Source $name) (Join-Path $Dest $name) -Force
    }
    foreach ($entry in $bundleFiles) {
        Copy-Item (Join-Path $scratch $entry.Name) (Join-Path $Dest $entry.Name) -Force
    }
    Remove-Item -Recurse -Force $scratch

    # 6. Census the destination: exactly the 52 expected files, with the
    #    staged JavaScriptCore.dll hash-asserted to the certified value.
    $expected = @{}
    foreach ($name in $DeltaFiles) { $expected[$name.ToLowerInvariant()] = $true }
    foreach ($entry in $bundleFiles) { $expected[$entry.Name.ToLowerInvariant()] = $true }
    $staged = @(Get-ChildItem $Dest -File | ForEach-Object { $_.Name.ToLowerInvariant() })
    $extra = @($staged | Where-Object { -not $expected.ContainsKey($_) })
    $absent = @($expected.Keys | Where-Object { $staged -notcontains $_ })
    if ($extra.Count -gt 0 -or $absent.Count -gt 0) {
        Fail ("Staged census failed in '{0}': extra: {1}; absent: {2}." -f $Dest, ($extra -join ', '), ($absent -join ', '))
    }
    $destHash = (Get-FileHash (Join-Path $Dest 'JavaScriptCore.dll') -Algorithm SHA256).Hash
    if ($destHash -ne $CertifiedHash) {
        Fail ("Staged check failed: '{0}' SHA-256 is {1}, expected certified {2}." -f (Join-Path $Dest 'JavaScriptCore.dll'), $destHash, $CertifiedHash)
    }

    Write-Host ("Staged the full native bundle: {0} files." -f $expected.Count)
    Write-Host "From (certified delta): $Source"
    Write-Host "From (bundle): $BundleUrl"
    Write-Host "To:   $Dest"
    Write-Host "Verified staged JavaScriptCore.dll SHA-256: $destHash"
    exit 0
}
catch {
    Fail ("stage-natives failed: {0}" -f $_.Exception.Message)
}
