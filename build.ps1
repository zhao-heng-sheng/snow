# Build script for the native SnowEffect app (no SDK required).
# Uses the C# compiler that ships with Windows (.NET Framework 4.x).
$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path $csc)) {
    throw 'C# compiler (csc.exe) not found in the .NET Framework directory.'
}

New-Item -ItemType Directory -Force $dist | Out-Null

$sources = @(Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName })
if ($sources.Count -eq 0) { throw 'No source files found under src\ .' }

# The executable is named in Chinese. Windows PowerShell reads .ps1 files as the system ANSI
# code page unless they carry a UTF-8 BOM, so a literal here would be mangled into garbage on
# a non-UTF-8 system. Spelling the name out as code points keeps the script pure ASCII and
# produces the same file name everywhere.
$baseName = (-join @([char]0x4E0B, [char]0x96EA, [char]0x7279, [char]0x6548))
$suffix = '-' + (-join @([char]0x666E, [char]0x901A, [char]0x6743, [char]0x9650))
$iconPath = Join-Path $root 'snow.ico'

# Two builds from the same sources:
#   * the default executable asks for administrator rights, so it can draw the snow on top
#     of windows that belong to elevated apps as well;
#   * the portable one runs as the logged-in user and needs no elevation at all.
$targets = @(
    @{ Exe = ($baseName + '.exe'); Manifest = 'app.admin.manifest' },
    @{ Exe = ($baseName + $suffix + '.exe'); Manifest = 'app.manifest' }
)

$sharpDx = @('SharpDX.dll', 'SharpDX.Mathematics.dll', 'SharpDX.DXGI.dll', 'SharpDX.Direct2D1.dll', 'SharpDX.Direct3D11.dll', 'SharpDX.DirectComposition.dll')

foreach ($target in $targets) {
    $exePath = Join-Path $dist $target.Exe
    $manifestPath = Join-Path $root $target.Manifest
    if (-not (Test-Path $manifestPath)) { throw ('Missing manifest: ' + $manifestPath) }

    $cscArgs = @(
        '/nologo',
        '/target:winexe',
        '/unsafe',
        '/optimize+',
        '/platform:x64',
        ('/out:' + $exePath),
        ('/win32icon:' + $iconPath),
        ('/win32manifest:' + $manifestPath),
        ('/resource:' + $iconPath + ',snow.ico'),
        '/r:System.dll',
        '/r:System.Drawing.dll'
    )
    foreach ($dll in $sharpDx) {
        $dllPath = Join-Path $root ('lib\' + $dll)
        if (-not (Test-Path $dllPath)) { throw ('Missing GPU dependency: ' + $dllPath) }
        $cscArgs += ('/r:' + $dllPath)
        # Embed the binding so the shipped .exe is genuinely self-contained; the runtime pulls
        # it out through AppDomain.AssemblyResolve (src\EmbeddedAssemblies.cs).
        $cscArgs += ('/resource:' + $dllPath + ',' + $dll)
    }
    $cscArgs += $sources

    & $csc @cscArgs
    if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE" }
}

# Ship the managed GPU bindings next to the executables.
foreach ($dll in $sharpDx) {
    Copy-Item (Join-Path $root ('lib\' + $dll)) (Join-Path $dist $dll) -Force
}

# Offline audio assets: five bundled CC-BY tracks plus the two original chimes.
$assetGroups = @('music', 'chimes')
foreach ($group in $assetGroups) {
    $sourceDir = Join-Path $root ('assets\' + $group)
    if (-not (Test-Path $sourceDir)) { throw ('Missing audio assets: ' + $sourceDir) }
    $destDir = Join-Path $dist $group
    New-Item -ItemType Directory -Force $destDir | Out-Null
    foreach ($asset in @(Get-ChildItem $sourceDir -File)) {
        Copy-Item $asset.FullName (Join-Path $destDir $asset.Name) -Force
    }
    foreach ($readme in @(Get-ChildItem $sourceDir -File -Filter '*.txt')) {
        Copy-Item $readme.FullName (Join-Path $destDir $readme.Name) -Force
    }
}

Write-Host ''
Write-Host ('Built into: ' + $dist)
Get-ChildItem $dist | Format-Table Name, Length, LastWriteTime -AutoSize
