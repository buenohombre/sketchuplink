[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [ValidateSet(
        "status",
        "projects",
        "list",
        "get",
        "selected",
        "add-container",
        "add-panel",
        "update",
        "rotate",
        "move-to-container",
        "copy-container",
        "select",
        "visibility",
        "delete",
        "load-project",
        "unload-project",
        "raw",
        "batch"
    )]
    [string]$Action,

    # Project selection (accepts project ID like "project-..." or exact project name)
    [string]$Project,
    [string]$ProjectId,
    [string]$ProjectName,

    # Target object / container IDs
    [string]$Id,
    [string]$ContainerId,
    [string]$ParentId,

    # Container / panel properties (whole millimeters)
    [string]$Name,
    [string]$Color,
    [Nullable[int]]$WidthMm,
    [Nullable[int]]$HeightMm,
    [Nullable[int]]$ThicknessMm,
    [Nullable[int]]$XMm,
    [Nullable[int]]$YMm,
    [Nullable[int]]$ZMm,

    # Rotate / visibility options
    [ValidateSet("x", "y", "z")]
    [string]$Axis = "z",
    [int]$AngleDeg = 90,
    [Nullable[bool]]$Visible,

    # Raw / batch / custom update JSON payloads
    [string]$Command,
    [string]$ParamsJson,
    [string]$PropertiesJson,
    [string]$BatchJson,
    [string]$BatchFile,

    # Connection settings
    [string]$BridgeHost = "127.0.0.1",
    [int]$BridgePort = 43125,
    [string]$ApiBaseUrl = "http://127.0.0.1:43126",
    [int]$TimeoutMs = 10000,
    [int]$SyncWaitMs = 0
)

$ErrorActionPreference = "Stop"

function Convert-PsObjectToHashtable {
    param([object]$InputObject)
    if ($null -eq $InputObject) { return $null }
    if ($InputObject -is [System.Collections.IDictionary]) {
        $map = [ordered]@{}
        foreach ($key in $InputObject.Keys) {
            $map[$key] = Convert-PsObjectToHashtable $InputObject[$key]
        }
        return $map
    }
    if ($InputObject -is [System.Management.Automation.PSCustomObject]) {
        $map = [ordered]@{}
        foreach ($prop in $InputObject.PSObject.Properties) {
            $map[$prop.Name] = Convert-PsObjectToHashtable $prop.Value
        }
        return $map
    }
    if ($InputObject -is [System.Collections.IEnumerable] -and -not ($InputObject -is [string])) {
        $list = New-Object System.Collections.ArrayList
        foreach ($item in $InputObject) {
            [void]$list.Add((Convert-PsObjectToHashtable $item))
        }
        return ,$list.ToArray()
    }
    return $InputObject
}

function Send-BridgeRequest {
    param([System.Collections.IDictionary]$Payload)

    $tcp = New-Object System.Net.Sockets.TcpClient
    try {
        $async = $tcp.BeginConnect($BridgeHost, $BridgePort, $null, $null)
        if (-not $async.AsyncWaitHandle.WaitOne($TimeoutMs, $false)) {
            throw "Timed out connecting to SketchUp bridge at ${BridgeHost}:${BridgePort}. Ensure SketchUp 2023 is running with the bridge started."
        }
        $tcp.EndConnect($async)
        $tcp.ReceiveTimeout = $TimeoutMs
        $tcp.SendTimeout = $TimeoutMs

        $stream = $tcp.GetStream()
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        $writer = New-Object System.IO.StreamWriter($stream, $utf8NoBom)
        $reader = New-Object System.IO.StreamReader($stream, [System.Text.Encoding]::UTF8)

        $json = $Payload | ConvertTo-Json -Depth 20 -Compress
        $writer.WriteLine($json)
        $writer.Flush()

        $line = $reader.ReadLine()
        if ([string]::IsNullOrEmpty($line)) {
            throw "Empty response from SketchUp bridge for command '$($Payload['command'])'."
        }

        $response = $line | ConvertFrom-Json
        if (-not $response.ok) {
            throw "SketchUp bridge error ($($Payload['command'])): $($response.error)"
        }
        return $response
    } finally {
        $tcp.Close()
    }
}

