param(
    [string]$BaseUrl = "http://127.0.0.1:43126",
    [string]$ProjectName = "Ячеистый верстак 1185x735x850 (1 лист фанеры 1525x1525x15)",
    [int]$LengthMm = 1185,
    [int]$WidthMm = 735,
    [int]$HeightMm = 850,
    [int]$ThicknessMm = 15,
    [int]$BeamHeightMm = 140,
    [int]$StretcherHeightMm = 80,
    [int]$StretcherZMm = 150,
    [int]$LegWidthMm = 100,
    [int]$LongitudinalBeamCount = 3,
    [int]$TransverseBeamCount = 5,
    [int]$MiddleJointSegments = 6,
    [int]$SheetSizeMm = 1525,
    [int]$KerfMm = 5,
    [int]$SheetTrimMm = 10,
    [int]$BoltDiameterMm = 8,
    [bool]$ApplyCutouts = $true,
    [bool]$ApplyDrillings = $true,
    [switch]$AddBattenNotches,
    [int]$BattenWidthMm = 45,
    [int]$BattenDepthMm = 20,
    [string]$RootColor = "#D99B52",
    [string]$GridColor = "#D99B52",
    [string]$LegsColor = "#5B9BD5",
    [string]$StretchersColor = "#7A9E7E",
    [switch]$LoadToSketchup
)

$ErrorActionPreference = "Stop"

if ($LongitudinalBeamCount -lt 2) { throw "LongitudinalBeamCount must be at least 2." }
if ($TransverseBeamCount -lt 2)   { throw "TransverseBeamCount must be at least 2." }
if ($LegWidthMm -le $ThicknessMm * 3) { throw "LegWidthMm must be greater than 3 * ThicknessMm." }
if (($BeamHeightMm % 2) -ne 0)      { throw "BeamHeightMm ($BeamHeightMm) must be even for whole-mm half-lap joints." }
if (($StretcherHeightMm % 2) -ne 0) { throw "StretcherHeightMm ($StretcherHeightMm) must be even for whole-mm half-lap joints." }
if (($StretcherZMm % 2) -ne 0)      { throw "StretcherZMm ($StretcherZMm) must be even for whole-mm foot joints." }
if ($MiddleJointSegments -lt 2 -or ($MiddleJointSegments % 2) -ne 0) {
    throw "MiddleJointSegments must be an even integer >= 2 (e.g. 4, 6, 8)."
}

$MmPerInch = 25.4

function Assert-IntegerMm {
    param(
        [double]$Value,
        [string]$Label
    )
    if ([Math]::Abs($Value - [Math]::Round($Value)) -gt 1e-9) {
        throw "$Label must be a whole integer in mm (got $Value)."
    }
    return [int][Math]::Round($Value)
}

function Invoke-WebApi {
    param(
        [string]$Method,
        [string]$Path,
        [object]$Body = $null
    )
    $uri = "$BaseUrl$Path"
    $params = @{
        Method      = $Method
        Uri         = $uri
        ContentType = "application/json; charset=utf-8"
    }
    if ($null -ne $Body) {
        $json = $Body | ConvertTo-Json -Depth 12 -Compress
        $params["Body"] = [System.Text.Encoding]::UTF8.GetBytes($json)
    }
    Invoke-RestMethod @params
}

function New-ShortId {
    param([string]$Prefix)
    return "$Prefix-$([guid]::NewGuid().ToString('N').Substring(0, 16))"
}

# Builds a 16-element SketchUp 4x4 transformation matrix (column-major, translation in inches).
# Orientations:
#   Flat   : Identity — local X -> +X, local Y -> +Y, local Z -> +Z
#   AlongX : R_x(+90°) — local X -> +X (0..width), local Y -> +Z (0..height), local Z -> -Y (0..-thickness)
#            Occupies X:[XMm..XMm+width], Y:[YMm-thickness..YMm], Z:[ZMm..ZMm+height]
#   AlongY : R_z(+90°)*R_x(+90°) — local X -> +Y (0..width), local Y -> +Z (0..height), local Z -> +X (0..thickness)
#            Occupies X:[XMm..XMm+thickness], Y:[YMm..YMm+width], Z:[ZMm..ZMm+height]
function New-Transformation {
    param(
        [int]$XMm = 0,
        [int]$YMm = 0,
        [int]$ZMm = 0,
        [ValidateSet("Flat", "AlongX", "AlongY")]
        [string]$Orientation = "Flat"
    )
    $tx = [Math]::Round($XMm / $MmPerInch, 10)
    $ty = [Math]::Round($YMm / $MmPerInch, 10)
    $tz = [Math]::Round($ZMm / $MmPerInch, 10)

    switch ($Orientation) {
        "Flat" {
            return @(
                1.0, 0.0, 0.0, 0.0,
                0.0, 1.0, 0.0, 0.0,
                0.0, 0.0, 1.0, 0.0,
                $tx, $ty, $tz, 1.0
            )
        }
        "AlongX" {
            return @(
                1.0,  0.0, 0.0, 0.0,
                0.0,  0.0, 1.0, 0.0,
                0.0, -1.0, 0.0, 0.0,
                $tx,  $ty, $tz, 1.0
            )
        }
        "AlongY" {
            return @(
                0.0, 1.0, 0.0, 0.0,
                0.0, 0.0, 1.0, 0.0,
                1.0, 0.0, 0.0, 0.0,
                $tx, $ty, $tz, 1.0
            )
        }
    }
}

