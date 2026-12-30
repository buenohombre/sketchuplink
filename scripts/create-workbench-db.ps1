param(
    [string]$BaseUrl = "http://127.0.0.1:43126",
    [string]$ProjectName = "Ячеистый верстак 1200x750x850 (1 лист фанеры 15мм)",
    [double]$LengthMm = 1200,
    [double]$WidthMm = 750,
    [double]$HeightMm = 850,
    [double]$ThicknessMm = 15,
    [double]$BeamHeightMm = 150,
    [double]$StretcherHeightMm = 75,
    [double]$StretcherZMm = 150,
    [double]$LegWidthMm = 105,
    [int]$LongitudinalBeamCount = 3,
    [int]$TransverseBeamCount = 5,
    [int]$MiddleJointSegments = 6,
    [bool]$ApplyCutouts = $true,
    [bool]$ApplyDrillings = $true,
    [switch]$AddBattenNotches,
    [double]$BattenWidthMm = 45,
    [double]$BattenDepthMm = 20,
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
if ($MiddleJointSegments -lt 2 -or ($MiddleJointSegments % 2) -ne 0) {
    throw "MiddleJointSegments must be an even integer >= 2 (e.g. 4, 6, 8)."
}

$MmPerInch = 25.4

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
        [double]$XMm = 0,
        [double]$YMm = 0,
        [double]$ZMm = 0,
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
        [double]$Width,
        [double]$Height,
        [double]$Thickness,
        [double]$XMm,
        [double]$YMm,
        [double]$ZMm,
        [ValidateSet("Flat", "AlongX", "AlongY")]
        [string]$Orientation
    )
    return @{
        type           = "panel"
        id             = $Id
        project_id     = $ProjectId
        container_id   = $ContainerId
        width_mm       = [Math]::Round($Width, 3)
        height_mm      = [Math]::Round($Height, 3)
        thickness_mm   = [Math]::Round($Thickness, 3)
        x_mm           = [Math]::Round($XMm, 3)
        y_mm           = [Math]::Round($YMm, 3)
        z_mm           = [Math]::Round($ZMm, 3)
        transformation = New-Transformation -XMm $XMm -YMm $YMm -ZMm $ZMm -Orientation $Orientation
        faces          = New-PanelFaces @{}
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
        [double]$U1,
        [double]$V1,
        [double]$U2,
        [double]$V2,
        [double]$DiameterMm = 8.5,
        [double]$DepthMm = 15.0
    )
    Invoke-WebApi -Method POST -Path "/api/projects/$ProjectId/drillings" -Body @{
        panel_id          = $PanelId
        face_number       = 5
        preset            = "custom"
        name              = $Name
        line              = @{
            start_u_mm = [Math]::Round($U1, 3)
            start_v_mm = [Math]::Round($V1, 3)
            end_u_mm   = [Math]::Round($U2, 3)
            end_v_mm   = [Math]::Round($V2, 3)
        }
        holes             = @(
            @{ u_mm = [Math]::Round($U1, 3); v_mm = [Math]::Round($V1, 3); diameter_mm = $DiameterMm; depth_mm = $DepthMm; kind = "custom" }
            @{ u_mm = [Math]::Round($U2, 3); v_mm = [Math]::Round($V2, 3); diameter_mm = $DiameterMm; depth_mm = $DepthMm; kind = "custom" }
        )
        apply_immediately = $ApplyDrillings
        sync_sketchup     = $false
    } | Out-Null
}

# Derived geometry (все 20 панелей: ноги 8×105×850, балки 3×1200×150 + 5×750×150, царги 2×1200×75 + 2×750×75)
$t               = $ThicknessMm
$topZ            = [Math]::Round($HeightMm - $BeamHeightMm, 3)        # 700
$halfBeam        = [Math]::Round($BeamHeightMm / 2.0, 3)              # 75
$stretcherTopZ   = [Math]::Round($StretcherZMm + $StretcherHeightMm, 3) # 225
$halfStretcher   = [Math]::Round($StretcherHeightMm / 2.0, 3)         # 37.5
$footHalf        = [Math]::Round($StretcherZMm / 2.0, 3)              # 75
$middleSpan      = $topZ - $stretcherTopZ                             # 475
$cellCount       = ($LongitudinalBeamCount - 1) * ($TransverseBeamCount - 1)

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
    name           = "Верстак ${LengthMm}x${WidthMm}x${HeightMm} (фанера ${t}мм)"
    color          = $RootColor
    transformation = New-Transformation -XMm 0 -YMm 0 -ZMm 0 -Orientation "Flat"
})

