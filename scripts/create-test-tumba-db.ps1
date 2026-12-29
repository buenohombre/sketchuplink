param(
    [string]$BaseUrl = "http://127.0.0.1:43126",
    [string]$ProjectName = "Тестовая тумба (DB only, Мастер 32)",
    [bool]$ApplyDrillings = $true,
    [string]$ContainerColor = "#5B9BD5",
    [switch]$LoadToSketchup
)

$ErrorActionPreference = "Stop"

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
# Identity (no rotation) or rotated around Y by -90 degrees (local X -> +Z, local Y -> +Y, local Z -> -X).
function New-Transformation {
    param(
        [double]$XMm = 0,
        [double]$YMm = 0,
        [double]$ZMm = 0,
        [double]$RotateYDeg = 0
    )
    $tx = [Math]::Round($XMm / $MmPerInch, 10)
    $ty = [Math]::Round($YMm / $MmPerInch, 10)
    $tz = [Math]::Round($ZMm / $MmPerInch, 10)

    if ($RotateYDeg -eq 0) {
        return @(
            1.0, 0.0, 0.0, 0.0,
            0.0, 1.0, 0.0, 0.0,
            0.0, 0.0, 1.0, 0.0,
            $tx, $ty, $tz, 1.0
        )
    }

    $rad = $RotateYDeg * [Math]::PI / 180.0
    $c = [Math]::Round([Math]::Cos($rad), 10)
    $s = [Math]::Round([Math]::Sin($rad), 10)
    # Column-major R_y(theta): col0=(cos, 0, -sin, 0), col1=(0, 1, 0, 0), col2=(sin, 0, cos, 0)
    return @(
        $c,   0.0, (-$s), 0.0,
        0.0,  1.0, 0.0,   0.0,
        $s,   0.0, $c,    0.0,
        $tx,  $ty, $tz,   1.0
    )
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

Write-Host "Creating project '$ProjectName' in DB via $BaseUrl..."
$project = Invoke-WebApi -Method POST -Path "/api/projects" -Body @{ name = $ProjectName }
$projectId = $project.id
Write-Host "  Project ID: $projectId"

$containerId = New-ShortId -Prefix "panel-container"
$bottomId    = New-ShortId -Prefix "panel"
$topId       = New-ShortId -Prefix "panel"
$shelfId     = New-ShortId -Prefix "panel"
$leftSideId  = New-ShortId -Prefix "panel"
$rightSideId = New-ShortId -Prefix "panel"

Write-Host "Creating PanelContainer and 5 panels directly in DB (single batch, no SU bridge)..."
$changes = @(
    @{
        type           = "panel_container"
        id             = $containerId
        project_id     = $projectId
        container_id   = $null
        name           = "Тумба 600x500x720 (Rastex 15 + Шканты)"
        color          = $ContainerColor
        transformation = New-Transformation -XMm 0 -YMm 0 -ZMm 0
    },
    # 1. Дно: 564 x 500 x 18 at (18, 0, 0)
    @{
        type           = "panel"
        id             = $bottomId
        project_id     = $projectId
        container_id   = $containerId
        width_mm       = 564
        height_mm      = 500
        thickness_mm   = 18
        x_mm           = 18
        y_mm           = 0
        z_mm           = 0
        transformation = New-Transformation -XMm 18 -YMm 0 -ZMm 0
        faces          = New-PanelFaces @{ 1 = 2.0 }
    },
    # 2. Крышка: 564 x 500 x 18 at (18, 0, 702)
    @{
        type           = "panel"
        id             = $topId
        project_id     = $projectId
        container_id   = $containerId
        width_mm       = 564
        height_mm      = 500
        thickness_mm   = 18
        x_mm           = 18
        y_mm           = 0
        z_mm           = 702
        transformation = New-Transformation -XMm 18 -YMm 0 -ZMm 702
        faces          = New-PanelFaces @{ 1 = 2.0 }
    },
    # 3. Полка: 564 x 500 x 18 at (18, 0, 351)
    @{
        type           = "panel"
        id             = $shelfId
        project_id     = $projectId
        container_id   = $containerId
        width_mm       = 564
        height_mm      = 500
        thickness_mm   = 18
        x_mm           = 18
        y_mm           = 0
        z_mm           = 351
        transformation = New-Transformation -XMm 18 -YMm 0 -ZMm 351
        faces          = New-PanelFaces @{ 1 = 2.0 }
    },
    # 4. Левая боковина: 720 x 500 x 18, rotated -90 around Y, origin at (18, 0, 0)
    #    Occupies X:[0..18], Y:[0..500], Z:[0..720]. Inner face at X=18 is Face 6 (Низ -Z)
    @{
        type           = "panel"
        id             = $leftSideId
        project_id     = $projectId
        container_id   = $containerId
        width_mm       = 720
        height_mm      = 500
        thickness_mm   = 18
        x_mm           = 18
        y_mm           = 0
        z_mm           = 0
        transformation = New-Transformation -XMm 18 -YMm 0 -ZMm 0 -RotateYDeg -90
        faces          = New-PanelFaces @{ 1 = 2.0; 3 = 0.4; 4 = 0.4 }
    },
    # 5. Правая боковина: 720 x 500 x 18, rotated -90 around Y, origin at (600, 0, 0)
    #    Occupies X:[582..600], Y:[0..500], Z:[0..720]. Inner face at X=582 is Face 5 (Верх +Z)
    @{
        type           = "panel"
        id             = $rightSideId
        project_id     = $projectId
        container_id   = $containerId
        width_mm       = 720
        height_mm      = 500
        thickness_mm   = 18
        x_mm           = 600
        y_mm           = 0
        z_mm           = 0
        transformation = New-Transformation -XMm 600 -YMm 0 -ZMm 0 -RotateYDeg -90
        faces          = New-PanelFaces @{ 1 = 2.0; 3 = 0.4; 4 = 0.4 }
    }
)

$batchRes = Invoke-WebApi -Method POST -Path "/api/sketchup/changes" -Body @{ changes = $changes }
if ($batchRes.skipped.Count -gt 0) {
    throw "Some objects were skipped by /api/sketchup/changes: $($batchRes.skipped -join ', ')"
}
Write-Host "  Container ID: $containerId (panels added: $($batchRes.changes.panels_added))"

Write-Host "Adding Master 32 (Hettich Rastex 15 + dowels) drillings to horizontal panels (DB only, sync_sketchup=false)..."
foreach ($hPanel in @(
    @{ PanelId = $bottomId; Label = "Дно" },
    @{ PanelId = $topId;    Label = "Крышка" },
    @{ PanelId = $shelfId;  Label = "Полка" }
)) {
    $panelId = $hPanel.PanelId
    $lbl = $hPanel.Label

    # Face 6 (Низ): Rastex 15 cam pockets Ø15x13 at 34 mm from В1 (face 3) and В2 (face 4)
    Invoke-WebApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
        panel_id          = $panelId
        face_number       = 6
        preset            = "rastex15_cam"
        name              = "${lbl}: Rastex 15 чашки слева (от В1)"
        reference_edge    = 3
        edge_offset_mm    = 34
        start_offset_mm   = 37
        end_offset_mm     = 37
        step_mm           = 32
        apply_immediately = $ApplyDrillings
        sync_sketchup     = $false
    } | Out-Null

    Invoke-WebApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
        panel_id          = $panelId
        face_number       = 6
        preset            = "rastex15_cam"
        name              = "${lbl}: Rastex 15 чашки справа (от В2)"
        reference_edge    = 4
        edge_offset_mm    = 34
        start_offset_mm   = 37
        end_offset_mm     = 37
        step_mm           = 32
        apply_immediately = $ApplyDrillings
        sync_sketchup     = $false
    } | Out-Null

    # Edge faces 3 (В1) and 4 (В2): Master 32 pair (Rastex 15 entry Ø8x34 at 37 mm + Dowel Ø8x22 at 69 mm)
    Invoke-WebApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
        panel_id          = $panelId
        face_number       = 3
        preset            = "master32_rastex_dowel_edge"
        name              = "${lbl}: Мастер 32 Rastex+шкант (левый торец В1)"
        start_offset_mm   = 37
        end_offset_mm     = 37
        step_mm           = 32
        rastex_first      = $true
        apply_immediately = $ApplyDrillings
        sync_sketchup     = $false
    } | Out-Null

    Invoke-WebApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
        panel_id          = $panelId
        face_number       = 4
        preset            = "master32_rastex_dowel_edge"
        name              = "${lbl}: Мастер 32 Rastex+шкант (правый торец В2)"
        start_offset_mm   = 37
        end_offset_mm     = 37
        step_mm           = 32
        rastex_first      = $true
        apply_immediately = $ApplyDrillings
        sync_sketchup     = $false
    } | Out-Null
}

