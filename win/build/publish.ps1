# Builds the portable Windows zip. No installer, no code-signing certificate required.
#
#   pwsh win/build/publish.ps1                      # win-x64, version from win/version.props
#   pwsh win/build/publish.ps1 -Runtime win-arm64
#
param(
    [string]$Runtime = "win-x64",
    [string]$OutputDirectory = ""
)

$ErrorActionPreference = "Stop"
$winRoot = Split-Path -Parent $PSScriptRoot

[xml]$versionProps = Get-Content (Join-Path $winRoot "version.props")
$version = $versionProps.Project.PropertyGroup.WinVersion
if (-not $version) { throw "win/version.props has no WinVersion." }

if (-not $OutputDirectory) { $OutputDirectory = Join-Path $winRoot "artifacts" }
$publish = Join-Path $OutputDirectory "publish-$Runtime"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
New-Item -ItemType Directory -Path $publish -Force | Out-Null

$project = Join-Path $winRoot "src/LabArchive.App/LabArchive.App.csproj"
$platform = if ($Runtime -eq "win-arm64") { "ARM64" } else { "x64" }

# Visual Studio MSBuild is preferred because that is what CI packages with; `dotnet publish`
# produces the same portable output when MSBuild is missing or cannot resolve the .NET SDK.
function Find-VsMSBuild {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    if (-not (Test-Path $vswhere)) { return $null }
    $found = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild `
        -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
    if ($found -and (Test-Path $found)) { return $found }
    return $null
}

# `dotnet` on PATH may be a runtime-only install that has no SDK, so pick an install that reports one.
function Resolve-DotNet {
    $candidates = @()
    if ($env:DOTNET_ROOT) { $candidates += (Join-Path $env:DOTNET_ROOT "dotnet.exe") }
    $onPath = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($onPath) { $candidates += $onPath.Source }
    $candidates += (Join-Path $env:USERPROFILE ".dotnet\dotnet.exe")
    foreach ($candidate in $candidates) {
        if (-not (Test-Path $candidate)) { continue }
        $sdks = & $candidate --list-sdks 2>$null
        if ($LASTEXITCODE -eq 0 -and $sdks) { return $candidate }
    }
    return $null
}

# win/global.json pins .NET 8 for the restore that runs inside MSBuild as well.
Push-Location $winRoot
try {
    $msbuild = Find-VsMSBuild
    $published = $false
    if ($msbuild) {
        Write-Output "Using MSBuild: $msbuild"
        & $msbuild $project `
            /restore `
            /t:Publish `
            /p:Configuration=Release `
            /p:Platform=$platform `
            /p:RuntimeIdentifier=$Runtime `
            /p:SelfContained=true `
            /p:WindowsPackageType=None `
            /p:WindowsAppSDKSelfContained=true `
            /p:WinVersion=$version `
            "/p:PublishDir=$publish\"
        $published = ($LASTEXITCODE -eq 0)
        if (-not $published) { Write-Output "MSBuild publish failed; falling back to dotnet publish." }
    }
    if (-not $published) {
        $dotnet = Resolve-DotNet
        if (-not $dotnet) { throw "No usable MSBuild and no .NET SDK found." }
        Write-Output "Using dotnet publish: $dotnet"
        & $dotnet publish $project `
            -c Release `
            -r $Runtime `
            -p:Platform=$platform `
            --self-contained true `
            -p:WindowsPackageType=None `
            -p:WindowsAppSDKSelfContained=true `
            -p:WinVersion=$version `
            -o $publish
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }
    }
}
finally {
    Pop-Location
}

# The release notes section is part of the artifact contract: the in-app updater reads it.
$notes = Join-Path $winRoot "RELEASENOTES.md"
if (-not (Select-String -Path $notes -Pattern "^# $([regex]::Escape($version))\s*$" -Quiet)) {
    throw "win/RELEASENOTES.md has no section for $version."
}
Copy-Item $notes (Join-Path $publish "RELEASENOTES.md")

$arch = if ($Runtime -eq "win-arm64") { "arm64" } else { "x64" }
$zip = Join-Path $OutputDirectory "LabArchive-win-$version-$arch.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $publish "*") -DestinationPath $zip -CompressionLevel Optimal

$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Output "Built $zip"
Write-Output "SHA256 $hash"
