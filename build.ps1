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

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$local = Join-Path $root '.local'
$dotnetHome = Join-Path $local 'dotnet-home'
$dotnetTools = Join-Path $dotnetHome '.dotnet\tools'
$appData = Join-Path $local 'appdata'
$nugetPackages = Join-Path $local 'nuget-packages'
$nugetHttpCache = Join-Path $local 'nuget-http-cache'
$src = Join-Path $root 'src'
$artifacts = Join-Path $root 'artifacts'
$build = Join-Path $artifacts 'build'
$project = Join-Path $src 'LogBlade.Front\LogBlade.Front.csproj'

New-Item -ItemType Directory -Force -Path $artifacts, $build, $dotnetHome, $dotnetTools, $appData, $nugetPackages, $nugetHttpCache | Out-Null

$env:DOTNET_CLI_HOME = $dotnetHome
$env:APPDATA = $appData
$env:NUGET_PACKAGES = $nugetPackages
$env:NUGET_HTTP_CACHE_PATH = $nugetHttpCache

Clear-OutputDirectoryPreservingLocal -Path $build

& dotnet build $project -c Release -o $build --nologo -p:RestoreIgnoreFailedSources=true -p:UseAppHost=true
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE"
}

if (Test-Path (Join-Path $build 'LogBlade.exe')) {
    Write-Host "Built to $build"
} else {
    throw "No runnable artifact was produced in $build"
}