function New-PanelFaces {
    param([hashtable]$EdgesByFace = @{})
    $defs = @(
        @{ number = 1; code = "Ш1";   label = "Торец Ш1 (-Y)";      kind = "edge" }
        @{ number = 2; code = "Ш2";   label = "Торец Ш2 (+Y)";      kind = "edge" }
        @{ number = 3; code = "В1";   label = "Торец В1 (-X)";      kind = "edge" }
        @{ number = 4; code = "В2";   label = "Торец В2 (+X)";      kind = "edge" }
        @{ number = 5; code = "Верх"; label = "Верхняя пласть (+Z)"; kind = "face" }
        @{ number = 6; code = "Низ";  label = "Нижняя пласть (-Z)"; kind = "face" }
    )
    return @(
        foreach ($d in $defs) {
            $edge = if ($EdgesByFace.ContainsKey($d.number)) { $EdgesByFace[$d.number] } else { $null }
            @{
                number  = $d.number
                code    = $d.code
                label   = $d.label
                kind    = $d.kind
                edge_mm = $edge
            }
        }
    )
}

function New-PanelChange {
    param(
        [string]$Id,
        [string]$ProjectId,
        [string]$ContainerId,
        [int]$Width,
        [int]$Height,
        [int]$Thickness,
        [int]$XMm,
        [int]$YMm,
        [int]$ZMm,
        [ValidateSet("Flat", "AlongX", "AlongY")]
        [string]$Orientation
    )
    return @{
        type           = "panel"
        id             = $Id
        project_id     = $ProjectId
        container_id   = $ContainerId
        width_mm       = (Assert-IntegerMm $Width "panel.width_mm")
        height_mm      = (Assert-IntegerMm $Height "panel.height_mm")
        thickness_mm   = (Assert-IntegerMm $Thickness "panel.thickness_mm")
        x_mm           = (Assert-IntegerMm $XMm "panel.x_mm")
        y_mm           = (Assert-IntegerMm $YMm "panel.y_mm")
        z_mm           = (Assert-IntegerMm $ZMm "panel.z_mm")
        transformation = New-Transformation -XMm $XMm -YMm $YMm -ZMm $ZMm -Orientation $Orientation
        faces          = New-PanelFaces @{}
    }
}

function New-RectShape {
    param(
        [int]$U,
        [int]$V,
        [int]$WidthU,
        [int]$HeightV
    )
    return @{
        kind        = "rect"
        u_mm        = (Assert-IntegerMm $U "shape.u_mm")
        v_mm        = (Assert-IntegerMm $V "shape.v_mm")
        width_u_mm  = (Assert-IntegerMm $WidthU "shape.width_u_mm")
        height_v_mm = (Assert-IntegerMm $HeightV "shape.height_v_mm")
    }
}

function Add-RectCutout {
    param(
        [string]$ProjectId,
        [string]$PanelId,
        [int]$ReferenceEdge,
        [string]$Name,
        [object[]]$Shapes
    )
    Invoke-WebApi -Method POST -Path "/api/projects/$ProjectId/cutouts" -Body @{
        panel_id          = $PanelId
        face_number       = 5
        reference_edge    = $ReferenceEdge
        preset            = "custom"
        name              = $Name
        shapes            = @($Shapes)
        apply_immediately = $ApplyCutouts
        sync_sketchup     = $false
    } | Out-Null
}

function Add-BoltPairDrilling {
    param(
        [string]$ProjectId,
        [string]$PanelId,
        [string]$Name,
        [int]$U1,
        [int]$V1,
        [int]$U2,
        [int]$V2,
        [int]$DiameterMm = 8,
        [int]$DepthMm = 15
    )
    $iu1 = Assert-IntegerMm $U1 "hole1.u_mm"
    $iv1 = Assert-IntegerMm $V1 "hole1.v_mm"
    $iu2 = Assert-IntegerMm $U2 "hole2.u_mm"
    $iv2 = Assert-IntegerMm $V2 "hole2.v_mm"
    $id  = Assert-IntegerMm $DiameterMm "hole.diameter_mm"
    $idp = Assert-IntegerMm $DepthMm "hole.depth_mm"

    Invoke-WebApi -Method POST -Path "/api/projects/$ProjectId/drillings" -Body @{
        panel_id          = $PanelId
        face_number       = 5
        preset            = "custom"
        name              = $Name
        line              = @{
            start_u_mm = $iu1
            start_v_mm = $iv1
            end_u_mm   = $iu2
            end_v_mm   = $iv2
        }
        holes             = @(
            @{ u_mm = $iu1; v_mm = $iv1; diameter_mm = $id; depth_mm = $idp; kind = "custom" }
            @{ u_mm = $iu2; v_mm = $iv2; diameter_mm = $id; depth_mm = $idp; kind = "custom" }
        )
        apply_immediately = $ApplyDrillings
        sync_sketchup     = $false
    } | Out-Null
}

# Вычисляет симметричные целые позиции балок от t до (Span - 2*t).
function Get-SymmetricBeamOffsets {
    param(
        [int]$SpanMm,
        [int]$Thickness,
        [int]$Count
    )
    $first = $Thickness
    $last  = $SpanMm - 2 * $Thickness
    $offsets = New-Object int[] $Count
    $offsets[0] = $first
    $offsets[$Count - 1] = $last
    for ($i = 1; $i -lt ($Count - 1); $i++) {
        $mirror = $Count - 1 - $i
        if ($i -le $mirror) {
            $pos = [int][Math]::Round($first + ($last - $first) * $i / ($Count - 1))
            $offsets[$i] = $pos
            $offsets[$mirror] = $first + $last - $pos
        }
    }
    return $offsets
}