$changes.Add(@{
    type           = "panel_container"
    id             = $gridContainerId
    project_id     = $projectId
    container_id   = $rootContainerId
    name           = "Верхняя решётка (${cellCount} ячеек, паз в полдерева)"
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
#    хвостовики длиной t проходят сквозь выпилы в ногах — точно как на фото)
# ---------------------------------------------------------------------------
$longBeamIds = @()
for ($i = 0; $i -lt $LongitudinalBeamCount; $i++) {
    $id = New-ShortId -Prefix "panel"
    $y0 = [Math]::Round($t + ($WidthMm - 3 * $t) * $i / ($LongitudinalBeamCount - 1), 3)
    $changes.Add((New-PanelChange `
        -Id $id -ProjectId $projectId -ContainerId $gridContainerId `
        -Width $LengthMm -Height $BeamHeightMm -Thickness $t `
        -XMm 0 -YMm ($y0 + $t) -ZMm $topZ -Orientation "AlongX"))
    $longBeamIds += @{ Id = $id; Index = $i; Y0 = $y0 }
}

$transBeamIds = @()
for ($i = 0; $i -lt $TransverseBeamCount; $i++) {
    $id = New-ShortId -Prefix "panel"
    $x0 = [Math]::Round($t + ($LengthMm - 3 * $t) * $i / ($TransverseBeamCount - 1), 3)
    $changes.Add((New-PanelChange `
        -Id $id -ProjectId $projectId -ContainerId $gridContainerId `
        -Width $WidthMm -Height $BeamHeightMm -Thickness $t `
        -XMm $x0 -YMm 0 -ZMm $topZ -Orientation "AlongY"))
    $transBeamIds += @{ Id = $id; Index = $i; X0 = $x0 }
}

# ---------------------------------------------------------------------------
# 2. 4 Г-образные угловые ноги (105x105x850), охватывающие углы верстака снаружи.
#    Обе планки (A вдоль X и B вдоль Y) имеют полную ширину LegWidthMm и сцепляются
#    по вертикальному углу чередующимися шипами/пазами (box-joint) + замками под балки и царги.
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
# 3. 4 нижние царги (в тех же плоскостях, что и крайние верхние балки:
#    продольные Y=[t..2t] и [W-2t..W-t], поперечные X=[t..2t] и [L-2t..L-t];
#    хвостовики проходят сквозь выпилы в ногах в полдерева)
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
# 4. Выпилы «в полдерева» на балках верхней решётки
#    • Продольные балки: выпилы СВЕРХУ (Z: topZ+halfBeam .. HeightMm)
#      - Крайние балки: угловые выпилы 2*t (под ногу B и крайнюю поперечину) + внутренние пазы t
#      - Внутренние балки: grid_slots (отступ t от торцов -> выступающие шипы 15 мм)
#    • Поперечные балки: выпилы СНИЗУ  (Z: topZ .. topZ+halfBeam)
#      - Крайние балки: угловые выпилы 2*t (под ногу A и крайнюю продольную) + внутренние пазы t
#      - Внутренние балки: grid_slots (отступ t от торцов -> выступающие шипы 15 мм)
# ---------------------------------------------------------------------------
Write-Host "Adding half-lap cutouts to upper grid beams (DB only, sync_sketchup=false)..."

foreach ($b in $longBeamIds) {
    $isOuter  = ($b.Index -eq 0) -or ($b.Index -eq ($LongitudinalBeamCount - 1))
    $posLabel = if ($b.Index -eq 0) { "передняя" } elseif ($b.Index -eq ($LongitudinalBeamCount - 1)) { "задняя" } else { "средняя #$($b.Index)" }

    if ($isOuter) {
        $shapes = @()
        # Левый угол: нога B [0..t] + левая поперечина [t..2t]
        $shapes += @{ kind = "rect"; u_mm = 0; v_mm = $halfBeam; width_u_mm = (2 * $t); height_v_mm = $halfBeam }
        # Внутренние поперечины
        for ($k = 1; $k -lt ($TransverseBeamCount - 1); $k++) {
            $shapes += @{ kind = "rect"; u_mm = $transBeamIds[$k].X0; v_mm = $halfBeam; width_u_mm = $t; height_v_mm = $halfBeam }
        }
        # Правый угол: правая поперечина [L-2t..L-t] + нога B [L-t..L]
        $shapes += @{ kind = "rect"; u_mm = ($LengthMm - 2 * $t); v_mm = $halfBeam; width_u_mm = (2 * $t); height_v_mm = $halfBeam }

        Add-RectCutout -ProjectId $projectId -PanelId $b.Id -ReferenceEdge 2 `
            -Name "Продольная балка ($posLabel): пазы в полдерева и замки ног" -Shapes $shapes
    }
    else {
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

    if ($AddBattenNotches) {
        $battenShapes = @()
        for ($bay = 0; $bay -lt ($TransverseBeamCount - 1); $bay++) {
            $bayStart = $transBeamIds[$bay].X0 + $t
            $bayEnd   = $transBeamIds[$bay + 1].X0
            $uCenter  = ($bayStart + $bayEnd) / 2.0
            $battenShapes += @{
                kind        = "rect"
                u_mm        = [Math]::Round($uCenter - $BattenWidthMm / 2.0, 3)
                v_mm        = [Math]::Round($BeamHeightMm - $BattenDepthMm, 3)
                width_u_mm  = $BattenWidthMm
                height_v_mm = $BattenDepthMm
            }
        }
        Add-RectCutout -ProjectId $projectId -PanelId $b.Id -ReferenceEdge 2 `
            -Name "Продольная балка ($posLabel): вырезы под жертвенные бруски ${BattenWidthMm}×${BattenDepthMm}" -Shapes $battenShapes
    }
}

foreach ($b in $transBeamIds) {
    $isOuter  = ($b.Index -eq 0) -or ($b.Index -eq ($TransverseBeamCount - 1))
    $posLabel = if ($b.Index -eq 0) { "левая" } elseif ($b.Index -eq ($TransverseBeamCount - 1)) { "правая" } else { "средняя #$($b.Index)" }

    if ($isOuter) {
        $shapes = @()
        # Передний угол: нога A [0..t] + передняя продольная [t..2t]
        $shapes += @{ kind = "rect"; u_mm = 0; v_mm = 0; width_u_mm = (2 * $t); height_v_mm = $halfBeam }
        # Внутренние продольные
        for ($k = 1; $k -lt ($LongitudinalBeamCount - 1); $k++) {
            $shapes += @{ kind = "rect"; u_mm = $longBeamIds[$k].Y0; v_mm = 0; width_u_mm = $t; height_v_mm = $halfBeam }
        }
        # Задний угол: задняя продольная [W-2t..W-t] + нога A [W-t..W]
        $shapes += @{ kind = "rect"; u_mm = ($WidthMm - 2 * $t); v_mm = 0; width_u_mm = (2 * $t); height_v_mm = $halfBeam }

        Add-RectCutout -ProjectId $projectId -PanelId $b.Id -ReferenceEdge 1 `
            -Name "Поперечная балка ($posLabel): пазы в полдерева и замки ног" -Shapes $shapes
    }
    else {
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

    if ($AddBattenNotches) {
        $battenShapes = @()
        for ($bay = 0; $bay -lt ($LongitudinalBeamCount - 1); $bay++) {
            $bayStart = $longBeamIds[$bay].Y0 + $t
            $bayEnd   = $longBeamIds[$bay + 1].Y0
            $uCenter  = ($bayStart + $bayEnd) / 2.0
            $battenShapes += @{
                kind        = "rect"
                u_mm        = [Math]::Round($uCenter - $BattenWidthMm / 2.0, 3)
                v_mm        = [Math]::Round($BeamHeightMm - $BattenDepthMm, 3)
                width_u_mm  = $BattenWidthMm
                height_v_mm = $BattenDepthMm
            }
        }
        Add-RectCutout -ProjectId $projectId -PanelId $b.Id -ReferenceEdge 2 `
            -Name "Поперечная балка ($posLabel): вырезы под жертвенные бруски ${BattenWidthMm}×${BattenDepthMm}" -Shapes $battenShapes
    }
}

# ---------------------------------------------------------------------------
# 5. Выпилы «в полдерева» на нижних царгах (замки под ноги и перпендикулярные царги)
# ---------------------------------------------------------------------------
Write-Host "Adding corner half-lap cutouts to lower stretchers (DB only, sync_sketchup=false)..."

foreach ($st in @(
    @{ Id = $frontStretcherId; Label = "Передняя царга" },
    @{ Id = $backStretcherId;  Label = "Задняя царга" }
)) {
    Add-RectCutout -ProjectId $projectId -PanelId $st.Id -ReferenceEdge 2 `
        -Name "$($st.Label): угловые выпилы в полдерева (${t}×2 × ${halfStretcher})" -Shapes @(
            @{ kind = "rect"; u_mm = 0;                    v_mm = $halfStretcher; width_u_mm = (2 * $t); height_v_mm = $halfStretcher }
            @{ kind = "rect"; u_mm = ($LengthMm - 2 * $t); v_mm = $halfStretcher; width_u_mm = (2 * $t); height_v_mm = $halfStretcher }
        )
}

foreach ($st in @(
    @{ Id = $leftStretcherId;  Label = "Левая царга" },
    @{ Id = $rightStretcherId; Label = "Правая царга" }
)) {
    Add-RectCutout -ProjectId $projectId -PanelId $st.Id -ReferenceEdge 1 `
        -Name "$($st.Label): угловые выпилы в полдерева (${t}×2 × ${halfStretcher})" -Shapes @(
            @{ kind = "rect"; u_mm = 0;                   v_mm = 0; width_u_mm = (2 * $t); height_v_mm = $halfStretcher }
            @{ kind = "rect"; u_mm = ($WidthMm - 2 * $t); v_mm = 0; width_u_mm = (2 * $t); height_v_mm = $halfStretcher }
        )
}

# ---------------------------------------------------------------------------
# 6. Выпилы на всех 4 Г-ногах (как на фото):
#    • Чередующиеся пальцевые выпилы шип-паз (box-joint, глубина t=15 мм) по всей высоте угла
#    • Глубокие выпилы 2*t=30 мм в зонах верхней балки и нижней царги — балки и царги
#      проходят насквозь в полдерева, образуя полностью замкнутый 8-октантный угловой узел!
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
        param([double]$DepthU, [double]$VStart, [double]$VEnd)
        $v0 = [Math]::Round($VStart, 3)
        $v1 = [Math]::Round($VEnd, 3)
        $hv = [Math]::Round($v1 - $v0, 3)
        $u0 = if ($NearOrigin) { 0.0 } else { [Math]::Round($LegWidthMm - $DepthU, 3) }
        return @{
            kind        = "rect"
            u_mm        = $u0
            v_mm        = $v0
            width_u_mm  = [Math]::Round($DepthU, 3)
            height_v_mm = $hv
        }
    }

    if ($PlankKind -eq "A") {
        # Планка A (вдоль X):
        # 1. Нижняя часть ноги [0..StretcherZ]: [0..footHalf] шип, [footHalf..StretcherZ] паз
        $shapes += (& $addCut $t $footHalf $StretcherZMm)
        # 2. Зона нижней царги: [StretcherZ..mid] опора, [mid..stretcherTopZ] выпил 2*t под поперечную царгу + шип B
        $shapes += (& $addCut (2 * $t) ($StretcherZMm + $halfStretcher) $stretcherTopZ)
        # 3. Средняя стойка [stretcherTopZ..topZ]: нечётные сегменты (1, 3, 5, ...) — пазы
        for ($seg = 1; $seg -lt $MiddleJointSegments; $seg += 2) {
            $v0 = $stretcherTopZ + $middleSpan * $seg / $MiddleJointSegments
            $v1 = $stretcherTopZ + $middleSpan * ($seg + 1) / $MiddleJointSegments
            $shapes += (& $addCut $t $v0 $v1)
        }
        # 4. Зона верхней балки: [topZ..topZ+halfBeam] опора, [topZ+halfBeam..HeightMm] выпил 2*t под поперечную балку + шип B
        $shapes += (& $addCut (2 * $t) ($topZ + $halfBeam) $HeightMm)
    }
    else {
        # Планка B (вдоль Y) — строго в противофазе к планке A:
        # 1. Нижняя часть ноги: [0..footHalf] паз, [footHalf..StretcherZ] шип
        $shapes += (& $addCut $t 0.0 $footHalf)
        # 2. Зона нижней царги: [StretcherZ..mid] выпил 2*t под продольную царгу + шип A, [mid..stretcherTopZ] замок сверху
        $shapes += (& $addCut (2 * $t) $StretcherZMm ($StretcherZMm + $halfStretcher))
        # 3. Средняя стойка [stretcherTopZ..topZ]: чётные сегменты (0, 2, 4, ...) — пазы
        for ($seg = 0; $seg -lt $MiddleJointSegments; $seg += 2) {
            $v0 = $stretcherTopZ + $middleSpan * $seg / $MiddleJointSegments
            $v1 = $stretcherTopZ + $middleSpan * ($seg + 1) / $MiddleJointSegments
            $shapes += (& $addCut $t $v0 $v1)
        }
        # 4. Зона верхней балки: [topZ..topZ+halfBeam] выпил 2*t под продольную балку + шип A, [topZ+halfBeam..HeightMm] замок сверху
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
# 7. Сквозная присадка под болты М8 / барашки (Ø8.5 мм) на свободном крыле ноги
#    (зона [2*t .. LegWidthMm] — полностью сплошная и на ноге, и на балке/царге)
# ---------------------------------------------------------------------------
Write-Host "Adding M8 (Ø8.5mm) through-bolt drillings for legs, outer beams and stretchers (DB only, sync_sketchup=false)..."

$clearWingWidth    = $LegWidthMm - 2 * $t                         # 75 мм
$wingCenterFromEnd = 2 * $t + ($clearWingWidth / 2.0)             # 67.5 мм от внешнего угла
$worldXLeftCenter  = $wingCenterFromEnd                           # 67.5
$worldXRightCenter = $LengthMm - $wingCenterFromEnd               # 1132.5
$worldYFrontCenter = $wingCenterFromEnd                           # 67.5
$worldYBackCenter  = $WidthMm - $wingCenterFromEnd                # 682.5

# Верхний узел: 2 болта вертикально по оси крыла ноги
$topBoltV1 = [Math]::Round($BeamHeightMm * 0.25, 3)               # 37.5
$topBoltV2 = [Math]::Round($BeamHeightMm * 0.75, 3)               # 112.5
$topBoltZ1 = $topZ + $topBoltV1                                   # 737.5
$topBoltZ2 = $topZ + $topBoltV2                                   # 812.5

# Нижний узел (царги): 2 болта горизонтально по середине высоты царги
$lowBoltHalfSpan = [Math]::Min(16.0, [Math]::Round($clearWingWidth * 0.21, 3)) # ±16 мм
$lowBoltV        = $halfStretcher                                 # 37.5
$lowBoltZ        = $StretcherZMm + $lowBoltV                      # 187.5

# 7.1 Крайние продольные балки (передняя и задняя)
$frontBeamId = $longBeamIds[0].Id
$backBeamId  = $longBeamIds[$LongitudinalBeamCount - 1].Id
foreach ($beam in @(
    @{ Id = $frontBeamId; Label = "Передняя балка" },
    @{ Id = $backBeamId;  Label = "Задняя балка" }
)) {
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $beam.Id -Name "$($beam.Label): болты М8 (левая нога)" `
        -U1 $worldXLeftCenter  -V1 $topBoltV1 -U2 $worldXLeftCenter  -V2 $topBoltV2 -DepthMm $t
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $beam.Id -Name "$($beam.Label): болты М8 (правая нога)" `
        -U1 $worldXRightCenter -V1 $topBoltV1 -U2 $worldXRightCenter -V2 $topBoltV2 -DepthMm $t
}

# 7.2 Крайние поперечные балки (левая и правая)
$leftBeamId  = $transBeamIds[0].Id
$rightBeamId = $transBeamIds[$TransverseBeamCount - 1].Id
foreach ($beam in @(
    @{ Id = $leftBeamId;  Label = "Левая балка" },
    @{ Id = $rightBeamId; Label = "Правая балка" }
)) {
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $beam.Id -Name "$($beam.Label): болты М8 (передняя нога)" `
        -U1 $worldYFrontCenter -V1 $topBoltV1 -U2 $worldYFrontCenter -V2 $topBoltV2 -DepthMm $t
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $beam.Id -Name "$($beam.Label): болты М8 (задняя нога)" `
        -U1 $worldYBackCenter  -V1 $topBoltV1 -U2 $worldYBackCenter  -V2 $topBoltV2 -DepthMm $t
}

# 7.3 Нижние продольные царги (передняя и задняя)
foreach ($st in @(
    @{ Id = $frontStretcherId; Label = "Передняя царга" },
    @{ Id = $backStretcherId;  Label = "Задняя царга" }
)) {
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $st.Id -Name "$($st.Label): болты М8 (левая нога)" `
        -U1 ($worldXLeftCenter - $lowBoltHalfSpan)  -V1 $lowBoltV `
        -U2 ($worldXLeftCenter + $lowBoltHalfSpan)  -V2 $lowBoltV -DepthMm $t
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $st.Id -Name "$($st.Label): болты М8 (правая нога)" `
        -U1 ($worldXRightCenter - $lowBoltHalfSpan) -V1 $lowBoltV `
        -U2 ($worldXRightCenter + $lowBoltHalfSpan) -V2 $lowBoltV -DepthMm $t
}

# 7.4 Нижние поперечные царги (левая и правая)
foreach ($st in @(
    @{ Id = $leftStretcherId;  Label = "Левая царга" },
    @{ Id = $rightStretcherId; Label = "Правая царга" }
)) {
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $st.Id -Name "$($st.Label): болты М8 (передняя нога)" `
        -U1 ($worldYFrontCenter - $lowBoltHalfSpan) -V1 $lowBoltV `
        -U2 ($worldYFrontCenter + $lowBoltHalfSpan) -V2 $lowBoltV -DepthMm $t
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $st.Id -Name "$($st.Label): болты М8 (задняя нога)" `
        -U1 ($worldYBackCenter - $lowBoltHalfSpan)  -V1 $lowBoltV `
        -U2 ($worldYBackCenter + $lowBoltHalfSpan)  -V2 $lowBoltV -DepthMm $t
}

# 7.5 Ответные отверстия на всех 4 Г-ногах (планки A и B)
foreach ($key in @("FL", "FR", "BL", "BR")) {
    $leg = $legs[$key]
    $legACenterU = if ($leg.ANearOrigin) { $wingCenterFromEnd } else { $LegWidthMm - $wingCenterFromEnd }
    $legBCenterU = if ($leg.BNearOrigin) { $wingCenterFromEnd } else { $LegWidthMm - $wingCenterFromEnd }

    Add-BoltPairDrilling -ProjectId $projectId -PanelId $leg.AId -Name "Нога $($leg.Label) (планка A): верх М8" `
        -U1 $legACenterU -V1 $topBoltZ1 -U2 $legACenterU -V2 $topBoltZ2 -DepthMm $t
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $leg.AId -Name "Нога $($leg.Label) (планка A): низ М8" `
        -U1 ($legACenterU - $lowBoltHalfSpan) -V1 $lowBoltZ `
        -U2 ($legACenterU + $lowBoltHalfSpan) -V2 $lowBoltZ -DepthMm $t

    Add-BoltPairDrilling -ProjectId $projectId -PanelId $leg.BId -Name "Нога $($leg.Label) (планка B): верх М8" `
        -U1 $legBCenterU -V1 $topBoltZ1 -U2 $legBCenterU -V2 $topBoltZ2 -DepthMm $t
    Add-BoltPairDrilling -ProjectId $projectId -PanelId $leg.BId -Name "Нога $($leg.Label) (планка B): низ М8" `
        -U1 ($legBCenterU - $lowBoltHalfSpan) -V1 $lowBoltZ `
        -U2 ($legBCenterU + $lowBoltHalfSpan) -V2 $lowBoltZ -DepthMm $t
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
Write-Host "  Panels:     $totalPanels"
Write-Host "  Cutouts:    $($finalProject.cutouts.Count) (applied: $(($finalProject.cutouts | Where-Object { $_.applied }).Count))"
Write-Host "  Drillings:  $($finalProject.drillings.Count) (applied: $(($finalProject.drillings | Where-Object { $_.applied }).Count))"
Write-Host "  WebUI URL:  $BaseUrl/?project=$projectId"
