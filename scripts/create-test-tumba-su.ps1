param(
    [string]$BridgeHost = "127.0.0.1",
    [int]$BridgePort = 43125,
    [string]$BaseUrl = "http://127.0.0.1:43126",
    [string]$ProjectName = "Тестовая тумба (SU API, Мастер 32)",
    [bool]$ApplyDrillings = $true
)

$ErrorActionPreference = "Stop"

$Utf8NoBom = New-Object System.Text.UTF8Encoding($false)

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

function Invoke-SuBridge {
    param(
        [hashtable]$Request,
        [string]$SessionToken = $null
    )
    $payload = @{}
    foreach ($key in $Request.Keys) {
        $payload[$key] = $Request[$key]
    }
    if ($SessionToken) {
        $payload["session_token"] = $SessionToken
    }

    $json = $payload | ConvertTo-Json -Depth 12 -Compress
    $bytes = $Utf8NoBom.GetBytes($json + "`n")

    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $client.ReceiveTimeout = 15000
        $client.SendTimeout = 15000
        $client.Connect($BridgeHost, $BridgePort)

        $stream = $client.GetStream()
        $stream.Write($bytes, 0, $bytes.Length)
        $stream.Flush()

        $reader = New-Object System.IO.StreamReader($stream, $Utf8NoBom, $false, 4096, $true)
        try {
            $responseLine = $reader.ReadLine()
        }
        finally {
            $reader.Dispose()
        }
    }
    finally {
        $client.Dispose()
    }

    if ([string]::IsNullOrWhiteSpace($responseLine)) {
        throw "SketchUp bridge closed the connection without a response (command: $($payload['command']))."
    }

    $response = $responseLine | ConvertFrom-Json
    if (-not $response.ok) {
        throw "SketchUp bridge command '$($payload['command'])' failed: $($response.error)"
    }
    return $response
}

function Add-SuPanel {
    param(
        [string]$SessionToken,
        [string]$ContainerId,
        [double]$WidthMm,
        [double]$HeightMm,
        [double]$ThicknessMm,
        [double]$XMm = 0,
        [double]$YMm = 0,
        [double]$ZMm = 0
    )
    $res = Invoke-SuBridge -SessionToken $SessionToken -Request @{
        command      = "add_panel"
        container_id = $ContainerId
        width_mm     = $WidthMm
        height_mm    = $HeightMm
        thickness_mm = $ThicknessMm
        x_mm         = $XMm
        y_mm         = $YMm
        z_mm         = $ZMm
    }
    return $res.object
}

function Update-SuObject {
    param(
        [string]$SessionToken,
        [string]$ObjectId,
        [hashtable]$Properties
    )
    $res = Invoke-SuBridge -SessionToken $SessionToken -Request @{
        command    = "update_object"
        id         = $ObjectId
        properties = $Properties
    }
    return $res.object
}

function Rotate-SuPanel {
    param(
        [string]$SessionToken,
        [string]$PanelId,
        [string]$Axis,
        [double]$AngleDeg = 90
    )
    $res = Invoke-SuBridge -SessionToken $SessionToken -Request @{
        command   = "rotate_panel"
        id        = $PanelId
        axis      = $Axis
        angle_deg = $AngleDeg
    }
    return $res.object
}

Write-Host "Creating project '$ProjectName' via Web API ($BaseUrl)..."
$project = Invoke-WebApi -Method POST -Path "/api/projects" -Body @{ name = $ProjectName }
$projectId = $project.id
Write-Host "  Project ID: $projectId"

Write-Host "Opening SketchUp plugin bridge session (${BridgeHost}:${BridgePort})..."
$sessionRes = Invoke-SuBridge -Request @{ command = "open_session" }
$sessionToken = $sessionRes.session_token

