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

# The XAML resource task (MrtCore PriGen) lives in the Visual Studio MSBuild tree, not in the
# .NET SDK, so a plain `dotnet publish` cannot build a WinUI 3 app.
function Find-VsMSBuild {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    if (-not (Test-Path $vswhere)) { return $null }
    $found = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild `
        -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
    if ($found -and (Test-Path $found)) { return $found }
    return $null
}

# win/global.json pins .NET 8 for the restore that runs inside MSBuild as well.
Push-Location $winRoot
try {
    $msbuild = Find-VsMSBuild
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
        if ($LASTEXITCODE -ne 0) { throw "MSBuild publish failed." }
    }
    else {
        Write-Output "Using dotnet publish (no Visual Studio MSBuild found)."
        dotnet publish $project `
            -c Release `
            -r $Runtime `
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