function Invoke-BridgeSession {
    param([scriptblock]$ScriptBlock)

    $open = Send-BridgeRequest ([ordered]@{ command = "open_session" })
    $token = $open.session_token
    try {
        return & $ScriptBlock $token
    } finally {
        try {
            $null = Send-BridgeRequest ([ordered]@{
                command       = "close_session"
                session_token = $token
            })
        } catch {
            # Ignore close_session failures during unwind
        }
    }
}

function Get-ApiProjects {
    try {
        $resp = Invoke-RestMethod -Uri "$ApiBaseUrl/api/projects" -Method Get -TimeoutSec 5
        return @($resp.items)
    } catch {
        throw "Could not query projects from $ApiBaseUrl/api/projects: $($_.Exception.Message)"
    }
}

function Get-ApiProjectById {
    param([string]$IdToFetch)
    try {
        return Invoke-RestMethod -Uri "$ApiBaseUrl/api/projects/$IdToFetch" -Method Get -TimeoutSec 5
    } catch {
        throw "Could not fetch project '$IdToFetch' from $ApiBaseUrl/api/projects/${IdToFetch}: $($_.Exception.Message)"
    }
}

function Resolve-ProjectInfo {
    param(
        [string]$ProjectSelector,
        [string]$ExplicitId,
        [string]$ExplicitName
    )

    if (-not [string]::IsNullOrWhiteSpace($ExplicitId)) {
        $resolvedName = $ExplicitName
        if ([string]::IsNullOrWhiteSpace($resolvedName)) {
            try {
                $full = Get-ApiProjectById $ExplicitId
                $resolvedName = $full.name
            } catch {
                $resolvedName = $ExplicitId
            }
        }
        return [PSCustomObject]@{ id = $ExplicitId; name = $resolvedName }
    }

    if ([string]::IsNullOrWhiteSpace($ProjectSelector)) {
        throw "Specify -Project <name-or-id> (or -ProjectId <id>)."
    }

    $items = Get-ApiProjects
    $exactById = @($items | Where-Object { $_.id -eq $ProjectSelector })
    if ($exactById.Count -eq 1) {
        return [PSCustomObject]@{ id = $exactById[0].id; name = $exactById[0].name }
    }

    $exactByName = @($items | Where-Object { $_.name -eq $ProjectSelector })
    if ($exactByName.Count -eq 1) {
        return [PSCustomObject]@{ id = $exactByName[0].id; name = $exactByName[0].name }
    }
    if ($exactByName.Count -gt 1) {
        $ids = ($exactByName | ForEach-Object { $_.id }) -join ", "
        throw "Multiple projects named '$ProjectSelector' found ($ids). Pass -ProjectId explicitly."
    }

    $ciByName = @($items | Where-Object { $_.name -ieq $ProjectSelector })
    if ($ciByName.Count -eq 1) {
        return [PSCustomObject]@{ id = $ciByName[0].id; name = $ciByName[0].name }
    }

    $available = ($items | ForEach-Object { "$($_.name) ($($_.id))" }) -join "; "
    throw "Project '$ProjectSelector' not found. Available projects: $available"
}

function Test-TcpPort {
    param([string]$TargetHost, [int]$Port)
    $tcp = New-Object System.Net.Sockets.TcpClient
    try {
        $async = $tcp.BeginConnect($TargetHost, $Port, $null, $null)
        if ($async.AsyncWaitHandle.WaitOne(800, $false)) {
            $tcp.EndConnect($async)
            return $true
        }
        return $false
    } catch {
        return $false
    } finally {
        $tcp.Close()
    }
}

