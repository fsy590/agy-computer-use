# Build Agy Computer Use native Windows helper with system .NET Framework csc.exe (zero external SDK required).
$ErrorActionPreference = 'Stop'

$pluginRoot = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $pluginRoot 'dist\bin'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
  throw "System csc.exe not found at $csc"
}

$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$wpf = Join-Path $fw 'WPF'
$src = Join-Path $PSScriptRoot 'CuaWindowsHelper.cs'
$manifest = Join-Path $PSScriptRoot 'app.manifest'
$exe = Join-Path $outDir 'agy-cua-windows.exe'
$tmpExe = Join-Path $outDir 'agy-cua-windows.new.exe'

# Clean up stale rotated binaries from previous live rebuilds when unlocked.
Get-ChildItem -Path $outDir -Filter 'agy-cua-windows.*.old' -ErrorAction SilentlyContinue | ForEach-Object {
  try { Remove-Item $_.FullName -Force -ErrorAction Stop } catch { }
}

$argsList = @(
  '/nologo',
  '/target:exe',
  '/platform:x64',
  '/optimize+',
  '/codepage:65001',
  '/utf8output',
  "/win32manifest:$manifest",
  "/out:$tmpExe",
  "/r:$fw\System.dll",
  "/r:$fw\System.Core.dll",
  "/r:$fw\System.Drawing.dll",
  "/r:$fw\System.Windows.Forms.dll",
  "/r:$fw\System.Web.Extensions.dll",
  "/r:$wpf\WindowsBase.dll",
  "/r:$wpf\UIAutomationClient.dll",
  "/r:$wpf\UIAutomationTypes.dll",
  $src
)

& $csc @argsList
if ($LASTEXITCODE -ne 0) {
  throw "csc.exe failed with exit code $LASTEXITCODE"
}

if (Test-Path $exe) {
  try {
    Move-Item -Path $tmpExe -Destination $exe -Force -ErrorAction Stop
  } catch {
    # Running helper locks overwrite on Windows NTFS, but renaming the running image succeeds.
    $oldExe = Join-Path $outDir ("agy-cua-windows.{0}.old" -f (Get-Date -Format 'yyyyMMddHHmmss'))
    Move-Item -Path $exe -Destination $oldExe -Force
    Move-Item -Path $tmpExe -Destination $exe -Force
  }
} else {
  Move-Item -Path $tmpExe -Destination $exe -Force
}

Write-Output "BUILT_OK: $exe ($((Get-Item $exe).Length) bytes)"
