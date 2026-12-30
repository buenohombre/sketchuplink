param(
    [string]$BaseUrl = "http://127.0.0.1:43126",
    [string]$ProjectName = "Ячеистый верстак 1200x750x850 (1 лист фанеры 15мм)",
    [int]$LengthMm = 1200,
    [int]$WidthMm = 750,
    [int]$HeightMm = 850,
    [int]$ThicknessMm = 15,
    [int]$BeamHeightMm = 150,
    [int]$StretcherHeightMm = 75,
    [int]$StretcherZMm = 150,
    [int]$LegWidthMm = 105,
    [int]$LongitudinalBeamCount = 3,
    [int]$TransverseBeamCount = 5,
    [int]$MiddleJointSegments = 6,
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

function Assert-IntegerMm {
    param(
        [double]$Value,
        [string]$Label
    )
    if ([Math]::Abs($Value - [Math]::Round($Value)) -gt 1e-9) {
        throw "Expected whole integer mm for '$Label', got $Value."
    }
    return [int][Math]::Round($Value)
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
        width_mm       = $Width
        height_mm      = $Height
        thickness_mm   = $Thickness
        x_mm           = $XMm
        y_mm           = $YMm
        z_mm           = $ZMm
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
    $validatedShapes = @(
        foreach ($s in $Shapes) {
            @{
                kind        = "rect"
                u_mm        = Assert-IntegerMm -Value $s.u_mm        -Label "$Name.u_mm"
                v_mm        = Assert-IntegerMm -Value $s.v_mm        -Label "$Name.v_mm"
                width_u_mm  = Assert-IntegerMm -Value $s.width_u_mm  -Label "$Name.width_u_mm"
                height_v_mm = Assert-IntegerMm -Value $s.height_v_mm -Label "$Name.height_v_mm"
            }
        }
    )
    Invoke-WebApi -Method POST -Path "/api/projects/$ProjectId/cutouts" -Body @{
        panel_id          = $PanelId
        face_number       = 5
        reference_edge    = $ReferenceEdge
        preset            = "custom"
        name              = $Name
        shapes            = $validatedShapes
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
        [int]$DiameterMm = 9,
        [int]$DepthMm = 15
    )
    $iu1 = Assert-IntegerMm -Value $U1         -Label "$Name.U1"
    $iv1 = Assert-IntegerMm -Value $V1         -Label "$Name.V1"
    $iu2 = Assert-IntegerMm -Value $U2         -Label "$Name.U2"
    $iv2 = Assert-IntegerMm -Value $V2         -Label "$Name.V2"
    $id  = Assert-IntegerMm -Value $DiameterMm -Label "$Name.DiameterMm"
    $idp = Assert-IntegerMm -Value $DepthMm    -Label "$Name.DepthMm"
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

# Derived geometry (все 20 панелей: ноги 8×105×850, балки 3×1200×150 + 5×750×150, царги 2×1200×75 + 2×750×75)
# Все координаты и размеры вырезов/отверстий вычисляются строго в целых миллиметрах.
$t                  = $ThicknessMm
$topZ               = $HeightMm - $BeamHeightMm                       # 700
$beamLowHalf        = [int][Math]::Floor($BeamHeightMm / 2.0)         # 75
$beamHighHalf       = $BeamHeightMm - $beamLowHalf                    # 75
$stretcherTopZ      = $StretcherZMm + $StretcherHeightMm              # 225
$stretcherLowHalf   = [int][Math]::Floor($StretcherHeightMm / 2.0)    # 37
$stretcherHighHalf  = $StretcherHeightMm - $stretcherLowHalf          # 38 (37 + 38 = 75, целые мм)
$stretcherMidZ      = $StretcherZMm + $stretcherLowHalf               # 187
$footHalf           = [int][Math]::Floor($StretcherZMm / 2.0)         # 75
$middleSpan         = $topZ - $stretcherTopZ                          # 475
$cellCount          = ($LongitudinalBeamCount - 1) * ($TransverseBeamCount - 1)

# Целочисленные границы сегментов шип-паз средней стойки ноги [stretcherTopZ..topZ]
$middleJointBounds = @()
for ($seg = 0; $seg -le $MiddleJointSegments; $seg++) {
    $middleJointBounds += [int][Math]::Round($stretcherTopZ + $middleSpan * $seg / $MiddleJointSegments)
}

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
    $y0 = [int][Math]::Round($t + ($WidthMm - 3 * $t) * $i / ($LongitudinalBeamCount - 1))
    $changes.Add((New-PanelChange `
        -Id $id -ProjectId $projectId -ContainerId $gridContainerId `
        -Width $LengthMm -Height $BeamHeightMm -Thickness $t `
        -XMm 0 -YMm ($y0 + $t) -ZMm $topZ -Orientation "AlongX"))
    $longBeamIds += @{ Id = $id; Index = $i; Y0 = $y0 }
}

$transBeamIds = @()
for ($i = 0; $i -lt $TransverseBeamCount; $i++) {
    $id = New-ShortId -Prefix "panel"
    $x0 = [int][Math]::Round($t + ($LengthMm - 3 * $t) * $i / ($TransverseBeamCount - 1))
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

    $shapes = @()
    if ($isOuter) {
        # Левый угол: нога B [0..t] + левая поперечина [t..2t]
        $shapes += @{ kind = "rect"; u_mm = 0; v_mm = $beamLowHalf; width_u_mm = (2 * $t); height_v_mm = $beamHighHalf }
        # Внутренние поперечины
        for ($k = 1; $k -lt ($TransverseBeamCount - 1); $k++) {
            $shapes += @{ kind = "rect"; u_mm = $transBeamIds[$k].X0; v_mm = $beamLowHalf; width_u_mm = $t; height_v_mm = $beamHighHalf }
        }
        # Правый угол: правая поперечина [L-2t..L-t] + нога B [L-t..L]
        $shapes += @{ kind = "rect"; u_mm = ($LengthMm - 2 * $t); v_mm = $beamLowHalf; width_u_mm = (2 * $t); height_v_mm = $beamHighHalf }

        Add-RectCutout -ProjectId $projectId -PanelId $b.Id -ReferenceEdge 2 `
            -Name "Продольная балка ($posLabel): пазы в полдерева и замки ног" -Shapes $shapes
    }
    else {
        # Все поперечины по точным целочисленным координатам X0 (выступающие шипы t на торцах)
        for ($k = 0; $k -lt $TransverseBeamCount; $k++) {
            $shapes += @{ kind = "rect"; u_mm = $transBeamIds[$k].X0; v_mm = $beamLowHalf; width_u_mm = $t; height_v_mm = $beamHighHalf }
        }

        Add-RectCutout -ProjectId $projectId -PanelId $b.Id -ReferenceEdge 2 `
            -Name "Продольная балка ($posLabel): пазы в полдерева (${TransverseBeamCount}× ${t}×${beamHighHalf})" -Shapes $shapes
    }

    if ($AddBattenNotches) {
        $battenShapes = @()
        for ($bay = 0; $bay -lt ($TransverseBeamCount - 1); $bay++) {
            $bayStart = $transBeamIds[$bay].X0 + $t
            $bayEnd   = $transBeamIds[$bay + 1].X0
            $uStart   = [int][Math]::Round(($bayStart + $bayEnd - $BattenWidthMm) / 2.0)
            $battenShapes += @{
                kind        = "rect"
                u_mm        = $uStart
                v_mm        = ($BeamHeightMm - $BattenDepthMm)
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

    $shapes = @()
    if ($isOuter) {
        # Передний угол: нога A [0..t] + передняя продольная [t..2t]
        $shapes += @{ kind = "rect"; u_mm = 0; v_mm = 0; width_u_mm = (2 * $t); height_v_mm = $beamLowHalf }
        # Внутренние продольные
        for ($k = 1; $k -lt ($LongitudinalBeamCount - 1); $k++) {
            $shapes += @{ kind = "rect"; u_mm = $longBeamIds[$k].Y0; v_mm = 0; width_u_mm = $t; height_v_mm = $beamLowHalf }
        }
        # Задний угол: задняя продольная [W-2t..W-t] + нога A [W-t..W]
        $shapes += @{ kind = "rect"; u_mm = ($WidthMm - 2 * $t); v_mm = 0; width_u_mm = (2 * $t); height_v_mm = $beamLowHalf }

        Add-RectCutout -ProjectId $projectId -PanelId $b.Id -ReferenceEdge 1 `
            -Name "Поперечная балка ($posLabel): пазы в полдерева и замки ног" -Shapes $shapes
    }
    else {
        # Все продольные балки по точным целочисленным координатам Y0 (выступающие шипы t на торцах)
        for ($k = 0; $k -lt $LongitudinalBeamCount; $k++) {
            $shapes += @{ kind = "rect"; u_mm = $longBeamIds[$k].Y0; v_mm = 0; width_u_mm = $t; height_v_mm = $beamLowHalf }
        }

        Add-RectCutout -ProjectId $projectId -PanelId $b.Id -ReferenceEdge 1 `
            -Name "Поперечная балка ($posLabel): пазы в полдерева (${LongitudinalBeamCount}× ${t}×${beamLowHalf})" -Shapes $shapes
    }

    if ($AddBattenNotches) {
        $battenShapes = @()
        for ($bay = 0; $bay -lt ($LongitudinalBeamCount - 1); $bay++) {
            $bayStart = $longBeamIds[$bay].Y0 + $t
            $bayEnd   = $longBeamIds[$bay + 1].Y0
            $uStart   = [int][Math]::Round(($bayStart + $bayEnd - $BattenWidthMm) / 2.0)
            $battenShapes += @{
                kind        = "rect"
                u_mm        = $uStart
                v_mm        = ($BeamHeightMm - $BattenDepthMm)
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
        -Name "$($st.Label): угловые выпилы в полдерева (${t}×2 × ${stretcherHighHalf})" -Shapes @(
            @{ kind = "rect"; u_mm = 0;                    v_mm = $stretcherLowHalf; width_u_mm = (2 * $t); height_v_mm = $stretcherHighHalf }
            @{ kind = "rect"; u_mm = ($LengthMm - 2 * $t); v_mm = $stretcherLowHalf; width_u_mm = (2 * $t); height_v_mm = $stretcherHighHalf }
        )
}

foreach ($st in @(
    @{ Id = $leftStretcherId;  Label = "Левая царга" },
    @{ Id = $rightStretcherId; Label = "Правая царга" }
)) {
    Add-RectCutout -ProjectId $projectId -PanelId $st.Id -ReferenceEdge 1 `
        -Name "$($st.Label): угловые выпилы в полдерева (${t}×2 × ${stretcherLowHalf})" -Shapes @(
            @{ kind = "rect"; u_mm = 0;                   v_mm = 0; width_u_mm = (2 * $t); height_v_mm = $stretcherLowHalf }
            @{ kind = "rect"; u_mm = ($WidthMm - 2 * $t); v_mm = 0; width_u_mm = (2 * $t); height_v_mm = $stretcherLowHalf }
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
        param([int]$DepthU, [int]$VStart, [int]$VEnd)
        $hv = $VEnd - $VStart
        $u0 = if ($NearOrigin) { 0 } else { $LegWidthMm - $DepthU }
        return @{
            kind        = "rect"
            u_mm        = $u0
            v_mm        = $VStart
            width_u_mm  = $DepthU
            height_v_mm = $hv
        }
    }

    if ($PlankKind -eq "A") {
        # Планка A (вдоль X):
        # 1. Нижняя часть ноги [0..StretcherZ]: [0..footHalf] шип, [footHalf..StretcherZ] паз
        $shapes += (& $addCut $t $footHalf $StretcherZMm)
        # 2. Зона нижней царги: [StretcherZ..stretcherMidZ] опора, [stretcherMidZ..stretcherTopZ] выпил 2*t под поперечную царгу + шип B
        $shapes += (& $addCut (2 * $t) $stretcherMidZ $stretcherTopZ)
        # 3. Средняя стойка [stretcherTopZ..topZ]: нечётные сегменты (1, 3, 5, ...) — пазы
        for ($seg = 1; $seg -lt $MiddleJointSegments; $seg += 2) {
            $shapes += (& $addCut $t $middleJointBounds[$seg] $middleJointBounds[$seg + 1])
        }
        # 4. Зона верхней балки: [topZ..topZ+beamLowHalf] опора, [topZ+beamLowHalf..HeightMm] выпил 2*t под поперечную балку + шип B
        $shapes += (& $addCut (2 * $t) ($topZ + $beamLowHalf) $HeightMm)
    }
    else {
        # Планка B (вдоль Y) — строго в противофазе к планке A:
        # 1. Нижняя часть ноги: [0..footHalf] паз, [footHalf..StretcherZ] шип
        $shapes += (& $addCut $t 0 $footHalf)
        # 2. Зона нижней царги: [StretcherZ..stretcherMidZ] выпил 2*t под продольную царгу + шип A, [stretcherMidZ..stretcherTopZ] замок сверху
        $shapes += (& $addCut (2 * $t) $StretcherZMm $stretcherMidZ)
        # 3. Средняя стойка [stretcherTopZ..topZ]: чётные сегменты (0, 2, 4, ...) — пазы
        for ($seg = 0; $seg -lt $MiddleJointSegments; $seg += 2) {
            $shapes += (& $addCut $t $middleJointBounds[$seg] $middleJointBounds[$seg + 1])
        }
        # 4. Зона верхней балки: [topZ..topZ+beamLowHalf] выпил 2*t под продольную балку + шип A, [topZ+beamLowHalf..HeightMm] замок сверху
        $shapes += (& $addCut (2 * $t) $topZ ($topZ + $beamLowHalf))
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
# 7. Сквозная присадка под болты М8 / барашки (Ø9 мм) на свободном крыле ноги
#    (зона [2*t .. LegWidthMm] — полностью сплошная и на ноге, и на балке/царге;
#    все координаты и диаметры — строго в целых миллиметрах)
# ---------------------------------------------------------------------------
Write-Host "Adding M8 (Ø9mm) through-bolt drillings for legs, outer beams and stretchers (DB only, sync_sketchup=false)..."

$clearWingWidth    = $LegWidthMm - 2 * $t                                                     # 75 мм
$wingCenterFromEnd = [int](2 * $t + [Math]::Round($clearWingWidth / 2.0, [MidpointRounding]::AwayFromZero)) # 68 мм от внешнего угла
$worldXLeftCenter  = $wingCenterFromEnd                                                       # 68
$worldXRightCenter = $LengthMm - $wingCenterFromEnd                                           # 1132
$worldYFrontCenter = $wingCenterFromEnd                                                       # 68
$worldYBackCenter  = $WidthMm - $wingCenterFromEnd                                            # 682

# Верхний узел: 2 болта вертикально по оси крыла ноги (симметрично по целым мм)
$topBoltV1 = [int][Math]::Round($BeamHeightMm * 0.25, [MidpointRounding]::AwayFromZero)       # 38
$topBoltV2 = $BeamHeightMm - $topBoltV1                                                       # 112
$topBoltZ1 = $topZ + $topBoltV1                                                               # 738
$topBoltZ2 = $topZ + $topBoltV2                                                               # 812

# Нижний узел (царги): 2 болта горизонтально (шаг 32 мм: ±16 мм, целые мм)
$lowBoltHalfSpan = [int][Math]::Min(16, [Math]::Floor(($clearWingWidth - 20) / 2.0))          # ±16 мм
$lowBoltV        = [int][Math]::Round($StretcherHeightMm / 2.0, [MidpointRounding]::AwayFromZero) # 38
$lowBoltZ        = $StretcherZMm + $lowBoltV                                                  # 188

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