# ---------------------------------------------------------------------------
# Проверка гильотинного раскроя на 1 лист фанеры (по умолчанию 1525 x 1525 мм)
# с учётом опиловки краёв SheetTrimMm со всех сторон и пропила KerfMm:
#   • Левый нижний блок:  LongitudinalBeamCount балок (Length x BeamH) + 2 царги (Length x StretcherH)
#   • Левый верхний блок: 8 планок ног (LegW x Height) + оставшиеся поп. балки + 2 поп. царги
#   • Правый блок:        до 4 поп. балок в схеме 2x2 (2 x BeamH по X, 2 x Width по Y)
# ---------------------------------------------------------------------------
$usableSheet = $SheetSizeMm - 2 * $SheetTrimMm
$rightTransCount = [Math]::Min(4, $TransverseBeamCount)
$leftTransCount  = $TransverseBeamCount - $rightTransCount
$rightCols       = [int][Math]::Ceiling($rightTransCount / 2.0)

$usedSheetX      = $LengthMm + $KerfMm + $rightCols * $BeamHeightMm + [Math]::Max(0, $rightCols - 1) * $KerfMm
$usedRightY      = if ($rightTransCount -ge 2) { 2 * $WidthMm + $KerfMm } else { $WidthMm }
$leftBottomRows  = $LongitudinalBeamCount + 2
$leftBottomH     = $LongitudinalBeamCount * $BeamHeightMm + 2 * $StretcherHeightMm + ($leftBottomRows - 1) * $KerfMm
$usedLeftY       = $leftBottomH + $KerfMm + $HeightMm
$leftTopParts    = 8 + $leftTransCount + 2
$usedLeftTopX    = 8 * $LegWidthMm + $leftTransCount * $BeamHeightMm + 2 * $StretcherHeightMm + ($leftTopParts - 1) * $KerfMm

$maxUsedX = [Math]::Max($usedSheetX, $usedLeftTopX)
$maxUsedY = [Math]::Max($usedLeftY, $usedRightY)

Write-Host ("Sheet fit check ({0}x{0} mm, kerf {1} mm, trim {2} mm/side -> usable {3}x{3} mm):" -f $SheetSizeMm, $KerfMm, $SheetTrimMm, $usableSheet)
Write-Host ("  Width X:  {0} mm (left-top strip: {1} mm vs {2} mm)" -f $usedSheetX, $usedLeftTopX, $LengthMm)
Write-Host ("  Height Y: {0} mm (left: {1} mm, right: {2} mm)" -f $maxUsedY, $usedLeftY, $usedRightY)

if ($usedLeftTopX -gt $LengthMm) {
    throw "Top-left block ($usedLeftTopX mm) exceeds LengthMm ($LengthMm mm) for guillotine cut."
}
if ($maxUsedX -gt $usableSheet -or $maxUsedY -gt $usableSheet) {
    throw "Panels ($maxUsedX x $maxUsedY mm) do not fit into usable sheet ($usableSheet x $usableSheet mm)!"
}
Write-Host ("  OK! Fits on 1 sheet with margin: {0} mm (X) x {1} mm (Y) inside full {2}x{2} mm." -f ($SheetSizeMm - $maxUsedX), ($SheetSizeMm - $maxUsedY), $SheetSizeMm)

# Derived integer geometry
$t             = $ThicknessMm                                  # 15
$topZ          = $HeightMm - $BeamHeightMm                     # 710
$halfBeam      = [int]($BeamHeightMm / 2)                      # 70
$stretcherTopZ = $StretcherZMm + $StretcherHeightMm            # 230
$halfStretcher = [int]($StretcherHeightMm / 2)                 # 40
$footHalf      = [int]($StretcherZMm / 2)                      # 75
$middleSpan    = $topZ - $stretcherTopZ                        # 480
$cellCount     = ($LongitudinalBeamCount - 1) * ($TransverseBeamCount - 1)

# Вычисляем целочисленные границы зубцов средней стойки один раз (общие для планок A и B)
$middleBoundaries = New-Object int[] ($MiddleJointSegments + 1)
$middleBoundaries[0] = $stretcherTopZ
$middleBoundaries[$MiddleJointSegments] = $topZ
for ($s = 1; $s -lt $MiddleJointSegments; $s++) {
    $mirror = $MiddleJointSegments - $s
    if ($s -le $mirror) {
        $val = [int][Math]::Round($stretcherTopZ + $middleSpan * $s / $MiddleJointSegments)
        $middleBoundaries[$s] = $val
        $middleBoundaries[$mirror] = $stretcherTopZ + $topZ - $val
    }
}

# Вычисляем целочисленные позиции всех балок решётки один раз (общие для панелей и вырезов)
$longBeamY0s  = Get-SymmetricBeamOffsets -SpanMm $WidthMm  -Thickness $t -Count $LongitudinalBeamCount
$transBeamX0s = Get-SymmetricBeamOffsets -SpanMm $LengthMm -Thickness $t -Count $TransverseBeamCount

Write-Host "Creating project '$ProjectName' in DB via $BaseUrl..."
$project   = Invoke-WebApi -Method POST -Path "/api/projects" -Body @{ name = $ProjectName }
$projectId = $project.id
Write-Host "  Project ID: $projectId"

# Containers
$rootContainerId       = New-ShortId -Prefix "panel-container"
$gridContainerId       = New-ShortId -Prefix "panel-container"
$legsContainerId       = New-ShortId -Prefix "panel-container"
$stretchersContainerId = New-ShortId -Prefix "panel-container"

$changes = [System.Collections.Generic.List[object]]::new()

$changes.Add(@{
    type           = "panel_container"
    id             = $rootContainerId
    project_id     = $projectId
    container_id   = $null
    name           = "Верстак ${LengthMm}x${WidthMm}x${HeightMm} (1 лист ${SheetSizeMm}x${SheetSizeMm}x${t})"
    color          = $RootColor
    transformation = New-Transformation -XMm 0 -YMm 0 -ZMm 0 -Orientation "Flat"
})

