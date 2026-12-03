param(
    [string]$PresentMonVersion = "2.6.0",
    [string]$VcpkgBaseline = "120deac3062162151622ca4860575a33844ba10b",
    [string]$PresentMonSourceDir = "",
    [string]$VcpkgRoot = "",
    [string]$Configuration = "Release",
    [switch]$Force
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path $PSScriptRoot -Parent
$cacheRoot = Join-Path $repoRoot "native\.cache"
$sourceCache = Join-Path $cacheRoot "PresentMon-$PresentMonVersion"
$vcpkgCache = Join-Path $cacheRoot "vcpkg-$($VcpkgBaseline.Substring(0, 8))"

New-Item -ItemType Directory -Force -Path $cacheRoot | Out-Null

function Find-MSBuild {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $path = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
        if ($path) { return $path }
    }

    $candidates = @(
        "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe",
        "C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe",
        "C:\Program Files\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\MSBuild.exe",
        "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe"
    )

    foreach ($candidate in $candidates) {
        if (Test-Path $candidate) { return $candidate }
    }

    throw "MSBuild with the C++ toolchain was not found. Install Visual Studio 2022 with Desktop development with C++."
}

function Get-PresentMonSource {
    if ($PresentMonSourceDir) {
        if (-not (Test-Path (Join-Path $PresentMonSourceDir "PresentData\PresentMonTraceSession.hpp"))) {
            throw "PresentMonSourceDir does not look like a PresentMon checkout: $PresentMonSourceDir"
        }
        return $PresentMonSourceDir
    }

    $marker = Join-Path $sourceCache "PresentData\PresentMonTraceSession.hpp"
    if ((Test-Path $marker) -and -not $Force) {
        return $sourceCache
    }

    if (Test-Path $sourceCache) {
        Remove-Item $sourceCache -Recurse -Force
    }

    $zip = Join-Path $cacheRoot "PresentMon-$PresentMonVersion.zip"
    if (-not (Test-Path $zip) -or $Force) {
        $url = "https://github.com/GameTechDev/PresentMon/archive/refs/tags/v$PresentMonVersion.zip"
        Write-Host "Downloading $url"
        Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing
    }

    $extract = Join-Path $cacheRoot "source-extract-$PresentMonVersion"
    if (Test-Path $extract) { Remove-Item $extract -Recurse -Force }
    Expand-Archive -Path $zip -DestinationPath $extract

    $root = Get-ChildItem $extract -Directory | Select-Object -First 1
    if (-not $root) { throw "The PresentMon source archive did not contain a root directory." }

    Move-Item $root.FullName $sourceCache
    Remove-Item $extract -Recurse -Force -ErrorAction SilentlyContinue

    return $sourceCache
}

function Get-VcpkgRoot {
    if ($VcpkgRoot) {
        if (-not (Test-Path (Join-Path $VcpkgRoot "vcpkg.exe"))) {
            throw "VcpkgRoot does not contain vcpkg.exe: $VcpkgRoot"
        }
        return $VcpkgRoot
    }

    $exe = Join-Path $vcpkgCache "vcpkg.exe"
    if ((Test-Path $exe) -and -not $Force) {
        return $vcpkgCache
    }

    if (Test-Path $vcpkgCache) {
        Remove-Item $vcpkgCache -Recurse -Force
    }

    New-Item -ItemType Directory -Force -Path $vcpkgCache | Out-Null
    Push-Location $vcpkgCache
    try {
        git init -q | Out-Host
        git remote add origin https://github.com/microsoft/vcpkg.git | Out-Host
        git fetch --depth 1 origin $VcpkgBaseline 2>&1 | Out-Host
        git checkout -q FETCH_HEAD | Out-Host
        & .\bootstrap-vcpkg.bat -disableMetrics 2>&1 | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "vcpkg bootstrap failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }

    return $vcpkgCache
}

$sourceDir = Get-PresentMonSource
$vcpkgDir = Get-VcpkgRoot
$msbuild = Find-MSBuild

function Install-VcpkgDependencies {
    param(
        [string]$ManifestRoot,
        [string]$InstallRoot
    )

    $manifest = Join-Path $ManifestRoot "vcpkg.json"
    if (-not (Test-Path $manifest)) {
        return
    }

    Write-Host "Installing vcpkg dependencies for $ManifestRoot"
    Push-Location $ManifestRoot
    try {
        & (Join-Path $vcpkgDir "vcpkg.exe") install `
            --triplet x64-windows-static `
            --x-install-root="$InstallRoot" `
            --disable-metrics
        if ($LASTEXITCODE -ne 0) {
            throw "vcpkg install failed for $ManifestRoot with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }
}

Install-VcpkgDependencies $sourceDir (Join-Path $sourceDir "vcpkg_installed")
Install-VcpkgDependencies (Join-Path $sourceDir "IntelPresentMon\CommonUtilities") (Join-Path $sourceDir "IntelPresentMon\CommonUtilities\vcpkg_installed")

Write-Host "PresentMon source: $sourceDir"
Write-Host "vcpkg: $vcpkgDir"
Write-Host "MSBuild: $msbuild"

# The PresentMon projects resolve boost/cereal/concurrentqueue/CLI11 through
# vcpkg_installed. Put those trees on the compiler/linker search path as well,
# because the child projects can reset their vcpkg include properties.
$vcpkgIncludes = @(
    (Join-Path $sourceDir "vcpkg_installed\x64-windows-static\include"),
    (Join-Path $sourceDir "IntelPresentMon\CommonUtilities\vcpkg_installed\x64-windows-static\include")
) | Where-Object { Test-Path $_ }

$vcpkgLibs = @(
    (Join-Path $sourceDir "vcpkg_installed\x64-windows-static\lib"),
    (Join-Path $sourceDir "IntelPresentMon\CommonUtilities\vcpkg_installed\x64-windows-static\lib")
) | Where-Object { Test-Path $_ }

if ($vcpkgIncludes.Count -gt 0) {
    $env:INCLUDE = (($vcpkgIncludes -join ';') + ';' + $env:INCLUDE).TrimEnd(';')
}

if ($vcpkgLibs.Count -gt 0) {
    $env:LIB = (($vcpkgLibs -join ';') + ';' + $env:LIB).TrimEnd(';')
}

& $msbuild (Join-Path $repoRoot "native\PresentMonData\PresentMonData.vcxproj") `
    /p:Configuration=$Configuration `
    /p:Platform=x64 `
    /p:PresentMonSourceDir="$sourceDir" `
    /p:SolutionDir="$sourceDir\" `
    /p:VcpkgRoot="$vcpkgDir\" `
    /m /v:m

if ($LASTEXITCODE -ne 0) {
    throw "Native PresentData build failed with exit code $LASTEXITCODE."
}

$dll = Join-Path $repoRoot "native\bin\$Configuration\infopanel-presentmon.dll"
if (-not (Test-Path $dll)) {
    throw "Native build completed but $dll was not produced."
}

$license = Join-Path $sourceDir "LICENSE.txt"
if (Test-Path $license) {
    Copy-Item $license (Join-Path $repoRoot "native\bin\$Configuration\PresentMon-LICENSE.txt") -Force
}

Write-Host "Native PresentData provider built: $dll"
