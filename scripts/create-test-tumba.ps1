param(
    [string]$BaseUrl = "http://127.0.0.1:43126",
    [string]$ProjectName = "Тестовая тумба (Мастер 32)",
    [bool]$ApplyDrillings = $true
)

$ErrorActionPreference = "Stop"

function Invoke-SuApi {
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

function Add-CabinetPanel {
    param(
        [string]$ProjectId,
        [string]$ContainerId,
        [double]$WidthMm,
        [double]$HeightMm,
        [double]$ThicknessMm
    )
    $before = (Invoke-SuApi -Method GET -Path "/api/projects/$ProjectId").panel_containers |
        Where-Object { $_.id -eq $ContainerId }
    $existingIds = @($before.panels | ForEach-Object { $_.id })

    $res = Invoke-SuApi -Method POST -Path "/api/projects/$ProjectId/panel-containers/$ContainerId/panels" -Body @{
        width_mm     = $WidthMm
        height_mm    = $HeightMm
        thickness_mm = $ThicknessMm
    }
    $newPanel = $res.panel_container.panels | Where-Object { $_.id -notin $existingIds } | Select-Object -Last 1
    if (-not $newPanel) {
        throw "Could not determine newly added panel ID."
    }
    return $newPanel
}

Write-Host "Creating project '$ProjectName' via $BaseUrl..."
$project = Invoke-SuApi -Method POST -Path "/api/projects" -Body @{ name = $ProjectName }
$projectId = $project.id
Write-Host "  Project ID: $projectId"

Write-Host "Creating PanelContainer..."
$containerRes = Invoke-SuApi -Method POST -Path "/api/projects/$projectId/panel-containers" -Body @{
    name      = "Тумба 600x500x720 (Rastex 15 + Шканты)"
    parent_id = $null
}
$containerId = $containerRes.panel_container.id
Write-Host "  Container ID: $containerId"

# 1. Дно: 564 x 500 x 18 at (18, 0, 0)
Write-Host "1/5 Adding bottom panel (564x500x18)..."
$bottom = Add-CabinetPanel -ProjectId $projectId -ContainerId $containerId -WidthMm 564 -HeightMm 500 -ThicknessMm 18
Invoke-SuApi -Method POST -Path "/api/projects/$projectId/panel-containers/$containerId/panels/$($bottom.id)/move" -Body @{
    x_mm = 18; y_mm = 0; z_mm = 0
} | Out-Null
Invoke-SuApi -Method POST -Path "/api/projects/$projectId/panel-containers/$containerId/panels/$($bottom.id)/edges" -Body @{
    edge_front_mm = 2.0; edge_back_mm = $null; edge_left_mm = $null; edge_right_mm = $null
} | Out-Null

# 2. Крышка: 564 x 500 x 18 at (18, 0, 702)
Write-Host "2/5 Adding top panel (564x500x18)..."
$top = Add-CabinetPanel -ProjectId $projectId -ContainerId $containerId -WidthMm 564 -HeightMm 500 -ThicknessMm 18
Invoke-SuApi -Method POST -Path "/api/projects/$projectId/panel-containers/$containerId/panels/$($top.id)/move" -Body @{
    x_mm = 18; y_mm = 0; z_mm = 702
} | Out-Null
Invoke-SuApi -Method POST -Path "/api/projects/$projectId/panel-containers/$containerId/panels/$($top.id)/edges" -Body @{
    edge_front_mm = 2.0; edge_back_mm = $null; edge_left_mm = $null; edge_right_mm = $null
} | Out-Null

# 3. Полка: 564 x 500 x 18 at (18, 0, 351)
Write-Host "3/5 Adding shelf panel (564x500x18)..."
$shelf = Add-CabinetPanel -ProjectId $projectId -ContainerId $containerId -WidthMm 564 -HeightMm 500 -ThicknessMm 18
Invoke-SuApi -Method POST -Path "/api/projects/$projectId/panel-containers/$containerId/panels/$($shelf.id)/move" -Body @{
    x_mm = 18; y_mm = 0; z_mm = 351
} | Out-Null
Invoke-SuApi -Method POST -Path "/api/projects/$projectId/panel-containers/$containerId/panels/$($shelf.id)/edges" -Body @{
    edge_front_mm = 2.0; edge_back_mm = $null; edge_left_mm = $null; edge_right_mm = $null
} | Out-Null

# 4. Левая боковина: 720 x 500 x 18, rotated -90 around Y, origin at (18, 0, 0)
#    Occupies X:[0..18], Y:[0..500], Z:[0..720]. Inner face at X=18 is Face 6 (Низ -Z)
Write-Host "4/5 Adding left side panel (720x500x18)..."
$leftSide = Add-CabinetPanel -ProjectId $projectId -ContainerId $containerId -WidthMm 720 -HeightMm 500 -ThicknessMm 18
Invoke-SuApi -Method POST -Path "/api/projects/$projectId/panel-containers/$containerId/panels/$($leftSide.id)/rotate" -Body @{
    axis = "y"; angle_deg = -90
} | Out-Null
Invoke-SuApi -Method POST -Path "/api/projects/$projectId/panel-containers/$containerId/panels/$($leftSide.id)/move" -Body @{
    x_mm = 18; y_mm = 0; z_mm = 0
} | Out-Null
Invoke-SuApi -Method POST -Path "/api/projects/$projectId/panel-containers/$containerId/panels/$($leftSide.id)/edges" -Body @{
    edge_front_mm = 2.0; edge_back_mm = $null; edge_left_mm = 0.4; edge_right_mm = 0.4
} | Out-Null

# 5. Правая боковина: 720 x 500 x 18, rotated -90 around Y, origin at (600, 0, 0)
#    Occupies X:[582..600], Y:[0..500], Z:[0..720]. Inner face at X=582 is Face 5 (Верх +Z)
Write-Host "5/5 Adding right side panel (720x500x18)..."
$rightSide = Add-CabinetPanel -ProjectId $projectId -ContainerId $containerId -WidthMm 720 -HeightMm 500 -ThicknessMm 18
Invoke-SuApi -Method POST -Path "/api/projects/$projectId/panel-containers/$containerId/panels/$($rightSide.id)/rotate" -Body @{
    axis = "y"; angle_deg = -90
} | Out-Null
Invoke-SuApi -Method POST -Path "/api/projects/$projectId/panel-containers/$containerId/panels/$($rightSide.id)/move" -Body @{
    x_mm = 600; y_mm = 0; z_mm = 0
} | Out-Null
Invoke-SuApi -Method POST -Path "/api/projects/$projectId/panel-containers/$containerId/panels/$($rightSide.id)/edges" -Body @{
    edge_front_mm = 2.0; edge_back_mm = $null; edge_left_mm = 0.4; edge_right_mm = 0.4
} | Out-Null

Write-Host "Adding Master 32 (Hettich Rastex 15 + dowels) drillings to horizontal panels..."
foreach ($hPanel in @(
    @{ Panel = $bottom; Label = "Дно" },
    @{ Panel = $top;    Label = "Крышка" },
    @{ Panel = $shelf;  Label = "Полка" }
)) {
    $panelId = $hPanel.Panel.id
    $lbl = $hPanel.Label

    # Face 6 (Низ): Rastex 15 cam pockets Ø15x13 at 34 mm from В1 (face 3) and В2 (face 4)
    Invoke-SuApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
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
    } | Out-Null

    Invoke-SuApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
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
    } | Out-Null

    # Edge faces 3 (В1) and 4 (В2): Master 32 pair (Rastex 15 entry Ø8x34 at 37 mm + Dowel Ø8x22 at 69 mm)
    Invoke-SuApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
        panel_id          = $panelId
        face_number       = 3
        preset            = "master32_rastex_dowel_edge"
        name              = "${lbl}: Мастер 32 Rastex+шкант (левый торец В1)"
        start_offset_mm   = 37
        end_offset_mm     = 37
        step_mm           = 32
        rastex_first      = $true
        apply_immediately = $ApplyDrillings
    } | Out-Null

    Invoke-SuApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
        panel_id          = $panelId
        face_number       = 4
        preset            = "master32_rastex_dowel_edge"
        name              = "${lbl}: Мастер 32 Rastex+шкант (правый торец В2)"
        start_offset_mm   = 37
        end_offset_mm     = 37
        step_mm           = 32
        rastex_first      = $true
        apply_immediately = $ApplyDrillings
    } | Out-Null
}