$changes.Add(@{
    type           = "panel_container"
    id             = $gridContainerId
    project_id     = $projectId
    container_id   = $rootContainerId
    name           = "Верхняя решётка (${cellCount} ячеек, балки ${BeamHeightMm}мм)"
    color          = $GridColor
    transformation = New-Transformation -XMm 0 -YMm 0 -ZMm 0 -Orientation "Flat"
})

$changes.Add(@{
    type           = "panel_container"
    id             = $legsContainerId
    project_id     = $projectId
    container_id   = $rootContainerId
    name           = "Ноги (4× Г-опоры ${LegWidthMm}x${LegWidthMm}, шип-паз)"
    color          = $LegsColor
    transformation = New-Transformation -XMm 0 -YMm 0 -ZMm 0 -Orientation "Flat"
})

$changes.Add(@{
    type           = "panel_container"
    id             = $stretchersContainerId
    project_id     = $projectId
    container_id   = $rootContainerId
    name           = "Нижние царги (Z=${StretcherZMm}..${stretcherTopZ})"
    color          = $StretchersColor
    transformation = New-Transformation -XMm 0 -YMm 0 -ZMm 0 -Orientation "Flat"
})

# ---------------------------------------------------------------------------
# 1. Верхняя ячеистая решётка (крайние балки утоплены на t от внешнего контура ног,
#    хвостовики длиной t проходят сквозь выпилы в ногах)
# ---------------------------------------------------------------------------
$longBeamIds = @()
for ($i = 0; $i -lt $LongitudinalBeamCount; $i++) {
    $id = New-ShortId -Prefix "panel"
    $y0 = $longBeamY0s[$i]
    $changes.Add((New-PanelChange `
        -Id $id -ProjectId $projectId -ContainerId $gridContainerId `
        -Width $LengthMm -Height $BeamHeightMm -Thickness $t `
        -XMm 0 -YMm ($y0 + $t) -ZMm $topZ -Orientation "AlongX"))
    $longBeamIds += @{ Id = $id; Index = $i; Y0 = $y0 }
}

$transBeamIds = @()
for ($i = 0; $i -lt $TransverseBeamCount; $i++) {
    $id = New-ShortId -Prefix "panel"
    $x0 = $transBeamX0s[$i]
    $changes.Add((New-PanelChange `
        -Id $id -ProjectId $projectId -ContainerId $gridContainerId `
        -Width $WidthMm -Height $BeamHeightMm -Thickness $t `
        -XMm $x0 -YMm 0 -ZMm $topZ -Orientation "AlongY"))
    $transBeamIds += @{ Id = $id; Index = $i; X0 = $x0 }
}

# ---------------------------------------------------------------------------
# 2. 4 Г-образные угловые ноги (100x100x850), охватывающие углы верстака снаружи
# ---------------------------------------------------------------------------
$legCorners = @(
    @{
        Key = "FL"; Label = "Передняя левая"
        AX = 0;                         AY = $t
        BX = 0;                         BY = 0
        ANearOrigin = $true;            BNearOrigin = $true
    },
    @{
        Key = "FR"; Label = "Передняя правая"
        AX = $LengthMm - $LegWidthMm;   AY = $t
        BX = $LengthMm - $t;            BY = 0
        ANearOrigin = $false;           BNearOrigin = $true
    },
    @{
        Key = "BL"; Label = "Задняя левая"
        AX = 0;                         AY = $WidthMm
        BX = 0;                         BY = $WidthMm - $LegWidthMm
        ANearOrigin = $true;            BNearOrigin = $false
    },
    @{
        Key = "BR"; Label = "Задняя правая"
        AX = $LengthMm - $LegWidthMm;   AY = $WidthMm
        BX = $LengthMm - $t;            BY = $WidthMm - $LegWidthMm
        ANearOrigin = $false;           BNearOrigin = $false
    }
)

$legs = @{}
foreach ($c in $legCorners) {
    $aId = New-ShortId -Prefix "panel"
    $bId = New-ShortId -Prefix "panel"

    $changes.Add((New-PanelChange `
        -Id $aId -ProjectId $projectId -ContainerId $legsContainerId `
        -Width $LegWidthMm -Height $HeightMm -Thickness $t `
        -XMm $c.AX -YMm $c.AY -ZMm 0 -Orientation "AlongX"))

    $changes.Add((New-PanelChange `
        -Id $bId -ProjectId $projectId -ContainerId $legsContainerId `
        -Width $LegWidthMm -Height $HeightMm -Thickness $t `
        -XMm $c.BX -YMm $c.BY -ZMm 0 -Orientation "AlongY"))

    $legs[$c.Key] = @{
        AId         = $aId
        BId         = $bId
        Label       = $c.Label
        ANearOrigin = $c.ANearOrigin
        BNearOrigin = $c.BNearOrigin
    }
}

# ---------------------------------------------------------------------------
# 3. 4 нижние царги (в плоскостях крайних верхних балок)
# ---------------------------------------------------------------------------
$frontStretcherId = New-ShortId -Prefix "panel"
$backStretcherId  = New-ShortId -Prefix "panel"
$leftStretcherId  = New-ShortId -Prefix "panel"
$rightStretcherId = New-ShortId -Prefix "panel"

