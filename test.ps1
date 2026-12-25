# Builds and runs the tests with the C# compiler that ships with Windows (.NET Framework 4.8).
# The exit code is the number of failed tests. Safe to run while ScreenDimmer is running.
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$out = Join-Path $env:TEMP ('ScreenDimmer.Tests.' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $out | Out-Null

$code = 1
try {
    $files = @(Get-ChildItem (Join-Path $PSScriptRoot 'src') -Filter *.cs | ForEach-Object { $_.FullName })
    $files += Join-Path $PSScriptRoot 'tests\Tests.cs'
    & $csc /nologo /target:exe /main:ScreenDimmer.Tests /platform:x64 /codepage:65001 `
        "/out:$out\Tests.exe" `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll $files
    if ($LASTEXITCODE -eq 0) { & "$out\Tests.exe" } else { Write-Host 'Build failed' }
    $code = $LASTEXITCODE
}
finally {
    Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue
}
exit $code
