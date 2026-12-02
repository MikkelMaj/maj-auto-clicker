param([switch]$Package)

$ErrorActionPreference = 'Stop'
$framework = if ([Environment]::Is64BitOperatingSystem) { 'Framework64' } else { 'Framework' }
$compiler = Join-Path $env:WINDIR "Microsoft.NET\$framework\v4.0.30319\csc.exe"
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The Windows .NET Framework C# compiler was not found.'
}

$outputPath = Join-Path $PSScriptRoot 'MAJ Auto Clicker.exe'
$manifestPath = Join-Path $PSScriptRoot 'ClickRecorder.manifest'
$iconPath = Join-Path $PSScriptRoot 'MAJ Auto Clicker.ico'
$sources = @('ClickRecorder.cs', 'ClickTestWindow.cs', 'NativeMouse.cs', 'SequenceFile.cs', 'CursorPath.cs', 'AppPalette.cs') | ForEach-Object {
    Join-Path $PSScriptRoot $_
}
$compilerOptions = @(
    '/nologo', '/target:winexe', '/platform:anycpu', '/langversion:5', '/codepage:65001', '/optimize+', '/warnaserror+'
    "/out:$outputPath", "/win32manifest:$manifestPath", "/win32icon:$iconPath", "/resource:$iconPath,ClickRecorder.AppIcon"
    '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/reference:System.Web.Extensions.dll'
)

& $compiler @compilerOptions @sources
if ($LASTEXITCODE -ne 0) { throw 'Click Recorder build failed.' }
Write-Output $outputPath

if ($Package) {
    $version = [System.Reflection.AssemblyName]::GetAssemblyName($outputPath).Version.ToString(3)
    $packageName = "MAJ Auto Clicker $version.zip"
    $packagePath = Join-Path $PSScriptRoot $packageName
    $quickStartPath = Join-Path $PSScriptRoot 'Quick Start.txt'
    $licensePath = Join-Path $PSScriptRoot 'LICENSE.txt'
    $brandingPath = Join-Path $PSScriptRoot 'BRANDING.txt'
    Compress-Archive -LiteralPath @($outputPath, $quickStartPath, $licensePath, $brandingPath) -DestinationPath $packagePath -Force
    $hash = (Get-FileHash -LiteralPath $packagePath -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $packageName" | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'SHA256SUMS.txt') -Encoding ASCII
    Write-Output $packagePath
}
