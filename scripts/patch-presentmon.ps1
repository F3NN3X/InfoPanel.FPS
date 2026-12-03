param(
    [Parameter(Mandatory = $true)]
    [string]$SourceDir
)

$ErrorActionPreference = "Stop"
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Read-Text([string]$path) {
    if (-not (Test-Path $path)) {
        throw "PresentMon patch target not found: $path"
    }
    return [System.IO.File]::ReadAllText($path)
}

function Write-Text([string]$path, [string]$text) {
    [System.IO.File]::WriteAllText($path, $text, $utf8)
}

function Add-FrameTypeValues([string]$path) {
    $text = Read-Text $path
    if ($text -match "NVIDIA_DLSS") {
        return
    }

    $pattern = '(?m)^(\s*AMD_AFMF = 100,)\s*$'
    if ($text -notmatch $pattern) {
        throw "Could not find AMD_AFMF in $path"
    }

    $replacement = "`$1`r`n    AMD_FSR_FG = 101,`r`n    NVIDIA_DLSS = 150,"
    Write-Text $path ([regex]::Replace($text, $pattern, $replacement))
}

Add-FrameTypeValues (Join-Path $SourceDir "PresentData\ETW\Intel_PresentMon.h")
Add-FrameTypeValues (Join-Path $SourceDir "PresentData\PresentEventEnums.hpp")

$consumerPath = Join-Path $SourceDir "PresentData\PresentMonTraceConsumer.cpp"
$consumer = Read-Text $consumerPath

if ($consumer -notmatch "FrameType::NVIDIA_DLSS") {
    $pattern = '(case Intel_PresentMon::FrameType::AMD_AFMF:\s*return FrameType::AMD_AFMF;)(\s*\})'
    if ($consumer -notmatch $pattern) {
        throw "Could not find ConvertPMPFrameTypeToFrameType in $consumerPath"
    }
    $replacement = "`$1`r`n    case Intel_PresentMon::FrameType::AMD_FSR_FG:  return FrameType::AMD_FSR_FG;`r`n    case Intel_PresentMon::FrameType::NVIDIA_DLSS: return FrameType::NVIDIA_DLSS;`$2"
    $consumer = [regex]::Replace($consumer, $pattern, $replacement)
}

if ($consumer -notmatch "HasDisplayedFrameType\(p, FrameType::NVIDIA_DLSS\)") {
    $pattern = '(HasDisplayedFrameType\(p, FrameType::AMD_AFMF\);)'
    if ($consumer -notmatch $pattern) {
        throw "Could not find ShouldAppendApplicationAfterGeneratedDisplay in $consumerPath"
    }
    $replacement = "`$1`r`n        HasDisplayedFrameType(p, FrameType::AMD_FSR_FG) ||`r`n        HasDisplayedFrameType(p, FrameType::NVIDIA_DLSS);"
    $consumer = [regex]::Replace($consumer, $pattern, $replacement)
}

if ($consumer -notmatch "frameType\.first != FrameType::NVIDIA_DLSS") {
    $pattern = '(return \(\(frameType\.first != FrameType::Intel_XEFG\) && \(frameType\.first != FrameType::AMD_AFMF\)\);)'
    if ($consumer -notmatch $pattern) {
        throw "Could not find IsApplicationPresent in $consumerPath"
    }
    $replacement = "return ((frameType.first != FrameType::Intel_XEFG) &&`r`n            (frameType.first != FrameType::AMD_AFMF) &&`r`n            (frameType.first != FrameType::AMD_FSR_FG) &&`r`n            (frameType.first != FrameType::NVIDIA_DLSS));"
    $consumer = [regex]::Replace($consumer, $pattern, $replacement)
}

if ($consumer -notmatch "p\.first == FrameType::NVIDIA_DLSS") {
    $pattern = 'return p\.first == FrameType::Intel_XEFG;'
    if ($consumer -notmatch $pattern) {
        throw "Could not find XeFG propagation filter in $consumerPath"
    }
    $replacement = "return p.first == FrameType::Intel_XEFG ||`r`n                                   p.first == FrameType::AMD_AFMF ||`r`n                                   p.first == FrameType::AMD_FSR_FG ||`r`n                                   p.first == FrameType::NVIDIA_DLSS;"
    $consumer = [regex]::Replace($consumer, $pattern, $replacement)
}

Write-Text $consumerPath $consumer

$sessionPath = Join-Path $SourceDir "PresentData\PresentMonTraceSession.cpp"
$session = Read-Text $sessionPath
if ($session -notmatch "Intel-PresentMon provider is optional") {
    $pattern = 'status = provider\.Enable\(sessionHandle, Intel_PresentMon::GUID\);\s*if \(status != ERROR_SUCCESS\) return status;'
    if ($session -notmatch $pattern) {
        throw "Could not find Intel_PresentMon provider enable in $sessionPath"
    }
    $replacement = "status = provider.Enable(sessionHandle, Intel_PresentMon::GUID);`r`n        if (status != ERROR_SUCCESS)`r`n        {`r`n            // The Intel-PresentMon provider is optional; keep the system providers enabled.`r`n            status = ERROR_SUCCESS;`r`n        }"
    $session = [regex]::Replace($session, $pattern, $replacement)
    Write-Text $sessionPath $session
}

Write-Host "PresentMon source patched for AMD FSR FG and NVIDIA DLSS frame types."
