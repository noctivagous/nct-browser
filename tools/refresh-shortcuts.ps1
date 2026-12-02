<#
.SYNOPSIS
Build the Debug desktop shortcut from this checkout without closing open browsers.
#>
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$engine = Join-Path $repo 'external\nct-layout-engine'
$project = Join-Path $repo 'src\Nct.Browser.App\Nct.Browser.App.csproj'
$buildRoot = 'C:\dev\nct-browser-snapshots'
$desktop = [Environment]::GetFolderPath('Desktop')
$shell = New-Object -ComObject WScript.Shell

function Get-Revision([string]$path) {
    $value = git -C $path rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read git revision in $path" }
    return $value.Trim()
}
function Get-Status([string]$path) {
    $lines = @(git -C $path status --porcelain --untracked-files=all)
    if ($LASTEXITCODE -ne 0) { throw "Cannot read git status in $path" }
    return ($lines -join "`n")
}
function Get-BuildInfo([string]$path) {
    $bytes = [IO.File]::ReadAllBytes((Join-Path $path 'Nct.Browser.App.dll'))
    foreach ($offset in 0, 1) {
        $length = $bytes.Length - $offset; if ($length % 2) { $length-- }
        $text = [Text.Encoding]::Unicode.GetString($bytes, $offset, $length)
        $match = [regex]::Match($text, 'NCTBUILD\|browser=([0-9a-f]{40}|unknown)\|engine=([0-9a-f]{40}|unknown)\|config=(\w+)\|built=([^|]+)\|dirty=(true|false)')
        if ($match.Success) { return $match }
    }
    throw "No build provenance found in $path"
}

$browserCommit = Get-Revision $repo
$engineCommit = Get-Revision $engine
$browserStatus = Get-Status $repo
$engineStatus = Get-Status $engine
$dirty = if ($browserStatus) { 'true' } else { 'false' }
$shortcutPath = Join-Path $desktop 'NCT Browser (Debug).lnk'
if (-not (Test-Path -LiteralPath $shortcutPath)) { throw "Desktop shortcut not found: $shortcutPath" }
$snapshot = Join-Path $buildRoot ([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0,8))
$debug = Join-Path $snapshot 'Debug'
New-Item -ItemType Directory -Path $debug -Force | Out-Null
Write-Host "Source: $repo"
Write-Host "Browser: $browserCommit  engine: $engineCommit  dirty: $dirty"
Write-Host "Snapshot: $snapshot"

& dotnet build $project -c Debug -o $debug --nologo
if ($LASTEXITCODE -ne 0) { throw 'Debug build failed; the shortcut was not changed.' }
if ((Get-Revision $repo) -ne $browserCommit -or (Get-Revision $engine) -ne $engineCommit -or
    (Get-Status $repo) -ne $browserStatus -or (Get-Status $engine) -ne $engineStatus) {
    throw 'Source revisions or status changed while building; the shortcut was not changed.'
}
if (-not (Test-Path -LiteralPath (Join-Path $debug 'Nct.Browser.App.exe'))) { throw 'Missing Debug executable.' }
$info = Get-BuildInfo $debug
if ($info.Groups[1].Value -ne $browserCommit -or $info.Groups[2].Value -ne $engineCommit -or
    $info.Groups[3].Value -ne 'Debug' -or $info.Groups[5].Value -ne $dirty) {
    throw 'Debug embedded build provenance does not match; the shortcut was not changed.'
}
Write-Host "Debug verified: $($info.Value)"

# Preserve the shortcut's icon and other settings; restore its old target if
# saving or reading back the new target fails.
$link = $shell.CreateShortcut($shortcutPath)
$oldTarget = $link.TargetPath
$oldWorkingDirectory = $link.WorkingDirectory
try {
    $link.TargetPath = Join-Path $debug 'Nct.Browser.App.exe'
    $link.WorkingDirectory = $debug
    $link.Save()
    $actual = $shell.CreateShortcut($shortcutPath)
    if ($actual.TargetPath -ne $link.TargetPath -or $actual.WorkingDirectory -ne $link.WorkingDirectory) {
        throw "Shortcut read-back failed: $shortcutPath"
    }
} catch {
    $link.TargetPath = $oldTarget
    $link.WorkingDirectory = $oldWorkingDirectory
    $link.Save()
    throw
}
Write-Host "The Debug shortcut now points to the verified snapshot: $snapshot"
Write-Host 'Already-open browser windows keep running their existing version; reopen a shortcut for the new build.'
