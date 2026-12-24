param(
    [ValidateSet('start', 'stop', 'restart', 'status')]
    [string]$Action = 'status',
    [string]$SketchUpExe = 'C:\Program Files\SketchUp\SketchUp 2023\SketchUp.exe',
    [string]$ModelPath = '',
    [switch]$ShowWelcome,
    [switch]$StartBridge,
    [switch]$OpenPanelContainers,
    [switch]$KeepAlive,
    [switch]$Force,
    [int]$StopTimeoutSeconds = 8,
    [int]$StartTimeoutSeconds = 15,
    [int]$BridgeTimeoutSeconds = 20
)

$ErrorActionPreference = 'Stop'

function Get-SketchUpProcesses {
    @(Get-Process -Name 'SketchUp' -ErrorAction SilentlyContinue)
}

function Test-BridgeListening {
    $conn = Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43125 -State Listen -ErrorAction SilentlyContinue
    return ($null -ne $conn)
}

function Get-DefaultTemplatePath {
    $prefsPath = Join-Path $env:LOCALAPPDATA 'SketchUp\SketchUp 2023\SketchUp\PrivatePreferences.json'
    if (Test-Path -LiteralPath $prefsPath -PathType Leaf) {
        try {
            $prefs = Get-Content -LiteralPath $prefsPath -Raw -Encoding UTF8 | ConvertFrom-Json
            $tpl = $prefs.'This Computer Only'.Preferences.DefaultTemplate23
            if (-not [string]::IsNullOrWhiteSpace($tpl) -and (Test-Path -LiteralPath $tpl -PathType Leaf)) {
                return (Resolve-Path -LiteralPath $tpl).Path
            }
        }
        catch {
            # Fall back to built-in template below.
        }
    }

    $fallback = 'C:\Program Files\SketchUp\SketchUp 2023\Resources\ru\Templates\Temp02b - Arch.skp'
    if (Test-Path -LiteralPath $fallback -PathType Leaf) {
        return $fallback
    }

    return $null
}

function Show-Status {
    $procs = Get-SketchUpProcesses
    if ($procs.Count -eq 0) {
        Write-Output 'SketchUp status: stopped'
    }
    else {
        Write-Output "SketchUp status: running ($($procs.Count) process(es))"
        foreach ($p in $procs) {
            $title = if ([string]::IsNullOrWhiteSpace($p.MainWindowTitle)) { '<no window title>' } else { $p.MainWindowTitle }
            Write-Output "  PID $($p.Id) | Title: $title"
        }
    }

    $bridgeState = if (Test-BridgeListening) { 'LISTENING (127.0.0.1:43125)' } else { 'not listening' }
    Write-Output "Bridge status:   $bridgeState"
}

