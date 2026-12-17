$ErrorActionPreference = 'Stop'

$projectRoot = $PSScriptRoot
$sourceDirectory = Join-Path $projectRoot 'blender'
$buildDirectory = Join-Path $projectRoot 'build'
$modelName = 'jiggo-companion.model'
$modelPath = Join-Path $sourceDirectory $modelName
$frameworkDirectory = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $frameworkDirectory 'csc.exe'

if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'Zum Bauen wird der C#-Compiler von .NET Framework 4.8 für Windows benötigt.'
}
if (-not (Test-Path -LiteralPath $modelPath -PathType Leaf)) {
    throw "Das Desktop-Modell fehlt unter $modelPath."
}

$assemblyPaths = @(
    'WPF\WindowsBase.dll'
    'WPF\PresentationCore.dll'
    'WPF\PresentationFramework.dll'
    'System.Xaml.dll'
    'System.Web.dll'
    'System.Web.Extensions.dll'
    'System.Net.Http.dll'
    'System.Security.dll'
    'System.Windows.Forms.dll'
    'System.Drawing.dll'
)
$references = @($assemblyPaths | ForEach-Object {
    $assemblyPath = Join-Path $frameworkDirectory $_
    if (-not (Test-Path -LiteralPath $assemblyPath -PathType Leaf)) {
        throw "Die benötigte .NET-Datei $assemblyPath fehlt."
    }
    "/r:$assemblyPath"
})
$sources = @(
    'JiggoDesktop.cs'
    'JiggoMotion.cs'
    'JiggoRig.cs'
    'JiggoChatWindow.cs'
    'JiggoScreenCapture.cs'
    'JiggoSignIn.cs'
    'JiggoResponses.cs'
) | ForEach-Object { Join-Path $sourceDirectory $_ }

New-Item -Path $buildDirectory -ItemType Directory -Force | Out-Null
$applicationPath = Join-Path $buildDirectory 'Jiggo.exe'
& $compiler /nologo /target:winexe "/out:$applicationPath" $references $sources
if ($LASTEXITCODE -ne 0) {
    throw "Der C#-Compiler wurde mit Fehlercode $LASTEXITCODE beendet."
}

$modelDirectory = Join-Path $buildDirectory 'blender'
New-Item -Path $modelDirectory -ItemType Directory -Force | Out-Null
Copy-Item -LiteralPath $modelPath -Destination (Join-Path $modelDirectory $modelName) -Force
Write-Output "Jiggo wurde gebaut. Starte $applicationPath."
