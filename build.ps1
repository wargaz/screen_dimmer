# Builds ScreenDimmer.exe with the C# compiler that ships with Windows (.NET Framework 4.8).
# Nothing needs to be installed.
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src = Join-Path $PSScriptRoot 'src'
$out = Join-Path $PSScriptRoot 'bin'
# The running app locks its own exe, so build next to it first.
$new = Join-Path $out 'new'
New-Item -ItemType Directory -Force $new | Out-Null

$files = Get-ChildItem $src -Filter *.cs | ForEach-Object { $_.FullName }
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
    "/out:$new\ScreenDimmer.exe" "/win32manifest:$src\app.manifest" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll $files
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
try { Copy-Item "$new\ScreenDimmer.exe" "$out\ScreenDimmer.exe" -Force }
catch { throw "Built $new\ScreenDimmer.exe, but could not replace $out\ScreenDimmer.exe. Exit ScreenDimmer and run this again. ($_)" }
Write-Host "Done: $out\ScreenDimmer.exe"
