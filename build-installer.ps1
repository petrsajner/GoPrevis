[CmdletBinding()]
param(
    [string]$Compiler,
    [string]$ExportDir,
    [string]$PythonRuntimeDir,
    [switch]$RuntimeOnly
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
if ($RuntimeOnly) { $required = @('assets\goprevis.ico') }
foreach ($name in $required) {
    if (!(Test-Path -LiteralPath (Join-Path $export $name) -PathType Leaf)) {
        throw "Windows export is incomplete. Missing $name in $export. Run build.ps1 first."
    }
}
if (!$RuntimeOnly) { foreach ($name in @('GoPrevis.exe', 'data_GoPrevis_windows_x86_64\GoPrevis.dll', 'tools\mcp\GoPrevis.Mcp.exe')) {
    $metadata = (Get-Item -LiteralPath (Join-Path $export $name)).VersionInfo
    $built = '{0}.{1}.{2}' -f $metadata.FileMajorPart, $metadata.FileMinorPart, $metadata.FileBuildPart
    if ($built -ne $version) { throw "$name is $built but the project is $version. Rebuild the Windows export." }
} }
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
$runtimeBuilder = Join-Path $repo 'tools\python-runtime\build_runtime.py'
if (!$PythonRuntimeDir) { $PythonRuntimeDir = Join-Path $build 'python-runtime-windows-x64' }
$builderArgs = @($runtimeBuilder, '--output', $PythonRuntimeDir)
$hostPython = Get-Command python.exe -ErrorAction SilentlyContinue | Select-Object -First 1
if (!$hostPython) { $hostPython = Get-Command py.exe -ErrorAction Stop; $builderArgs = @('-3') + $builderArgs }
& $hostPython.Source @builderArgs
if ($LASTEXITCODE -ne 0) { throw 'Could not prepare the private Python runtime.' }
$runtime = (Resolve-Path -LiteralPath $PythonRuntimeDir).Path
$manifestPath = Join-Path $runtime 'runtime.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
foreach ($component in @($manifest.python, $manifest.numpy, $manifest.pillow)) {
    if ($component -notmatch '^\d+\.\d+\.\d+$') { throw "Invalid private runtime version '$component'." }
}
$label = "Python $($manifest.python), NumPy $($manifest.numpy), Pillow $($manifest.pillow)"
$runtimeDefines = @("/DAppVersion=$version", "/DRuntimeLabel=$label",
    "/DManifestHash=$((Get-FileHash -LiteralPath $manifestPath).Hash)",
    "/DCheckHash=$((Get-FileHash -LiteralPath (Join-Path $runtime 'check_runtime.py')).Hash)")
$runtimeSetupDir = Join-Path $export 'tools\runtime-setup'
New-Item -ItemType Directory -Force -Path $runtimeSetupDir | Out-Null
& $compilerPath '/Qp' @runtimeDefines "/DPythonRuntimeDir=$runtime" "/DGoPrevisIcon=$(Join-Path $export 'assets\goprevis.ico')" "/O$runtimeSetupDir" (Join-Path $repo 'tools\installer\PythonRuntime.iss')
if ($LASTEXITCODE -ne 0) { throw "Inno Setup could not build the offline Python component (exit $LASTEXITCODE)." }
if ($RuntimeOnly) { Write-Output "Built $runtimeSetupDir\GoPrevis-Python-Setup.exe"; return }
$definition = Join-Path $repo 'tools\installer\GoPrevis.iss'
& $compilerPath '/Qp' @runtimeDefines "/DExportDir=$export" "/O$build" $definition
if ($LASTEXITCODE -ne 0) { throw "Inno Setup returned $LASTEXITCODE." }
$setup = Get-Item -LiteralPath (Join-Path $build "GoPrevis-$version-Windows-x64-Setup.exe")
$digest = (Get-FileHash -LiteralPath $setup.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($setup.FullName + '.sha256', "$digest  " + $setup.Name + [Environment]::NewLine)
Write-Output ('Built ' + $setup.FullName)
Write-Output ('SHA-256 ' + $digest)
