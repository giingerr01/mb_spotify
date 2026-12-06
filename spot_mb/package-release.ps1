[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$')]
    [string]$Version,

    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$solutionPath = Join-Path $PSScriptRoot 'mb_Spotify-Plugin.sln'
$pluginPath = Join-Path $PSScriptRoot 'bin\Release\mb_Spotify-Plugin.dll'
$assemblyInfoPath = Join-Path $PSScriptRoot 'Properties\AssemblyInfo.cs'
$versionMatch = Select-String -Path $assemblyInfoPath -Pattern '^\[assembly: AssemblyFileVersion\("(?<version>\d+\.\d+\.\d+)"\)\]$'
if (-not $versionMatch -or $versionMatch.Matches[0].Groups['version'].Value -ne $Version) {
    throw "Package version $Version must match the AssemblyFileVersion in $assemblyInfoPath."
}

if (-not $SkipBuild) {
    $nuget = Get-Command nuget.exe -ErrorAction Stop
    $msbuild = Get-Command msbuild.exe -ErrorAction Stop

    & $nuget.Source restore $solutionPath -NonInteractive
    if ($LASTEXITCODE -ne 0) {
        throw "NuGet restore failed with exit code $LASTEXITCODE."
    }

    & $msbuild.Source $solutionPath /m /p:Configuration=Release '/p:Platform=Any CPU' /p:CopyPluginToMusicBee=false /v:minimal
    if ($LASTEXITCODE -ne 0) {
        throw "Release build failed with exit code $LASTEXITCODE."
    }
}
if (-not (Test-Path -LiteralPath $pluginPath -PathType Leaf)) {
    throw "Expected plugin output was not generated: $pluginPath"
}

$binaryVersion = [version][Diagnostics.FileVersionInfo]::GetVersionInfo($pluginPath).FileVersion
if ($binaryVersion.ToString(3) -ne $Version) {
    throw "Built plugin version $binaryVersion does not match package version $Version."
}

$assembly = [Reflection.Assembly]::LoadFile($pluginPath)
$requiredEmbeddedDependencies = @(
    'costura.costura.dll.compressed',
    'costura.embedio.dll.compressed',
    'costura.newtonsoft.json.dll.compressed',
    'costura.spotifyapi.web.dll.compressed',
    'costura.spotifyapi.web.auth.dll.compressed',
    'costura.swan.lite.dll.compressed',
    'costura.system.valuetuple.dll.compressed'
)
$embeddedResources = $assembly.GetManifestResourceNames()
foreach ($dependency in $requiredEmbeddedDependencies) {
    if ($embeddedResources -notcontains $dependency) {
        throw "Required embedded dependency is missing from the plugin: $dependency"
    }
}

$artifactDirectory = Join-Path $repositoryRoot 'artifacts'
$archivePath = Join-Path $artifactDirectory "mb_Spotify-Plugin-$Version.zip"
$stagingDirectory = Join-Path $env:TEMP ("mb-spotify-release-" + [guid]::NewGuid().ToString('N'))

New-Item -ItemType Directory -Path $artifactDirectory -Force | Out-Null
New-Item -ItemType Directory -Path $stagingDirectory | Out-Null

try {
    Copy-Item -LiteralPath $pluginPath -Destination $stagingDirectory
    foreach ($file in @('README.md', 'LICENCE', 'CHANGELOG.md')) {
        Copy-Item -LiteralPath (Join-Path $repositoryRoot $file) -Destination $stagingDirectory
    }

    Compress-Archive -Path (Join-Path $stagingDirectory '*') -DestinationPath $archivePath -Force

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead($archivePath)
    try {
        $expectedEntries = @('CHANGELOG.md', 'LICENCE', 'README.md', 'mb_Spotify-Plugin.dll') | Sort-Object
        $actualEntries = @($archive.Entries | ForEach-Object FullName | Sort-Object)
        if (($actualEntries -join "`n") -ne ($expectedEntries -join "`n")) {
            throw "Release ZIP has unexpected contents: $($actualEntries -join ', ')"
        }
    }
    finally {
        $archive.Dispose()
    }
}
finally {
    Remove-Item -LiteralPath $stagingDirectory -Recurse -Force
}

Write-Output "Release package created: $archivePath"