$changes.Add((New-PanelChange `
    -Id $frontStretcherId -ProjectId $projectId -ContainerId $stretchersContainerId `
    -Width $LengthMm -Height $StretcherHeightMm -Thickness $t `
    -XMm 0 -YMm (2 * $t) -ZMm $StretcherZMm -Orientation "AlongX"))

$changes.Add((New-PanelChange `
    -Id $backStretcherId -ProjectId $projectId -ContainerId $stretchersContainerId `
    -Width $LengthMm -Height $StretcherHeightMm -Thickness $t `
    -XMm 0 -YMm ($WidthMm - $t) -ZMm $StretcherZMm -Orientation "AlongX"))

$changes.Add((New-PanelChange `
    -Id $leftStretcherId -ProjectId $projectId -ContainerId $stretchersContainerId `
    -Width $WidthMm -Height $StretcherHeightMm -Thickness $t `
    -XMm $t -YMm 0 -ZMm $StretcherZMm -Orientation "AlongY"))

$changes.Add((New-PanelChange `
    -Id $rightStretcherId -ProjectId $projectId -ContainerId $stretchersContainerId `
    -Width $WidthMm -Height $StretcherHeightMm -Thickness $t `
    -XMm ($LengthMm - 2 * $t) -YMm 0 -ZMm $StretcherZMm -Orientation "AlongY"))

Write-Host "Creating containers and $($changes.Count - 4) panels in DB (single batch, no SU bridge)..."
$batchRes = Invoke-WebApi -Method POST -Path "/api/sketchup/changes" -Body @{ changes = @($changes) }
if ($batchRes.skipped.Count -gt 0) {
    throw "Some objects were skipped by /api/sketchup/changes: $($batchRes.skipped -join ', ')"
}
Write-Host "  Root Container ID: $rootContainerId (panels added: $($batchRes.changes.panels_added))"

# ---------------------------------------------------------------------------
# 4. Выпилы «в полдерева» на балках верхней решётки (все координаты — целые мм)
# ---------------------------------------------------------------------------
Write-Host "Adding half-lap cutouts to upper grid beams (DB only, sync_sketchup=false)..."

$transStepIsExact = (($LengthMm - 3 * $t) % ($TransverseBeamCount - 1)) -eq 0
$longStepIsExact  = (($WidthMm  - 3 * $t) % ($LongitudinalBeamCount - 1)) -eq 0

foreach ($b in $longBeamIds) {
    $isOuter  = ($b.Index -eq 0) -or ($b.Index -eq ($LongitudinalBeamCount - 1))
    $posLabel = if ($b.Index -eq 0) { "передняя" } elseif ($b.Index -eq ($LongitudinalBeamCount - 1)) { "задняя" } else { "средняя #$($b.Index)" }

    if ($isOuter) {
        $shapes = @()
        $shapes += (New-RectShape -U 0 -V $halfBeam -WidthU (2 * $t) -HeightV $halfBeam)
        for ($k = 1; $k -lt ($TransverseBeamCount - 1); $k++) {
            $shapes += (New-RectShape -U $transBeamX0s[$k] -V $halfBeam -WidthU $t -HeightV $halfBeam)
        }
        $shapes += (New-RectShape -U ($LengthMm - 2 * $t) -V $halfBeam -WidthU (2 * $t) -HeightV $halfBeam)

        Add-RectCutout -ProjectId $projectId -PanelId $b.Id -ReferenceEdge 2 `
            -Name "Продольная балка ($posLabel): пазы в полдерева и замки ног" -Shapes $shapes
    }
    elseif ($transStepIsExact) {
        Invoke-WebApi -Method POST -Path "/api/projects/$projectId/cutouts" -Body @{
            panel_id          = $b.Id
            face_number       = 5
            reference_edge    = 2
            preset            = "grid_slots"
            name              = "Продольная балка ($posLabel): пазы в полдерева (${TransverseBeamCount}× ${t}×${halfBeam})"
            position_mode     = "even_row"
            count             = $TransverseBeamCount
            width_mm          = $t
            depth_mm          = $halfBeam
            offset_mm         = $t
            end_offset_mm     = $t
            apply_immediately = $ApplyCutouts
            sync_sketchup     = $false
        } | Out-Null
    }
    else {
        $shapes = @(
            foreach ($x0 in $transBeamX0s) {
                New-RectShape -U $x0 -V $halfBeam -WidthU $t -HeightV $halfBeam
            }
        )
        Add-RectCutout -ProjectId $projectId -PanelId $b.Id -ReferenceEdge 2 `
            -Name "Продольная балка ($posLabel): пазы в полдерева (${TransverseBeamCount}× ${t}×${halfBeam})" -Shapes $shapes
    }

    if ($AddBattenNotches) {
        $bayCount = $TransverseBeamCount - 1
        $battenU0 = New-Object int[] $bayCount
        for ($bay = 0; $bay -lt $bayCount; $bay++) {
            $mirror = $bayCount - 1 - $bay
            if ($bay -le $mirror) {
                $bayStart = $transBeamX0s[$bay] + $t
                $baySpan  = $transBeamX0s[$bay + 1] - $bayStart
                $u0 = $bayStart + [int][Math]::Floor(($baySpan - $BattenWidthMm) / 2)
                $battenU0[$bay] = $u0
                $battenU0[$mirror] = $LengthMm - $u0 - $BattenWidthMm
            }
        }
        $battenShapes = @(
            foreach ($u0 in $battenU0) {
                New-RectShape -U $u0 -V ($BeamHeightMm - $BattenDepthMm) -WidthU $BattenWidthMm -HeightV $BattenDepthMm
            }
        )
        Add-RectCutout -ProjectId $projectId -PanelId $b.Id -ReferenceEdge 2 `
            -Name "Продольная балка ($posLabel): вырезы под жертвенные бруски ${BattenWidthMm}×${BattenDepthMm}" -Shapes $battenShapes
    }
}

foreach ($b in $transBeamIds) {
    $isOuter  = ($b.Index -eq 0) -or ($b.Index -eq ($TransverseBeamCount - 1))
    $posLabel = if ($b.Index -eq 0) { "левая" } elseif ($b.Index -eq ($TransverseBeamCount - 1)) { "правая" } else { "средняя #$($b.Index)" }

    if ($isOuter) {
        $shapes = @()
        $shapes += (New-RectShape -U 0 -V 0 -WidthU (2 * $t) -HeightV $halfBeam)
        for ($k = 1; $k -lt ($LongitudinalBeamCount - 1); $k++) {
            $shapes += (New-RectShape -U $longBeamY0s[$k] -V 0 -WidthU $t -HeightV $halfBeam)
        }
        $shapes += (New-RectShape -U ($WidthMm - 2 * $t) -V 0 -WidthU (2 * $t) -HeightV $halfBeam)

        Add-RectCutout -ProjectId $projectId -PanelId $b.Id -ReferenceEdge 1 `
            -Name "Поперечная балка ($posLabel): пазы в полдерева и замки ног" -Shapes $shapes
    }
    elseif ($longStepIsExact) {
        Invoke-WebApi -Method POST -Path "/api/projects/$projectId/cutouts" -Body @{
            panel_id          = $b.Id
            face_number       = 5
            reference_edge    = 1
            preset            = "grid_slots"
            name              = "Поперечная балка ($posLabel): пазы в полдерева (${LongitudinalBeamCount}× ${t}×${halfBeam})"
            position_mode     = "even_row"
            count             = $LongitudinalBeamCount
            width_mm          = $t
            depth_mm          = $halfBeam
            offset_mm         = $t
            end_offset_mm     = $t
            apply_immediately = $ApplyCutouts
            sync_sketchup     = $false
        } | Out-Null
    }
    else {
        $shapes = @(
            foreach ($y0 in $longBeamY0s) {
                New-RectShape -U $y0 -V 0 -WidthU $t -HeightV $halfBeam
            }
        )
        Add-RectCutout -ProjectId $projectId -PanelId $b.Id -ReferenceEdge 1 `
            -Name "Поперечная балка ($posLabel): пазы в полдерева (${LongitudinalBeamCount}× ${t}×${halfBeam})" -Shapes $shapes
    }

    if ($AddBattenNotches) {
        $bayCount = $LongitudinalBeamCount - 1
        $battenU0 = New-Object int[] $bayCount
        for ($bay = 0; $bay -lt $bayCount; $bay++) {
            $mirror = $bayCount - 1 - $bay
            if ($bay -le $mirror) {
                $bayStart = $longBeamY0s[$bay] + $t
                $baySpan  = $longBeamY0s[$bay + 1] - $bayStart
                $u0 = $bayStart + [int][Math]::Floor(($baySpan - $BattenWidthMm) / 2)
                $battenU0[$bay] = $u0
                $battenU0[$mirror] = $WidthMm - $u0 - $BattenWidthMm
            }
        }
        $battenShapes = @(
            foreach ($u0 in $battenU0) {
                New-RectShape -U $u0 -V ($BeamHeightMm - $BattenDepthMm) -WidthU $BattenWidthMm -HeightV $BattenDepthMm
            }
        )
        Add-RectCutout -ProjectId $projectId -PanelId $b.Id -ReferenceEdge 2 `
            -Name "Поперечная балка ($posLabel): вырезы под жертвенные бруски ${BattenWidthMm}×${BattenDepthMm}" -Shapes $battenShapes
    }
}

