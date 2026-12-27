param(
    # Only show what is missing. The exit code is 1 if a requirement is missing.
    [switch]$Check
)

$ErrorActionPreference = 'Stop'

# Older versions build LogBlade, but report the vulnerability GHSA-p3jp-9v83-76w9.
$recommendedRuntime = [version]'10.0.14'
$cppComponents = @(
    'Microsoft.VisualStudio.Component.VC.Tools.x86.x64',
    'Microsoft.VisualStudio.Component.Windows11SDK.26100'
)
$cppPackage = 'Microsoft.VisualStudio.2022.BuildTools'
$installerDirectory = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'

$project = Join-Path $PSScriptRoot 'src\LogBlade.Front\LogBlade.Front.csproj'
if ((Get-Content -LiteralPath $project -Raw) -notmatch '<TargetFramework>net(\d+)\.0</TargetFramework>') {
    throw "Cannot read the .NET version from $project"
}

$dotnetMajor = [int]$Matches[1]

function Find-Dotnet {
    # A terminal opened before the installation does not have dotnet in its PATH.
    @(Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue | ForEach-Object Source) +
        (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe') |
        Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}

function Get-DotnetRequirement {
    $requirement = [pscustomobject]@{ Kind = 'dotnet'; Name = ".NET $dotnetMajor SDK"; State = 'missing'; Detail = ''; Major = $dotnetMajor }
    $dotnet = Find-Dotnet
    if (-not $dotnet) {
        return $requirement
    }

    $newest = & $dotnet --list-sdks | ForEach-Object {
        if ($_ -match '^(\d+\.\d+\.\d+)(\S*) \[(.+)\]$') {
            [pscustomobject]@{ Version = [version]$Matches[1]; Name = $Matches[1] + $Matches[2]; Path = $Matches[3] }
        }
    } | Sort-Object Version | Select-Object -Last 1
    if (-not $newest -or $newest.Version.Major -lt $dotnetMajor) {
        return $requirement
    }

    # A newer SDK builds LogBlade, but the smoke tests do not run on a newer or preview runtime.
    if (-not (& $dotnet --list-runtimes | Where-Object { $_ -match "^Microsoft\.NETCore\.App $dotnetMajor\.\d+\.\d+ \[" })) {
        $requirement.Detail = "found SDK $($newest.Name), but not the .NET $dotnetMajor runtime"
        return $requirement
    }

    # dotnet uses the newest SDK, so that is the one to update.
    $requirement.Major = $newest.Version.Major
    $requirement.Name = ".NET $($newest.Version.Major) SDK"
    $requirement.State = 'ok'
    $requirement.Detail = $newest.Name

    # Each SDK lists the native compiler that it uses for each .NET version.
    $versions = Join-Path $newest.Path (Join-Path $newest.Name 'Microsoft.NETCoreSdk.BundledVersions.props')
    if (Test-Path -LiteralPath $versions) {
        $compiler = ([xml](Get-Content -LiteralPath $versions -Raw)).SelectSingleNode(
            "//*[local-name()='KnownILCompilerPack'][@TargetFramework='net$dotnetMajor.0']/@ILCompilerPackVersion")
        if ($compiler -and $compiler.Value -match '^\d+\.\d+\.\d+' -and [version]$Matches[0] -lt $recommendedRuntime) {
            $requirement.State = 'outdated'
            $requirement.Detail += ", an update fixes a known vulnerability"
        }
    }

    return $requirement
}

# Returns nothing when the build scripts can run dotnet, or when there is no dotnet to run.
function Get-PathRequirement {
    $dotnet = Find-Dotnet
    if (-not $dotnet -or (Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue)) {
        return
    }

    $directory = Split-Path $dotnet
    $newTerminalPath = 'Machine', 'User' | ForEach-Object { [Environment]::GetEnvironmentVariable('Path', $_) -split ';' }
    [pscustomobject]@{
        Kind = 'path'
        Name = 'dotnet in the PATH'
        State = 'missing'
        Detail = if (@($newTerminalPath | ForEach-Object { $_.TrimEnd('\') }) -contains $directory) {
            'open a new terminal'
        }
        else {
            "add $directory to the PATH and open a new terminal"
        }
    }
}

function Get-VisualStudio {
    param([string]$Component, [string]$Property)

    $vswhere = Join-Path $installerDirectory 'vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        # The native build uses the same search.
        $filter = if ($Component) { @('-requires', $Component) } else { @() }
        & $vswhere -latest -prerelease -products '*' @filter -property $Property | Select-Object -First 1
    }
}

# winget does not add components to a Visual Studio that is already installed.
function Get-ExtensibleVisualStudio {
    $path = Get-VisualStudio -Property installationPath
    if ($path -and [version](Get-VisualStudio -Property installationVersion) -ge [version]'17.0') {
        $path
    }
}

function Get-CppRequirement {
    $missing = @()
    $path = Get-VisualStudio -Component $cppComponents[0] -Property installationPath
    if (-not $path) {
        $missing += 'linker'
    }

    $kits = Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows Kits\Installed Roots' -ErrorAction SilentlyContinue
    if (-not $kits -or -not $kits.KitsRoot10 -or
        -not (Test-Path (Join-Path $kits.KitsRoot10 'Lib\10.*\um\x64\kernel32.lib'))) {
        $missing += 'Windows SDK'
    }

    [pscustomobject]@{
        Kind = 'cpp'
        Name = 'C++ build tools'
        State = if ($missing) { 'missing' } else { 'ok' }
        Detail = if ($missing) { $missing -join ' and ' } else { $path }
    }
}

function Show-Requirements {
    $requirements = @(Get-DotnetRequirement; Get-PathRequirement; Get-CppRequirement)
    foreach ($requirement in $requirements) {
        $detail = if ($requirement.Detail) { " ($($requirement.Detail))" }
        $color = @{ ok = 'Green'; outdated = 'Yellow'; missing = 'Red' }[$requirement.State]
        Write-Host ('  {0,-11}' -f "[$($requirement.State)]") -ForegroundColor $color -NoNewline
        Write-Host "$($requirement.Name)$detail"
    }

    return $requirements
}

function Install-WithWinget {
    param([string]$Id, [string[]]$Options = @())

    # Also updates a package that is already installed.
    & winget install --id $Id --exact --source winget @Options | Out-Host
    if ($LASTEXITCODE -ne 0) {
        Write-Warning ('winget returned 0x{0:X8} for {1}.' -f $LASTEXITCODE, $Id)
    }
}

function Install-CppTools {
    $options = @('--passive', '--norestart') + @($cppComponents | ForEach-Object { '--add', $_ })
    $existing = Get-ExtensibleVisualStudio
    if ($existing) {
        Write-Host "Adding the C++ build tools to $existing"
        $arguments = @('modify', '--installPath', "`"$existing`"") + $options
        $process = Start-Process -FilePath (Join-Path $installerDirectory 'setup.exe') -ArgumentList $arguments -Verb RunAs -Wait -PassThru
        if ($process.ExitCode -notin 0, 3010) {
            Write-Warning "The Visual Studio installer returned $($process.ExitCode)."
        }
    }
    else {
        Install-WithWinget -Id $cppPackage -Options '--override', "--wait $options"
    }
}

Write-Host 'Requirements to build LogBlade:'
$requirements = Show-Requirements
$pending = @($requirements | Where-Object { $_.State -ne 'ok' -and $_.Kind -ne 'path' })
$missing = @($requirements | Where-Object State -eq 'missing')
if ($Check) {
    if ($pending) {
        Write-Host 'Run .\setup.ps1 to install or update them.'
    }

    exit [int]($missing.Count -ne 0)
}

if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
    $manual = @($pending | Where-Object { $_.Kind -eq 'dotnet' -or -not (Get-ExtensibleVisualStudio) })
    $pending = @($pending | Where-Object { $_ -notin $manual })
    if ($manual) {
        Write-Host 'winget is not available. Install or update manually:'
        foreach ($requirement in $manual) {
            $link = @{
                dotnet = "https://dotnet.microsoft.com/download/dotnet/$($requirement.Major).0"
                cpp = 'https://aka.ms/nativeaot-prerequisites'
            }[$requirement.Kind]
            Write-Host "  $($requirement.Name): $link"
        }
    }
}

if (-not $pending) {
    exit [int]($missing.Count -ne 0)
}

Write-Host 'Windows asks for administrator permission.'
if ($pending.Kind -contains 'cpp') {
    Write-Host 'The C++ build tools are a download of several GB.'
}

if ((Read-Host "Install or update: $($pending.Name -join ', ')? [y/N]") -notmatch '^\s*y(es)?\s*$') {
    Write-Host 'Nothing was installed.'
    exit [int]($missing.Count -ne 0)
}

foreach ($requirement in $pending) {
    if ($requirement.Kind -eq 'dotnet') {
        Install-WithWinget -Id "Microsoft.DotNet.SDK.$($requirement.Major)"
    }
    else {
        Install-CppTools
    }
}

Write-Host ''
Write-Host 'Requirements after the installation:'
$missing = @(Show-Requirements | Where-Object State -eq 'missing')
if ($missing | Where-Object Kind -ne 'path') {
    Write-Host 'Something is still missing. Restart Windows if the installer asked for it, then run .\setup.ps1 again.'
}

exit [int]($missing.Count -ne 0)
