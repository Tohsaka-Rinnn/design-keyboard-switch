$ErrorActionPreference = 'Stop'

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The Windows x64 .NET Framework C# compiler was not found.'
}

$outputDirectory = Join-Path $PSScriptRoot 'build'
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null

$executable = Join-Path $outputDirectory 'DesignKeyboardSwitch.exe'
$icon = Join-Path $PSScriptRoot 'DesignKeyboardSwitch.ico'
$sources = 'DesignKeyboardSwitch.cs', 'InputMethods.cs', 'SettingsWindow.cs', 'StartupRegistration.cs', 'TextServices.cs' |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$options = '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/warnaserror+',
    '/codepage:65001', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Xml.Linq.dll'

& $compiler @options "/win32icon:$icon" "/out:$executable" @sources
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE."
}
Write-Output $executable