# ---------------------------------------------------------------------------
# 5. Выпилы «в полдерева» на нижних царгах
# ---------------------------------------------------------------------------
Write-Host "Adding corner half-lap cutouts to lower stretchers (DB only, sync_sketchup=false)..."

foreach ($st in @(
    @{ Id = $frontStretcherId; Label = "Передняя царга" },
    @{ Id = $backStretcherId;  Label = "Задняя царга" }
)) {
    Add-RectCutout -ProjectId $projectId -PanelId $st.Id -ReferenceEdge 2 `
        -Name "$($st.Label): угловые выпилы в полдерева ($(2 * $t)×${halfStretcher})" -Shapes @(
            (New-RectShape -U 0                    -V $halfStretcher -WidthU (2 * $t) -HeightV $halfStretcher)
            (New-RectShape -U ($LengthMm - 2 * $t) -V $halfStretcher -WidthU (2 * $t) -HeightV $halfStretcher)
        )
}

foreach ($st in @(
    @{ Id = $leftStretcherId;  Label = "Левая царга" },
    @{ Id = $rightStretcherId; Label = "Правая царга" }
)) {
    Add-RectCutout -ProjectId $projectId -PanelId $st.Id -ReferenceEdge 1 `
        -Name "$($st.Label): угловые выпилы в полдерева ($(2 * $t)×${halfStretcher})" -Shapes @(
            (New-RectShape -U 0                   -V 0 -WidthU (2 * $t) -HeightV $halfStretcher)
            (New-RectShape -U ($WidthMm - 2 * $t) -V 0 -WidthU (2 * $t) -HeightV $halfStretcher)
        )
}

# ---------------------------------------------------------------------------
# 6. Выпилы на всех 4 Г-ногах (шип-паз box-joint + замки под балки и царги)
# ---------------------------------------------------------------------------
Write-Host "Adding interlocking box-joint & beam/stretcher cutouts to all 4 L-legs (DB only, sync_sketchup=false)..."

