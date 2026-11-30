[CmdletBinding()]
param(
    [string]$Compiler,
    [string]$ExportDir
)

$ErrorActionPreference = 'Stop'
$repo = $PSScriptRoot
$project = [xml](Get-Content -LiteralPath (Join-Path $repo 'GoPrevis.csproj') -Raw)
$version = [string]$project.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Unexpected application version '$version'." }
if (!$ExportDir) { $ExportDir = Join-Path $repo "build\GoPrevis-$version-Windows" }
$export = (Resolve-Path -LiteralPath $ExportDir).Path
$required = @(
    'GoPrevis.exe', 'GoPrevis.pck', 'assets\goprevis.ico', 'GoPrevis-User-Guide-EN.pdf',
    'data_GoPrevis_windows_x86_64\GoPrevis.dll', 'data_GoPrevis_windows_x86_64\hostfxr.dll',
    'data_GoPrevis_windows_x86_64\coreclr.dll', 'tools\ffmpeg\ffmpeg.exe', 'tools\mcp\GoPrevis.Mcp.exe',
    'docs\ANIMATION-EDITOR.md', 'docs\MCP.md', 'docs\SCENE-ARCHIVE.md', 'docs\WINDOWS-INSTALLATION.md',
    'examples\city-street-15s.goprevis', 'LICENSES\GODOT-LICENSE.txt',
    'tools\blender\goprevis_to_blend.py', 'docs\ANIMATED-3D-EXPORT.md'
)
foreach ($name in $required) {
    if (!(Test-Path -LiteralPath (Join-Path $export $name) -PathType Leaf)) {
        throw "Windows export is incomplete. Missing $name in $export. Run build.ps1 first."
    }
}
foreach ($name in @('GoPrevis.exe', 'data_GoPrevis_windows_x86_64\GoPrevis.dll', 'tools\mcp\GoPrevis.Mcp.exe')) {
    $metadata = (Get-Item -LiteralPath (Join-Path $export $name)).VersionInfo
    $built = '{0}.{1}.{2}' -f $metadata.FileMajorPart, $metadata.FileMinorPart, $metadata.FileBuildPart
    if ($built -ne $version) { throw "$name is $built but the project is $version. Rebuild the Windows export." }
}
if (!$Compiler) {
    $candidates = @(
        (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source),
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
    )
    $Compiler = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
    if (!$Compiler) { throw 'Install Inno Setup 6.3 or newer, or pass -Compiler with the path to ISCC.exe.' }
}
$compilerPath = (Resolve-Path -LiteralPath $Compiler).Path
$build = Join-Path $repo 'build'
New-Item -ItemType Directory -Path $build -Force | Out-Null
$definition = Join-Path $repo 'tools\installer\GoPrevis.iss'
& $compilerPath '/Qp' "/DAppVersion=$version" "/DExportDir=$export" "/O$build" $definition
if ($LASTEXITCODE -ne 0) { throw "Inno Setup returned $LASTEXITCODE." }
$setup = Get-Item -LiteralPath (Join-Path $build "GoPrevis-$version-Windows-x64-Setup.exe")
$digest = (Get-FileHash -LiteralPath $setup.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($setup.FullName + '.sha256', "$digest  " + $setup.Name + [Environment]::NewLine)
Write-Output ('Built ' + $setup.FullName)
Write-Output ('SHA-256 ' + $digest)