function Stop-SketchUp {
    $procs = Get-SketchUpProcesses
    if ($procs.Count -eq 0) {
        Write-Output 'SketchUp is not running.'
        return
    }

    if ($Force) {
        foreach ($p in $procs) {
            Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        }

        $deadline = (Get-Date).AddSeconds(5)
        while ((Get-SketchUpProcesses).Count -gt 0 -and (Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 250
        }

        $remaining = Get-SketchUpProcesses
        if ($remaining.Count -gt 0) {
            $pids = ($remaining | Select-Object -ExpandProperty Id) -join ', '
            throw "Failed to stop SketchUp process(es): $pids"
        }

        Write-Output 'SketchUp stopped (forced).'
        return
    }

    foreach ($p in $procs) {
        $null = $p.CloseMainWindow()
    }

    $deadline = (Get-Date).AddSeconds($StopTimeoutSeconds)
    while ((Get-SketchUpProcesses).Count -gt 0 -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 250
    }

    $remaining = Get-SketchUpProcesses
    if ($remaining.Count -gt 0) {
        $pids = ($remaining | Select-Object -ExpandProperty Id) -join ', '
        throw "SketchUp did not exit within $StopTimeoutSeconds s (PID(s): $pids). It may be waiting on a Save dialog. Re-run with -Force to terminate forcefully."
    }

    Write-Output 'SketchUp stopped.'
}

function Start-SketchUp {
    if (-not (Test-Path -LiteralPath $SketchUpExe -PathType Leaf)) {
        throw "SketchUp executable not found: $SketchUpExe"
    }

    if (-not [string]::IsNullOrWhiteSpace($ModelPath) -and -not (Test-Path -LiteralPath $ModelPath -PathType Leaf)) {
        throw "Model file not found: $ModelPath"
    }

    $bridgeScript = Join-Path $PSScriptRoot 'start_bridge.rb'
    $skipWelcomeScript = Join-Path $PSScriptRoot 'skip_welcome.rb'

    if ($StartBridge -and -not (Test-Path -LiteralPath $bridgeScript -PathType Leaf)) {
        throw "Bridge startup Ruby script not found: $bridgeScript"
    }

    $existing = Get-SketchUpProcesses
    if ($existing.Count -gt 0 -and [string]::IsNullOrWhiteSpace($ModelPath)) {
        $pids = ($existing | Select-Object -ExpandProperty Id) -join ', '
        if ($StartBridge) {
            if (Test-BridgeListening) {
                Write-Output "SketchUp is already running (PID(s): $pids) and bridge is LISTENING on 127.0.0.1:43125."
                return
            }
            throw "SketchUp is already running (PID(s): $pids), but bridge is not listening. -RubyStartup only runs on launch; use '-Action restart -StartBridge' or start it from SketchUp's Extensions menu."
        }
        Write-Output "SketchUp is already running (PID(s): $pids)."
        return
    }

    $argParts = New-Object System.Collections.Generic.List[string]
    $newFromTemplate = $false

    if (-not [string]::IsNullOrWhiteSpace($ModelPath)) {
        $resolvedModel = (Resolve-Path -LiteralPath $ModelPath).Path
        $argParts.Add("`"$resolvedModel`"")
    }
    elseif (-not $ShowWelcome) {
        # Passing a positional .skp file reliably suppresses SketchUp's Welcome Screen;
        # the -RubyStartup script then calls Sketchup.file_new so SketchUp opens an
        # unsaved document from the user's default (hearted) template.
        $bootstrapTemplate = Get-DefaultTemplatePath
        if (-not [string]::IsNullOrWhiteSpace($bootstrapTemplate)) {
            $argParts.Add("`"$bootstrapTemplate`"")
            $newFromTemplate = $true
        }
    }

    if ($StartBridge) {
        $argParts.Add("-RubyStartup `"$bridgeScript`"")
    }
    elseif (($newFromTemplate -or $OpenPanelContainers) -and (Test-Path -LiteralPath $skipWelcomeScript -PathType Leaf)) {
        $argParts.Add("-RubyStartup `"$skipWelcomeScript`"")
    }

    $argString = ($argParts -join ' ')
    $startParams = @{
        FilePath = $SketchUpExe
        PassThru = $true
    }
    if (-not [string]::IsNullOrWhiteSpace($argString)) {
        $startParams.ArgumentList = $argString
    }

    $prevNewFlag = $env:SKETCHUP_LINK_NEW_FROM_TEMPLATE
    $prevPanelFlag = $env:SKETCHUP_LINK_OPEN_PANEL_CONTAINERS
    try {
        if ($newFromTemplate) {
            $env:SKETCHUP_LINK_NEW_FROM_TEMPLATE = '1'
        }
        else {
            Remove-Item Env:SKETCHUP_LINK_NEW_FROM_TEMPLATE -ErrorAction SilentlyContinue
        }

        if ($OpenPanelContainers) {
            $env:SKETCHUP_LINK_OPEN_PANEL_CONTAINERS = '1'
        }
        else {
            Remove-Item Env:SKETCHUP_LINK_OPEN_PANEL_CONTAINERS -ErrorAction SilentlyContinue
        }

        $proc = Start-Process @startParams
    }
    finally {
        if ($null -eq $prevNewFlag) {
            Remove-Item Env:SKETCHUP_LINK_NEW_FROM_TEMPLATE -ErrorAction SilentlyContinue
        }
        else {
            $env:SKETCHUP_LINK_NEW_FROM_TEMPLATE = $prevNewFlag
        }

        if ($null -eq $prevPanelFlag) {
            Remove-Item Env:SKETCHUP_LINK_OPEN_PANEL_CONTAINERS -ErrorAction SilentlyContinue
        }
        else {
            $env:SKETCHUP_LINK_OPEN_PANEL_CONTAINERS = $prevPanelFlag
        }
    }

    $deadline = (Get-Date).AddSeconds($StartTimeoutSeconds)
    $windowReady = $false
    while ((Get-Date) -lt $deadline) {
        $proc.Refresh()
        if ($proc.HasExited) {
            throw "SketchUp exited immediately after launch (ExitCode: $($proc.ExitCode))."
        }
        if ($proc.MainWindowHandle -ne [IntPtr]::Zero) {
            $windowReady = $true
            break
        }
        Start-Sleep -Milliseconds 500
    }

    if ($StartBridge) {
        $bridgeDeadline = (Get-Date).AddSeconds($BridgeTimeoutSeconds)
        $bridgeReady = $false
        while ((Get-Date) -lt $bridgeDeadline) {
            $proc.Refresh()
            if ($proc.HasExited) {
                throw "SketchUp exited before the bridge started (ExitCode: $($proc.ExitCode))."
            }
            if (Test-BridgeListening) {
                $bridgeReady = $true
                break
            }
            Start-Sleep -Milliseconds 500
        }

        if (-not $bridgeReady) {
            throw "SketchUp started (PID $($proc.Id)), but bridge did not start listening on 127.0.0.1:43125 within $BridgeTimeoutSeconds s."
        }

        Write-Output "SketchUp started (PID $($proc.Id)) and bridge is LISTENING on 127.0.0.1:43125."
    }
    elseif ($windowReady) {
        Write-Output "SketchUp started (PID $($proc.Id))."
    }
    else {
        Write-Output "SketchUp launched (PID $($proc.Id)), still initializing window."
    }

    if ($KeepAlive) {
        [Console]::Out.Flush()
        $proc.WaitForExit()
    }
}

switch ($Action) {
    'status' {
        Show-Status
    }
    'stop' {
        Stop-SketchUp
    }
    'start' {
        Start-SketchUp
    }
    'restart' {
        Stop-SketchUp
        Start-SketchUp
    }
}