try {
    Write-Host "Creating PanelContainer via SU plugin API..."
    $containerRes = Invoke-SuBridge -SessionToken $sessionToken -Request @{
        command      = "create_project_panel_container"
        project_id   = $projectId
        project_name = $ProjectName
        name         = "Тумба 600x500x720 (Rastex 15 + Шканты)"
    }
    $containerId = $containerRes.object.id
    Write-Host "  Container ID: $containerId"

    # 1. Дно: 564 x 500 x 18 at (18, 0, 0)
    Write-Host "1/5 Adding bottom panel (564x500x18)..."
    $bottom = Add-SuPanel -SessionToken $sessionToken -ContainerId $containerId `
        -WidthMm 564 -HeightMm 500 -ThicknessMm 18 -XMm 18 -YMm 0 -ZMm 0
    Update-SuObject -SessionToken $sessionToken -ObjectId $bottom.id -Properties @{
        faces = @( @{ number = 1; edge_mm = 2.0 } )
    } | Out-Null

    # 2. Крышка: 564 x 500 x 18 at (18, 0, 702)
    Write-Host "2/5 Adding top panel (564x500x18)..."
    $top = Add-SuPanel -SessionToken $sessionToken -ContainerId $containerId `
        -WidthMm 564 -HeightMm 500 -ThicknessMm 18 -XMm 18 -YMm 0 -ZMm 702
    Update-SuObject -SessionToken $sessionToken -ObjectId $top.id -Properties @{
        faces = @( @{ number = 1; edge_mm = 2.0 } )
    } | Out-Null

    # 3. Полка: 564 x 500 x 18 at (18, 0, 351)
    Write-Host "3/5 Adding shelf panel (564x500x18)..."
    $shelf = Add-SuPanel -SessionToken $sessionToken -ContainerId $containerId `
        -WidthMm 564 -HeightMm 500 -ThicknessMm 18 -XMm 18 -YMm 0 -ZMm 351
    Update-SuObject -SessionToken $sessionToken -ObjectId $shelf.id -Properties @{
        faces = @( @{ number = 1; edge_mm = 2.0 } )
    } | Out-Null

    # 4. Левая боковина: 720 x 500 x 18, rotated -90 around Y, origin at (18, 0, 0)
    #    Occupies X:[0..18], Y:[0..500], Z:[0..720]. Inner face at X=18 is Face 6 (Низ -Z)
    Write-Host "4/5 Adding left side panel (720x500x18)..."
    $leftSide = Add-SuPanel -SessionToken $sessionToken -ContainerId $containerId `
        -WidthMm 720 -HeightMm 500 -ThicknessMm 18
    Rotate-SuPanel -SessionToken $sessionToken -PanelId $leftSide.id -Axis "y" -AngleDeg -90 | Out-Null
    Update-SuObject -SessionToken $sessionToken -ObjectId $leftSide.id -Properties @{
        x_mm  = 18
        y_mm  = 0
        z_mm  = 0
        faces = @(
            @{ number = 1; edge_mm = 2.0 }
            @{ number = 3; edge_mm = 0.4 }
            @{ number = 4; edge_mm = 0.4 }
        )
    } | Out-Null

    # 5. Правая боковина: 720 x 500 x 18, rotated -90 around Y, origin at (600, 0, 0)
    #    Occupies X:[582..600], Y:[0..500], Z:[0..720]. Inner face at X=582 is Face 5 (Верх +Z)
    Write-Host "5/5 Adding right side panel (720x500x18)..."
    $rightSide = Add-SuPanel -SessionToken $sessionToken -ContainerId $containerId `
        -WidthMm 720 -HeightMm 500 -ThicknessMm 18
    Rotate-SuPanel -SessionToken $sessionToken -PanelId $rightSide.id -Axis "y" -AngleDeg -90 | Out-Null
    Update-SuObject -SessionToken $sessionToken -ObjectId $rightSide.id -Properties @{
        x_mm  = 600
        y_mm  = 0
        z_mm  = 0
        faces = @(
            @{ number = 1; edge_mm = 2.0 }
            @{ number = 3; edge_mm = 0.4 }
            @{ number = 4; edge_mm = 0.4 }
        )
    } | Out-Null
}
finally {
    if ($sessionToken) {
        try {
            Invoke-SuBridge -SessionToken $sessionToken -Request @{ command = "close_session" } | Out-Null
        }
        catch {
            Write-Warning "Could not close SketchUp bridge session cleanly: $_"
        }
    }
}

Write-Host "Saving SketchUp model state into C# server before adding drillings..."
Invoke-WebApi -Method POST -Path "/api/projects/$projectId/save" | Out-Null

Write-Host "Adding Master 32 (Hettich Rastex 15 + dowels) drillings to horizontal panels via Web API..."
foreach ($hPanel in @(
    @{ Panel = $bottom; Label = "Дно" },
    @{ Panel = $top;    Label = "Крышка" },
    @{ Panel = $shelf;  Label = "Полка" }
)) {
    $panelId = $hPanel.Panel.id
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
    } | Out-Null
}

Write-Host "Adding mating Master 32 drillings (Rastex 15 bolts + dowels + System 32 row) to side walls via Web API..."
foreach ($side in @(
    @{ Panel = $leftSide;  Face = 6; Label = "Левая боковина" },
    @{ Panel = $rightSide; Face = 5; Label = "Правая боковина" }
)) {
    $panelId = $side.Panel.id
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
    } | Out-Null
}

$finalProject = Invoke-WebApi -Method GET -Path "/api/projects/$projectId"
Write-Host ""
Write-Host "Done! Created '$($finalProject.name)' ($projectId):"
Write-Host "  Panels:    $($finalProject.panel_containers[0].panels.Count)"
Write-Host "  Drillings: $($finalProject.drillings.Count) (applied: $(($finalProject.drillings | Where-Object { $_.applied }).Count))"
Write-Host "  WebUI URL: $BaseUrl/?project=$projectId"
