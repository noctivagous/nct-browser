# Builds nctlexbor.dll (lexbor amalgamation + nct_lexbor_shim.c) into win-x64\.
# Toolchain, in order of preference: a full MSVC install (headers present), or
# zig cc (downloaded to ~/tools/zig when missing — self-contained, no install).
# The amalgamation is generated code (lexbor v2.7.0, modules=html,
# port=windows_nt) and is not committed; it is downloaded here when missing.
# See README.md in this folder.
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$header = Join-Path $here 'lexbor_html.h'
if (-not (Test-Path $header)) {
    Write-Host 'Downloading lexbor amalgamation (v2.7.0, html, windows_nt)...'
    Invoke-WebRequest -Uri 'https://lexbor.com/api/amalgamation?version=v2.7.0&modules=html&port=windows_nt&ext=h&filename=lexbor_html' -OutFile $header
}
New-Item -ItemType Directory -Force (Join-Path $here 'win-x64') | Out-Null
$outDll = Join-Path $here 'win-x64\nctlexbor.dll'
$shim = Join-Path $here 'nct_lexbor_shim.c'

# 1) MSVC with headers.
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = if (Test-Path $vswhere) { & $vswhere -latest -property installationPath }
$msvc = if ($vs) { Get-ChildItem (Join-Path $vs 'VC\Tools\MSVC') -Directory -ErrorAction SilentlyContinue |
    Where-Object { Test-Path (Join-Path $_.FullName 'include\vcruntime.h') } |
    Sort-Object Name -Descending | Select-Object -First 1 }
if ($msvc) {
    $kitRoot = 'C:\Program Files (x86)\Windows Kits\10'
    $kit = Get-ChildItem (Join-Path $kitRoot 'Lib') -Directory | Sort-Object Name -Descending | Select-Object -First 1
    $env:INCLUDE = "$($msvc.FullName)\include;$(Join-Path $kitRoot "Include\$($kit.Name)\ucrt");$(Join-Path $kitRoot "Include\$($kit.Name)\shared");$(Join-Path $kitRoot "Include\$($kit.Name)\um")"
    $env:LIB = "$($msvc.FullName)\lib\x64;$(Join-Path $kitRoot "Lib\$($kit.Name)\ucrt\x64");$(Join-Path $kitRoot "Lib\$($kit.Name)\um\x64")"
    & (Join-Path $msvc.FullName 'bin\Hostx64\x64\cl.exe') /nologo /std:c11 /LD /O2 /w $shim /Fe:$outDll
    if ($LASTEXITCODE -ne 0) { throw "cl failed with exit code $LASTEXITCODE" }
    Write-Host "Built $outDll (MSVC)"
    return
}

# 2) zig cc, provisioned under ~/tools/zig when absent.
$zig = (Get-Command zig -ErrorAction SilentlyContinue).Source
if (-not $zig) {
    $zigDir = Join-Path $env:USERPROFILE 'tools\zig'
    $zig = Join-Path $zigDir 'zig.exe'
    if (-not (Test-Path $zig)) {
        Write-Host 'Downloading zig 0.15.1 (self-contained C toolchain)...'
        $zip = Join-Path $env:TEMP 'zig-windows.zip'
        Invoke-WebRequest -Uri 'https://ziglang.org/download/0.15.1/zig-x86_64-windows-0.15.1.zip' -OutFile $zip
        $extract = Join-Path $env:USERPROFILE 'tools\zig-extract'
        Expand-Archive -Path $zip -DestinationPath $extract -Force
        New-Item -ItemType Directory -Force $zigDir | Out-Null
        Copy-Item (Join-Path $extract 'zig-x86_64-windows-0.15.1\*') $zigDir -Recurse -Force
    }
}
& $zig cc -target x86_64-windows-gnu -shared -O2 -w -o $outDll $shim
if ($LASTEXITCODE -ne 0) { throw "zig cc failed with exit code $LASTEXITCODE" }
Write-Host "Built $outDll (zig cc)"
