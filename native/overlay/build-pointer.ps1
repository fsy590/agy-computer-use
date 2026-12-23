# Builds agy-cua-pointer.exe with the C# compiler that ships with Windows: no SDK, no NuGet, no WPF templates.
#
#   powershell -ExecutionPolicy Bypass -File build-pointer.ps1
#
# Output: dist\agy-cua-pointer.exe next to this script's parent. The running exe is moved aside to
# .old first, so the build also works while an older copy is still held open by a live helper.

$ErrorActionPreference = 'Stop'

$here = $PSScriptRoot
$root = Split-Path -Parent (Split-Path -Parent $here)
$source = Join-Path $here 'src'
$dist = Join-Path $root 'dist\bin'
$output = Join-Path $dist 'agy-cua-pointer.exe'

if (-not (Test-Path $output) -and -not (Test-Path $dist)) { New-Item -ItemType Directory -Path $dist | Out-Null }
elseif (-not (Test-Path $dist)) { New-Item -ItemType Directory -Path $dist | Out-Null }

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path $compiler)) { throw "csc.exe not found at $compiler; this script needs the .NET Framework 4 compiler that ships with Windows." }

$wpf = Join-Path $framework 'WPF'
$references = New-Object System.Collections.Generic.List[string]
$wanted = @(
    (Join-Path $framework 'System.dll'),
    (Join-Path $framework 'System.Core.dll'),
    (Join-Path $framework 'System.Web.Extensions.dll'),
    (Join-Path $framework 'System.Xaml.dll'),
    (Join-Path $wpf 'WindowsBase.dll'),
    (Join-Path $wpf 'PresentationCore.dll'),
    (Join-Path $wpf 'PresentationFramework.dll')
)
foreach ($path in $wanted) {
    if (Test-Path $path) { $references.Add($path) }
    else { Write-Warning "missing reference: $path" }
}

$sources = Get-ChildItem -Path $source -Filter *.cs | Sort-Object Name
if (-not $sources) { throw "no .cs files under $source" }

# Clean up stale rotated binaries from previous live rebuilds when unlocked.
Get-ChildItem -Path $dist -Filter 'agy-cua-pointer.*.old.exe' -ErrorAction SilentlyContinue | ForEach-Object {
    try { Remove-Item $_.FullName -Force -ErrorAction Stop } catch { }
}

$temporary = Join-Path $dist 'agy-cua-pointer.new.exe'
$response = Join-Path $here 'build.rsp'
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('/target:winexe')
$lines.Add('/platform:x64')
$lines.Add('/optimize+')
$lines.Add('/codepage:65001')
$lines.Add('/utf8output')
$lines.Add('/nologo')
$lines.Add('/warn:4')
$lines.Add('/main:AgyCua.Overlay.Program')
$lines.Add('/out:"' + $temporary + '"')
foreach ($reference in $references) { $lines.Add('/reference:"' + $reference + '"') }
foreach ($file in $sources) { $lines.Add('"' + $file.FullName + '"') }
try {
    Set-Content -Path $response -Value $lines -Encoding UTF8
    & $compiler ('@' + $response)
    if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }
} finally {
    if (Test-Path $response) { Remove-Item -Path $response -Force -ErrorAction SilentlyContinue }
}

if (Test-Path $output) {
    $stamp = Get-Date -Format 'yyyyMMddHHmmss'
    $old = [System.IO.Path]::ChangeExtension($output, $null).TrimEnd('.') + '.' + $stamp + '.old.exe'
    try { Move-Item -Path $output -Destination $old -Force } catch { Write-Warning "could not move the running exe aside: $_" }
}

Move-Item -Path $temporary -Destination $output -Force
Write-Host "built: $output"
Write-Host "size : $((Get-Item $output).Length) bytes"