function Invoke-LoadProjectInSession {
    param([string]$Token, [string]$TargetProjectId)
    $proj = Get-ApiProjectById $TargetProjectId
    $payload = [ordered]@{
        id               = $proj.id
        name             = $proj.name
        panel_containers = (Convert-PsObjectToHashtable @($proj.panel_containers))
        drillings        = (Convert-PsObjectToHashtable @($proj.drillings))
        cutouts          = (Convert-PsObjectToHashtable @($proj.cutouts))
    }
    return Send-BridgeRequest ([ordered]@{
        command       = "load_project"
        session_token = $Token
        project       = $payload
    })
}

function Read-RedirectedStdin {
    if ([Console]::IsInputRedirected) {
        $text = [Console]::In.ReadToEnd()
        if (-not [string]::IsNullOrWhiteSpace($text)) {
            return $text
        }
    }
    return $null
}

$result = $null

switch ($Action) {
    "status" {
        $bridgeUp = Test-TcpPort -TargetHost $BridgeHost -Port $BridgePort
        $apiUp = Test-TcpPort -TargetHost "127.0.0.1" -Port ([uri]$ApiBaseUrl).Port
        $objects = @()
        $projectsList = @()

        if ($bridgeUp) {
            $listResp = Invoke-BridgeSession {
                param($token)
                Send-BridgeRequest ([ordered]@{ command = "list_objects"; session_token = $token })
            }
            $objects = @($listResp.objects)
        }
        if ($apiUp) {
            $projectsList = @(Get-ApiProjects)
        }

        $result = [ordered]@{
            bridge_listening = $bridgeUp
            bridge_endpoint  = "${BridgeHost}:${BridgePort}"
            api_listening    = $apiUp
            api_base_url     = $ApiBaseUrl
            loaded_objects   = $objects.Count
            loaded_containers = @($objects | Where-Object { $_.object_type -eq "PanelContainer" }).Count
            loaded_panels    = @($objects | Where-Object { $_.object_type -eq "Panel" }).Count
            projects         = $projectsList
        }
    }

    "projects" {
        $result = [ordered]@{
            items = @(Get-ApiProjects)
        }
    }

    "list" {
        $result = Invoke-BridgeSession {
            param($token)
            Send-BridgeRequest ([ordered]@{
                command       = "list_objects"
                session_token = $token
            })
        }
    }

    "get" {
        if ([string]::IsNullOrWhiteSpace($Id)) { throw "-Id is required for action 'get'." }
        $result = Invoke-BridgeSession {
            param($token)
            Send-BridgeRequest ([ordered]@{
                command       = "get_object"
                session_token = $token
                id            = $Id
            })
        }
    }

    "selected" {
        $result = Invoke-BridgeSession {
            param($token)
            Send-BridgeRequest ([ordered]@{
                command       = "get_selected_panel_container"
                session_token = $token
            })
        }
    }

    "add-container" {
        $proj = Resolve-ProjectInfo -ProjectSelector $Project -ExplicitId $ProjectId -ExplicitName $ProjectName
        $result = Invoke-BridgeSession {
            param($token)
            $req = [ordered]@{
                command       = "create_project_panel_container"
                session_token = $token
                project_id    = $proj.id
                project_name  = $proj.name
            }
            if (-not [string]::IsNullOrWhiteSpace($Name)) { $req["name"] = $Name }
            if (-not [string]::IsNullOrWhiteSpace($ParentId)) { $req["container_id"] = $ParentId }
            elseif (-not [string]::IsNullOrWhiteSpace($ContainerId)) { $req["container_id"] = $ContainerId }
            Send-BridgeRequest $req
        }
    }

    "add-panel" {
        $w = if ($null -ne $WidthMm) { $WidthMm.Value } else { 600 }
        $h = if ($null -ne $HeightMm) { $HeightMm.Value } else { 400 }
        $t = if ($null -ne $ThicknessMm) { $ThicknessMm.Value } else { 18 }

        $hasProject = (-not [string]::IsNullOrWhiteSpace($Project)) -or (-not [string]::IsNullOrWhiteSpace($ProjectId))
        if ($hasProject) {
            $proj = Resolve-ProjectInfo -ProjectSelector $Project -ExplicitId $ProjectId -ExplicitName $ProjectName
            $result = Invoke-BridgeSession {
                param($token)
                $targetContainerId = $ContainerId
                $createdContainer = $null
                $loadedProject = $false

                if ([string]::IsNullOrWhiteSpace($targetContainerId)) {
                    # 1. Look for a container of this project already loaded in SketchUp
                    $existing = Send-BridgeRequest ([ordered]@{ command = "list_objects"; session_token = $token })
                    $loadedContainers = @($existing.objects | Where-Object {
                        $_.object_type -eq "PanelContainer" -and $_.project_id -eq $proj.id
                    })

                    if ($loadedContainers.Count -gt 0) {
                        $targetContainerId = $loadedContainers[0].id
                    } else {
                        # 2. Check if the project already has containers in DB; if so, load the project
                        $dbProj = $null
                        try { $dbProj = Get-ApiProjectById $proj.id } catch { $dbProj = $null }
                        if ($null -ne $dbProj -and @($dbProj.panel_containers).Count -gt 0) {
                            $null = Invoke-LoadProjectInSession -Token $token -TargetProjectId $proj.id
                            $loadedProject = $true
                            $targetContainerId = $dbProj.panel_containers[0].id
                        } else {
                            # 3. Empty project: create a top-level container first
                            $cReq = [ordered]@{
                                command       = "create_project_panel_container"
                                session_token = $token
                                project_id    = $proj.id
                                project_name  = $proj.name
                            }
                            if (-not [string]::IsNullOrWhiteSpace($Name)) { $cReq["name"] = $Name }
                            $cResp = Send-BridgeRequest $cReq
                            $createdContainer = $cResp.object
                            $targetContainerId = $cResp.object.id
                        }
                    }
                } else {
                    # Ensure the requested container exists in SketchUp; if not, try loading the project
                    $existing = Send-BridgeRequest ([ordered]@{ command = "list_objects"; session_token = $token })
                    $found = @($existing.objects | Where-Object { $_.id -eq $targetContainerId })
                    if ($found.Count -eq 0) {
                        $null = Invoke-LoadProjectInSession -Token $token -TargetProjectId $proj.id
                        $loadedProject = $true
                    }
                }

                $beforeResp = Send-BridgeRequest ([ordered]@{
                    command       = "get_object"
                    session_token = $token
                    id            = $targetContainerId
                })
                $beforeIds = @($beforeResp.object.panel_ids)

                $addResp = Send-BridgeRequest ([ordered]@{
                    command       = "add_project_panel"
                    session_token = $token
                    project_id    = $proj.id
                    container_id  = $targetContainerId
                    width_mm      = $w
                    height_mm     = $h
                    thickness_mm  = $t
                })

                $newPanel = @($addResp.object.panels | Where-Object { $beforeIds -notcontains $_.id }) | Select-Object -Last 1

                # Apply explicit coordinates if provided
                if ($null -ne $newPanel -and (($null -ne $XMm) -or ($null -ne $YMm) -or ($null -ne $ZMm))) {
                    $props = [ordered]@{}
                    if ($null -ne $XMm) { $props["x_mm"] = $XMm.Value }
                    if ($null -ne $YMm) { $props["y_mm"] = $YMm.Value }
                    if ($null -ne $ZMm) { $props["z_mm"] = $ZMm.Value }
                    $updResp = Send-BridgeRequest ([ordered]@{
                        command       = "update_object"
                        session_token = $token
                        id            = $newPanel.id
                        properties    = $props
                    })
                    $newPanel = $updResp.object
                }

                [ordered]@{
                    ok                = $true
                    project_id        = $proj.id
                    project_name      = $proj.name
                    container_id      = $targetContainerId
                    created_container = ($null -ne $createdContainer)
                    loaded_project    = $loadedProject
                    panel             = $newPanel
                }
            }
        } else {
            $result = Invoke-BridgeSession {
                param($token)
                $req = [ordered]@{
                    command       = "add_panel"
                    session_token = $token
                    width_mm      = $w
                    height_mm     = $h
                    thickness_mm  = $t
                }
                if ($null -ne $XMm) { $req["x_mm"] = $XMm.Value }
                if ($null -ne $YMm) { $req["y_mm"] = $YMm.Value }
                if ($null -ne $ZMm) { $req["z_mm"] = $ZMm.Value }
                if (-not [string]::IsNullOrWhiteSpace($ContainerId)) { $req["container_id"] = $ContainerId }
                Send-BridgeRequest $req
            }
        }
    }

    "update" {
        if ([string]::IsNullOrWhiteSpace($Id)) { throw "-Id is required for action 'update'." }
        $props = [ordered]@{}
        if ([string]::IsNullOrWhiteSpace($PropertiesJson)) {
            $PropertiesJson = Read-RedirectedStdin
        }
        if (-not [string]::IsNullOrWhiteSpace($PropertiesJson)) {
            $parsed = Convert-PsObjectToHashtable ($PropertiesJson | ConvertFrom-Json)
            foreach ($k in $parsed.Keys) { $props[$k] = $parsed[$k] }
        }
        if ($null -ne $WidthMm)     { $props["width_mm"] = $WidthMm.Value }
        if ($null -ne $HeightMm)    { $props["height_mm"] = $HeightMm.Value }
        if ($null -ne $ThicknessMm) { $props["thickness_mm"] = $ThicknessMm.Value }
        if ($null -ne $XMm)         { $props["x_mm"] = $XMm.Value }
        if ($null -ne $YMm)         { $props["y_mm"] = $YMm.Value }
        if ($null -ne $ZMm)         { $props["z_mm"] = $ZMm.Value }
        if (-not [string]::IsNullOrWhiteSpace($Name))  { $props["name"] = $Name }
        if (-not [string]::IsNullOrWhiteSpace($Color)) { $props["color"] = $Color }
        if ($props.Count -eq 0) { throw "Specify at least one property (-WidthMm/-HeightMm/-ThicknessMm/-XMm/-YMm/-ZMm/-Name/-Color or -PropertiesJson)." }

        $result = Invoke-BridgeSession {
            param($token)
            Send-BridgeRequest ([ordered]@{
                command       = "update_object"
                session_token = $token
                id            = $Id
                properties    = $props
            })
        }
    }

    "rotate" {
        if ([string]::IsNullOrWhiteSpace($Id)) { throw "-Id is required for action 'rotate'." }
        $result = Invoke-BridgeSession {
            param($token)
            Send-BridgeRequest ([ordered]@{
                command       = "rotate_panel"
                session_token = $token
                id            = $Id
                axis          = $Axis
                angle_deg     = $AngleDeg
            })
        }
    }

    "move-to-container" {
        if ([string]::IsNullOrWhiteSpace($Id)) { throw "-Id is required for action 'move-to-container'." }
        $target = if ([string]::IsNullOrWhiteSpace($ContainerId)) { $null } else { $ContainerId }
        $result = Invoke-BridgeSession {
            param($token)
            Send-BridgeRequest ([ordered]@{
                command       = "move_to_container"
                session_token = $token
                id            = $Id
                container_id  = $target
            })
        }
    }

    "copy-container" {
        if ([string]::IsNullOrWhiteSpace($ContainerId)) { throw "-ContainerId is required for action 'copy-container'." }
        $proj = Resolve-ProjectInfo -ProjectSelector $Project -ExplicitId $ProjectId -ExplicitName $ProjectName
        $result = Invoke-BridgeSession {
            param($token)
            $req = [ordered]@{
                command       = "copy_project_panel_container"
                session_token = $token
                project_id    = $proj.id
                container_id  = $ContainerId
            }
            if (-not [string]::IsNullOrWhiteSpace($Name)) { $req["name"] = $Name }
            Send-BridgeRequest $req
        }
    }

    "select" {
        if ([string]::IsNullOrWhiteSpace($Id)) { throw "-Id is required for action 'select'." }
        $result = Invoke-BridgeSession {
            param($token)
            Send-BridgeRequest ([ordered]@{
                command       = "select_object"
                session_token = $token
                id            = $Id
            })
        }
    }

    "visibility" {
        if ([string]::IsNullOrWhiteSpace($Id)) { throw "-Id is required for action 'visibility'." }
        $result = Invoke-BridgeSession {
            param($token)
            $req = [ordered]@{
                command       = "set_object_visibility"
                session_token = $token
                id            = $Id
            }
            if ($null -ne $Visible) { $req["visible"] = $Visible.Value }
            Send-BridgeRequest $req
        }
    }

    "delete" {
        if ([string]::IsNullOrWhiteSpace($Id)) { throw "-Id is required for action 'delete'." }
        $result = Invoke-BridgeSession {
            param($token)
            Send-BridgeRequest ([ordered]@{
                command       = "delete_object"
                session_token = $token
                id            = $Id
            })
        }
    }

    "load-project" {
        $proj = Resolve-ProjectInfo -ProjectSelector $Project -ExplicitId $ProjectId -ExplicitName $ProjectName
        $result = Invoke-BridgeSession {
            param($token)
            Invoke-LoadProjectInSession -Token $token -TargetProjectId $proj.id
        }
    }

    "unload-project" {
        $proj = Resolve-ProjectInfo -ProjectSelector $Project -ExplicitId $ProjectId -ExplicitName $ProjectName
        $result = Invoke-BridgeSession {
            param($token)
            Send-BridgeRequest ([ordered]@{
                command       = "unload_project"
                session_token = $token
                project_id    = $proj.id
                project_name  = $proj.name
            })
        }
    }

    "raw" {
        if ([string]::IsNullOrWhiteSpace($Command)) { throw "-Command is required for action 'raw'." }
        $extra = [ordered]@{}
        if ([string]::IsNullOrWhiteSpace($ParamsJson)) {
            $ParamsJson = Read-RedirectedStdin
        }
        if (-not [string]::IsNullOrWhiteSpace($ParamsJson)) {
            $parsed = Convert-PsObjectToHashtable ($ParamsJson | ConvertFrom-Json)
            if ($null -ne $parsed) {
                foreach ($k in $parsed.Keys) { $extra[$k] = $parsed[$k] }
            }
        }
        $result = Invoke-BridgeSession {
            param($token)
            $req = [ordered]@{
                command       = $Command
                session_token = $token
            }
            foreach ($k in $extra.Keys) { $req[$k] = $extra[$k] }
            Send-BridgeRequest $req
        }
    }

    "batch" {
        $rawJson = $BatchJson
        if (-not [string]::IsNullOrWhiteSpace($BatchFile)) {
            $rawJson = Get-Content -Path $BatchFile -Raw -Encoding UTF8
        }
        if ([string]::IsNullOrWhiteSpace($rawJson)) {
            $rawJson = Read-RedirectedStdin
        }
        if ([string]::IsNullOrWhiteSpace($rawJson)) {
            throw "Specify -BatchJson '[...]', -BatchFile <path>, or pipe JSON via stdin for action 'batch'."
        }
        $parsed = $rawJson | ConvertFrom-Json
        $parsedItems = if ($parsed -is [System.Array]) { $parsed } else { @($parsed) }
        $result = Invoke-BridgeSession {
            param($token)
            $responses = New-Object System.Collections.ArrayList
            foreach ($parsedItem in $parsedItems) {
                $item = Convert-PsObjectToHashtable $parsedItem
                $req = [ordered]@{}
                foreach ($k in $item.Keys) { $req[$k] = $item[$k] }
                $req["session_token"] = $token
                $resp = Send-BridgeRequest $req
                [void]$responses.Add($resp)
            }
            [ordered]@{
                ok        = $true
                count     = $responses.Count
                responses = $responses.ToArray()
            }
        }
    }
}

if ($SyncWaitMs -gt 0) {
    Start-Sleep -Milliseconds $SyncWaitMs
}

$result | ConvertTo-Json -Depth 16