Write-Host "Adding mating Master 32 drillings (Rastex 15 bolts + dowels + System 32 row) to side walls (DB only, sync_sketchup=false)..."
foreach ($side in @(
    @{ PanelId = $leftSideId;  Face = 6; Label = "Левая боковина" },
    @{ PanelId = $rightSideId; Face = 5; Label = "Правая боковина" }
)) {
    $panelId = $side.PanelId
    $face = $side.Face
    $lbl = $side.Label

    # Bottom joint line (Z = 9 -> 9 mm from В1)
    Invoke-WebApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
        panel_id          = $panelId
        face_number       = $face
        preset            = "master32_rastex_dowel_face"
        name              = "${lbl}: ответная под Дно (шток+шкант)"
        reference_edge    = 3
        edge_offset_mm    = 9
        start_offset_mm   = 37
        end_offset_mm     = 37
        step_mm           = 32
        rastex_first      = $true
        apply_immediately = $ApplyDrillings
        sync_sketchup     = $false
    } | Out-Null

    # Middle shelf joint line (Z = 360 -> 360 mm from В1)
    Invoke-WebApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
        panel_id          = $panelId
        face_number       = $face
        preset            = "master32_rastex_dowel_face"
        name              = "${lbl}: ответная под Полку (шток+шкант)"
        reference_edge    = 3
        edge_offset_mm    = 360
        start_offset_mm   = 37
        end_offset_mm     = 37
        step_mm           = 32
        rastex_first      = $true
        apply_immediately = $ApplyDrillings
        sync_sketchup     = $false
    } | Out-Null

    # Top joint line (Z = 711 -> 9 mm from В2)
    Invoke-WebApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
        panel_id          = $panelId
        face_number       = $face
        preset            = "master32_rastex_dowel_face"
        name              = "${lbl}: ответная под Крышку (шток+шкант)"
        reference_edge    = 4
        edge_offset_mm    = 9
        start_offset_mm   = 37
        end_offset_mm     = 37
        step_mm           = 32
        rastex_first      = $true
        apply_immediately = $ApplyDrillings
        sync_sketchup     = $false
    } | Out-Null

    # Master 32 vertical system row (37 mm from front Ш1, step 32 mm, Ø5x12 mm)
    Invoke-WebApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
        panel_id          = $panelId
        face_number       = $face
        preset            = "master32_row"
        name              = "${lbl}: ряд Мастер 32 (37 мм от Ш1, шаг 32)"
        reference_edge    = 1
        edge_offset_mm    = 37
        start_offset_mm   = 160
        end_offset_mm     = 160
        step_mm           = 32
        diameter_mm       = 5
        depth_mm          = 12
        apply_immediately = $ApplyDrillings
        sync_sketchup     = $false
    } | Out-Null
}

if ($LoadToSketchup) {
    Write-Host "Loading project into SketchUp in one batch..."
    Invoke-WebApi -Method POST -Path "/api/projects/$projectId/load" | Out-Null
}

$finalProject = Invoke-WebApi -Method GET -Path "/api/projects/$projectId"
Write-Host ""
Write-Host "Done! Created '$($finalProject.name)' ($projectId):"
Write-Host "  Panels:    $($finalProject.panel_containers[0].panels.Count)"
Write-Host "  Drillings: $($finalProject.drillings.Count) (applied: $(($finalProject.drillings | Where-Object { $_.applied }).Count))"
Write-Host "  WebUI URL: $BaseUrl/?project=$projectId"
