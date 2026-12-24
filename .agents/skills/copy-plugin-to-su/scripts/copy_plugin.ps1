param(
    [string]$SourceDir = (Join-Path (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path 'plugin'),
    [string]$TargetDir = 'C:\Users\dmitry\AppData\Roaming\SketchUp\SketchUp 2023\SketchUp\Plugins'
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $SourceDir -PathType Container)) {
    throw "Source plugin directory not found: $SourceDir"
}

if (-not (Test-Path -LiteralPath $TargetDir -PathType Container)) {
    New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null
}

$items = Get-ChildItem -LiteralPath $SourceDir -Force
if (-not $items) {
    throw "Source plugin directory is empty: $SourceDir"
}

foreach ($item in $items) {
    $destPath = Join-Path $TargetDir $item.Name

    if ($item.PSIsContainer) {
        if (Test-Path -LiteralPath $destPath) {
            Remove-Item -LiteralPath $destPath -Recurse -Force
        }
        Copy-Item -LiteralPath $item.FullName -Destination $destPath -Recurse -Force
    }
    else {
        Copy-Item -LiteralPath $item.FullName -Destination $destPath -Force
    }
}

$sourceFiles = @(Get-ChildItem -LiteralPath $SourceDir -File -Recurse -Force)
$copiedCount = 0
foreach ($item in $items) {
    $destPath = Join-Path $TargetDir $item.Name
    if ($item.PSIsContainer) {
        $copiedCount += @(Get-ChildItem -LiteralPath $destPath -File -Recurse -Force).Count
    }
    elseif (Test-Path -LiteralPath $destPath -PathType Leaf) {
        $copiedCount += 1
    }
}

Write-Output "Copied plugin from: $SourceDir"
Write-Output "                to: $TargetDir"
Write-Output "Source files: $($sourceFiles.Count) | Destination files: $copiedCount"

if ($copiedCount -ne $sourceFiles.Count) {
    throw "File count mismatch after copy (expected $($sourceFiles.Count), got $copiedCount)."
}