function Build-LegCutoutShapes {
    param(
        [ValidateSet("A", "B")]
        [string]$PlankKind,
        [bool]$NearOrigin
    )
    $shapes = @()
    $addCut = {
        param([int]$DepthU, [int]$VStart, [int]$VEnd)
        $u0 = if ($NearOrigin) { 0 } else { $LegWidthMm - $DepthU }
        return (New-RectShape -U $u0 -V $VStart -WidthU $DepthU -HeightV ($VEnd - $VStart))
    }

    if ($PlankKind -eq "A") {
        $shapes += (& $addCut $t $footHalf $StretcherZMm)
        $shapes += (& $addCut (2 * $t) ($StretcherZMm + $halfStretcher) $stretcherTopZ)
        for ($seg = 1; $seg -lt $MiddleJointSegments; $seg += 2) {
            $shapes += (& $addCut $t $middleBoundaries[$seg] $middleBoundaries[$seg + 1])
        }
        $shapes += (& $addCut (2 * $t) ($topZ + $halfBeam) $HeightMm)
    }
    else {
        $shapes += (& $addCut $t 0 $footHalf)
        $shapes += (& $addCut (2 * $t) $StretcherZMm ($StretcherZMm + $halfStretcher))
        for ($seg = 0; $seg -lt $MiddleJointSegments; $seg += 2) {
            $shapes += (& $addCut $t $middleBoundaries[$seg] $middleBoundaries[$seg + 1])
        }
        $shapes += (& $addCut (2 * $t) $topZ ($topZ + $halfBeam))
    }

    return $shapes
}

foreach ($key in @("FL", "FR", "BL", "BR")) {
    $leg = $legs[$key]

    $refA = if ($leg.ANearOrigin) { 3 } else { 4 }
    $shapesA = Build-LegCutoutShapes -PlankKind "A" -NearOrigin $leg.ANearOrigin
    Add-RectCutout -ProjectId $projectId -PanelId $leg.AId -ReferenceEdge $refA `
        -Name "Нога $($leg.Label) (планка A): шип-паз и замки балки/царги" -Shapes $shapesA

    $refB = if ($leg.BNearOrigin) { 3 } else { 4 }
    $shapesB = Build-LegCutoutShapes -PlankKind "B" -NearOrigin $leg.BNearOrigin
    Add-RectCutout -ProjectId $projectId -PanelId $leg.BId -ReferenceEdge $refB `
        -Name "Нога $($leg.Label) (планка B): шип-паз и замки балки/царги" -Shapes $shapesB
}

# ---------------------------------------------------------------------------
# 7. Сквозная присадка под болты М8 (Ø8 мм, целые координаты) на свободном крыле ноги
# ---------------------------------------------------------------------------
Write-Host "Adding M8 (Ø${BoltDiameterMm}mm) through-bolt drillings for legs, outer beams and stretchers (DB only, sync_sketchup=false)..."

$clearWingWidth    = $LegWidthMm - 2 * $t                         # 70 мм
$wingCenterFromEnd = 2 * $t + [int][Math]::Floor($clearWingWidth / 2) # 65 мм от внешнего угла
$worldXLeftCenter  = $wingCenterFromEnd                           # 65
$worldXRightCenter = $LengthMm - $wingCenterFromEnd               # 1120
$worldYFrontCenter = $wingCenterFromEnd                           # 65
$worldYBackCenter  = $WidthMm - $wingCenterFromEnd                # 670

# Верхний узел: 2 болта вертикально (35 и 105 мм от низа балки 140 мм)
$topBoltV1 = [int][Math]::Floor($BeamHeightMm / 4)                # 35
$topBoltV2 = $BeamHeightMm - $topBoltV1                           # 105
$topBoltZ1 = $topZ + $topBoltV1                                   # 745
$topBoltZ2 = $topZ + $topBoltV2                                   # 815

# Нижний узел (царги): 2 болта горизонтально на середине высоты царги (40 мм от низа 80 мм)
$lowBoltHalfSpan = [Math]::Min(15, [int][Math]::Floor($clearWingWidth / 4)) # ±15 мм
$lowBoltV        = $halfStretcher                                 # 40
$lowBoltZ        = $StretcherZMm + $lowBoltV                      # 190

# 7.1 Крайние продольные балки (передняя и задняя)
$frontBeamId = $longBeamIds[0].Id
$backBeamId  = $longBeamIds[$LongitudinalBeamCount - 1].Id
foreach ($beam in @(
    @{ Id = $frontBeamId; Label = "Передняя балка" },
    @{ Id = $backBeamId;  Label = "Задняя балка" }
)) {
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $beam.Id -Name "$($beam.Label): болты М8 (левая нога)" `
        -U1 $worldXLeftCenter  -V1 $topBoltV1 -U2 $worldXLeftCenter  -V2 $topBoltV2 -DiameterMm $BoltDiameterMm -DepthMm $t
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $beam.Id -Name "$($beam.Label): болты М8 (правая нога)" `
        -U1 $worldXRightCenter -V1 $topBoltV1 -U2 $worldXRightCenter -V2 $topBoltV2 -DiameterMm $BoltDiameterMm -DepthMm $t
}

# 7.2 Крайние поперечные балки (левая и правая)
$leftBeamId  = $transBeamIds[0].Id
$rightBeamId = $transBeamIds[$TransverseBeamCount - 1].Id
foreach ($beam in @(
    @{ Id = $leftBeamId;  Label = "Левая балка" },
    @{ Id = $rightBeamId; Label = "Правая балка" }
)) {
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $beam.Id -Name "$($beam.Label): болты М8 (передняя нога)" `
        -U1 $worldYFrontCenter -V1 $topBoltV1 -U2 $worldYFrontCenter -V2 $topBoltV2 -DiameterMm $BoltDiameterMm -DepthMm $t
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $beam.Id -Name "$($beam.Label): болты М8 (задняя нога)" `
        -U1 $worldYBackCenter  -V1 $topBoltV1 -U2 $worldYBackCenter  -V2 $topBoltV2 -DiameterMm $BoltDiameterMm -DepthMm $t
}

