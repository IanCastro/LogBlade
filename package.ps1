param(
    [Parameter(Position = 0)]
    [string]$Path,

    [string]$Version = '0.1.0-beta.4',

    [switch]$RequireNativeAot
)

$ErrorActionPreference = 'Stop'

function Clear-OutputDirectoryPreservingLocal {
    param([Parameter(Mandatory = $true)][string]$Path)

    New-Item -ItemType Directory -Force -Path $Path | Out-Null
    Get-ChildItem -LiteralPath $Path -Force |
        Where-Object { $_.Name -ne '.local' } |
        ForEach-Object {
            Remove-Item -LiteralPath ("\\?\" + $_.FullName) -Recurse -Force
        }
}

$semanticVersionPattern = '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$'
if ($Version -notmatch $semanticVersionPattern) {
    throw "Version must be a valid semantic version without a leading v: $Version"
}

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$local = Join-Path $root '.local'
$dotnetHome = Join-Path $local 'dotnet-home'
$dotnetTools = Join-Path $dotnetHome '.dotnet\tools'
$appData = Join-Path $local 'appdata'
$nugetPackages = Join-Path $local 'nuget-packages'
$nugetHttpCache = Join-Path $local 'nuget-http-cache'
$processTemp = Join-Path $local 'temp'
$src = Join-Path $root 'src'
$artifacts = Join-Path $root 'artifacts'
$publish = Join-Path $artifacts 'publish'
$aotPublish = Join-Path $artifacts 'publish-aot'
$project = Join-Path $src 'LogBlade.Front\LogBlade.Front.csproj'
$resolvedLogPath = $null

if (-not [string]::IsNullOrWhiteSpace($Path)) {
    $resolvedLogPath = (Resolve-Path -LiteralPath $Path -ErrorAction Stop).Path
}

New-Item -ItemType Directory -Force -Path $artifacts, $publish, $aotPublish, $dotnetHome, $dotnetTools, $appData, $nugetPackages, $nugetHttpCache, $processTemp | Out-Null

$env:DOTNET_CLI_HOME = $dotnetHome
$env:APPDATA = $appData
$env:NUGET_PACKAGES = $nugetPackages
$env:NUGET_HTTP_CACHE_PATH = $nugetHttpCache
$env:TEMP = $processTemp
$env:TMP = $processTemp

# The Visual Studio scripts that locate the linker call vswhere.exe through the PATH.
$visualStudioInstaller = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if (($env:PATH -split ';') -notcontains $visualStudioInstaller) {
    $env:PATH += ";$visualStudioInstaller"
}

Remove-Item -Recurse -Force $aotPublish -ErrorAction SilentlyContinue
Clear-OutputDirectoryPreservingLocal -Path $publish
New-Item -ItemType Directory -Force -Path $aotPublish | Out-Null

$nativeAotSucceeded = $false
& dotnet publish $project -c Release -r win-x64 -o $aotPublish --nologo -p:RestoreIgnoreFailedSources=true -p:PublishAot=true -p:SelfContained=true -p:Version=$Version -p:InformationalVersion=$Version -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -eq 0) {
    $nativeAotSucceeded = $true
    Clear-OutputDirectoryPreservingLocal -Path $publish
    Move-Item -Force -Path (Join-Path $aotPublish '*') -Destination $publish
    Remove-Item -Recurse -Force $aotPublish -ErrorAction SilentlyContinue
}

if (-not $nativeAotSucceeded) {
    & (Join-Path $root 'setup.ps1') -Check
    if ($RequireNativeAot) {
        throw 'NativeAOT publish failed and -RequireNativeAot was specified.'
    }

    Write-Warning 'NativeAOT publish failed or was unavailable; falling back to a self-contained direct-Win32 publish, which is about ten times larger.'
    Clear-OutputDirectoryPreservingLocal -Path $publish
    & dotnet publish $project -c Release -r win-x64 -o $publish --nologo -p:RestoreIgnoreFailedSources=true -p:PublishAot=false -p:SelfContained=true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:UseAppHost=true -p:Version=$Version -p:InformationalVersion=$Version -p:DebugType=None -p:DebugSymbols=false
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish fallback failed with exit code $LASTEXITCODE"
    }
}

$publishExe = Join-Path $publish 'LogBlade.exe'
if (Test-Path $publishExe) {
    $unexpectedFiles = @(Get-ChildItem -LiteralPath $publish -File | Where-Object { $_.Name -ne 'LogBlade.exe' -and $_.Extension -ne '.pdb' })
    if ($unexpectedFiles.Count -gt 0) {
        throw 'Publish did not produce a single-file application. Unexpected files: ' + (($unexpectedFiles | ForEach-Object Name) -join ', ')
    }

    Get-ChildItem -LiteralPath $publish -File -Filter '*.pdb' | Remove-Item -Force
    Write-Host "Packaged to $publish"
    if ($resolvedLogPath) {
        Start-Process -FilePath $publishExe -WorkingDirectory $root -ArgumentList @($resolvedLogPath) | Out-Null
    }
} else {
    throw "No runnable distribution artifact was produced in $publish"
}