Write-Host "Adding mating Master 32 drillings (Rastex 15 bolts + dowels + System 32 row) to side walls..."
foreach ($side in @(
    @{ Panel = $leftSide;  Face = 6; Label = "Левая боковина" },
    @{ Panel = $rightSide; Face = 5; Label = "Правая боковина" }
)) {
    $panelId = $side.Panel.id
    $face = $side.Face
    $lbl = $side.Label

    # Bottom joint line (Z = 9 -> 9 mm from В1)
    Invoke-SuApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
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
    } | Out-Null

    # Middle shelf joint line (Z = 360 -> 360 mm from В1)
    Invoke-SuApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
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
    } | Out-Null

    # Top joint line (Z = 711 -> 9 mm from В2)
    Invoke-SuApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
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
    } | Out-Null

    # Master 32 vertical system row (37 mm from front Ш1, step 32 mm, Ø5x12 mm)
    Invoke-SuApi -Method POST -Path "/api/projects/$projectId/drillings" -Body @{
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
    } | Out-Null
}

$finalProject = Invoke-SuApi -Method GET -Path "/api/projects/$projectId"
Write-Host ""
Write-Host "Done! Created '$($finalProject.name)' ($projectId):"
Write-Host "  Panels:    $($finalProject.panel_containers[0].panels.Count)"
Write-Host "  Drillings: $($finalProject.drillings.Count) (applied: $(($finalProject.drillings | Where-Object { $_.applied }).Count))"
Write-Host "  WebUI URL: $BaseUrl/?project=$projectId"