# 7.3 Нижние продольные царги (передняя и задняя)
foreach ($st in @(
    @{ Id = $frontStretcherId; Label = "Передняя царга" },
    @{ Id = $backStretcherId;  Label = "Задняя царга" }
)) {
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $st.Id -Name "$($st.Label): болты М8 (левая нога)" `
        -U1 ($worldXLeftCenter - $lowBoltHalfSpan)  -V1 $lowBoltV `
        -U2 ($worldXLeftCenter + $lowBoltHalfSpan)  -V2 $lowBoltV -DiameterMm $BoltDiameterMm -DepthMm $t
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $st.Id -Name "$($st.Label): болты М8 (правая нога)" `
        -U1 ($worldXRightCenter - $lowBoltHalfSpan) -V1 $lowBoltV `
        -U2 ($worldXRightCenter + $lowBoltHalfSpan) -V2 $lowBoltV -DiameterMm $BoltDiameterMm -DepthMm $t
}

# 7.4 Нижние поперечные царги (левая и правая)
foreach ($st in @(
    @{ Id = $leftStretcherId;  Label = "Левая царга" },
    @{ Id = $rightStretcherId; Label = "Правая царга" }
)) {
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $st.Id -Name "$($st.Label): болты М8 (передняя нога)" `
        -U1 ($worldYFrontCenter - $lowBoltHalfSpan) -V1 $lowBoltV `
        -U2 ($worldYFrontCenter + $lowBoltHalfSpan) -V2 $lowBoltV -DiameterMm $BoltDiameterMm -DepthMm $t
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $st.Id -Name "$($st.Label): болты М8 (задняя нога)" `
        -U1 ($worldYBackCenter - $lowBoltHalfSpan)  -V1 $lowBoltV `
        -U2 ($worldYBackCenter + $lowBoltHalfSpan)  -V2 $lowBoltV -DiameterMm $BoltDiameterMm -DepthMm $t
}

# 7.5 Ответные отверстия на всех 4 Г-ногах (планки A и B)
foreach ($key in @("FL", "FR", "BL", "BR")) {
    $leg = $legs[$key]
    $legACenterU = if ($leg.ANearOrigin) { $wingCenterFromEnd } else { $LegWidthMm - $wingCenterFromEnd }
    $legBCenterU = if ($leg.BNearOrigin) { $wingCenterFromEnd } else { $LegWidthMm - $wingCenterFromEnd }

    Add-BoltPairDrilling -ProjectId $projectId -PanelId $leg.AId -Name "Нога $($leg.Label) (планка A): верх М8" `
        -U1 $legACenterU -V1 $topBoltZ1 -U2 $legACenterU -V2 $topBoltZ2 -DiameterMm $BoltDiameterMm -DepthMm $t
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $leg.AId -Name "Нога $($leg.Label) (планка A): низ М8" `
        -U1 ($legACenterU - $lowBoltHalfSpan) -V1 $lowBoltZ `
        -U2 ($legACenterU + $lowBoltHalfSpan) -V2 $lowBoltZ -DiameterMm $BoltDiameterMm -DepthMm $t

    Add-BoltPairDrilling -ProjectId $projectId -PanelId $leg.BId -Name "Нога $($leg.Label) (планка B): верх М8" `
        -U1 $legBCenterU -V1 $topBoltZ1 -U2 $legBCenterU -V2 $topBoltZ2 -DiameterMm $BoltDiameterMm -DepthMm $t
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $leg.BId -Name "Нога $($leg.Label) (планка B): низ М8" `
        -U1 ($legBCenterU - $lowBoltHalfSpan) -V1 $lowBoltZ `
        -U2 ($legBCenterU + $lowBoltHalfSpan) -V2 $lowBoltZ -DiameterMm $BoltDiameterMm -DepthMm $t
}

if ($LoadToSketchup) {
    Write-Host "Loading project into SketchUp in one batch..."
    Invoke-WebApi -Method POST -Path "/api/projects/$projectId/load" | Out-Null
}

$finalProject = Invoke-WebApi -Method GET -Path "/api/projects/$projectId"
$totalPanels  = 0
foreach ($c in $finalProject.panel_containers) {
    $totalPanels += $c.panels.Count
    foreach ($sub in $c.containers) {
        $totalPanels += $sub.panels.Count
    }
}

Write-Host ""
Write-Host "Done! Created '$($finalProject.name)' ($projectId):"
Write-Host "  Dimensions: ${LengthMm} x ${WidthMm} x ${HeightMm} mm (plywood ${t} mm, ${cellCount} cells)"
Write-Host "  Legs:       4x L-legs ${LegWidthMm}x${LegWidthMm} mm (interlocking box-joint + beam/stretcher locks)"
Write-Host "  Sheet fit:  ${maxUsedX} x ${maxUsedY} mm on ${SheetSizeMm} x ${SheetSizeMm} mm (kerf ${KerfMm} mm, trim ${SheetTrimMm} mm/side)"
Write-Host "  Panels:     $totalPanels"
Write-Host "  Cutouts:    $($finalProject.cutouts.Count) (applied: $(($finalProject.cutouts | Where-Object { $_.applied }).Count))"
Write-Host "  Drillings:  $($finalProject.drillings.Count) (applied: $(($finalProject.drillings | Where-Object { $_.applied }).Count))"
Write-Host "  WebUI URL:  $BaseUrl/?project=$projectId"
