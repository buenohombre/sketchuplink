param(
    [ValidateSet('start', 'stop', 'restart', 'status')]
    [string]$Action = 'status',
    [string]$ProjectPath = (Join-Path (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path 'client\SketchupLink.Client\SketchupLink.Client.csproj'),
    [int]$Port = 43126,
    [int]$PostgresPort = 5434,
    [switch]$SkipPostgres,
    [switch]$NoBuild,
    [switch]$WebOnly,
    [switch]$NoNewWindow,
    [switch]$NoExit,
    [switch]$KeepAlive,
    [int]$StartTimeoutSeconds = 20,
    [int]$StopTimeoutSeconds = 8
)

$ErrorActionPreference = 'Stop'

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$PostgresScript = Join-Path $RepoRoot 'scripts\postgres.ps1'
$WindowTitle = 'SketchupLink.Client'

function Get-ListenerPids {
    param([int]$ListenPort)
    $conns = @(Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort $ListenPort -State Listen -ErrorAction SilentlyContinue)
    return @($conns | Select-Object -ExpandProperty OwningProcess -Unique | Where-Object { $_ -gt 0 })
}

function Test-TcpPortListening {
    param([int]$ListenPort)
    return (Get-ListenerPids -ListenPort $ListenPort).Count -gt 0
}

function Get-ClientWindowProcesses {
    @(Get-Process -Name 'powershell', 'pwsh' -ErrorAction SilentlyContinue |
        Where-Object { $_.MainWindowTitle -eq $WindowTitle })
}

function Get-ClientProcesses {
    $pids = New-Object System.Collections.Generic.HashSet[int]
    foreach ($pidValue in (Get-ListenerPids -ListenPort $Port)) {
        $null = $pids.Add([int]$pidValue)
    }
    foreach ($p in @(Get-Process -Name 'SketchupLink.Client' -ErrorAction SilentlyContinue)) {
        $null = $pids.Add([int]$p.Id)
    }

    $result = @()
    foreach ($id in $pids) {
        $proc = Get-Process -Id $id -ErrorAction SilentlyContinue
        if ($null -ne $proc) {
            $result += $proc
        }
    }
    return $result
}

function Show-Status {
    $clientProcs = @(Get-ClientProcesses)
    $windowProcs = @(Get-ClientWindowProcesses)

    if ($clientProcs.Count -eq 0 -and $windowProcs.Count -eq 0) {
        Write-Output 'SketchupLink.Client status: stopped'
    }
    else {
        Write-Output "SketchupLink.Client status: running ($($clientProcs.Count) client process(es), $($windowProcs.Count) console window(s))"
        foreach ($p in $clientProcs) {
            Write-Output "  Client PID $($p.Id) | Name: $($p.ProcessName)"
        }
        foreach ($w in $windowProcs) {
            Write-Output "  Window PID $($w.Id) | Title: $($w.MainWindowTitle)"
        }
    }

    $webState = if (Test-TcpPortListening -ListenPort $Port) { "LISTENING (http://127.0.0.1:$Port/)" } else { 'not listening' }
    $pgState = if (Test-TcpPortListening -ListenPort $PostgresPort) { "LISTENING (127.0.0.1:$PostgresPort)" } else { 'not listening' }
    Write-Output "Web server status:          $webState"
    Write-Output "PostgreSQL status:          $pgState"
}

function Ensure-PostgresRunning {
    if ($SkipPostgres) {
        return
    }

    if (Test-TcpPortListening -ListenPort $PostgresPort) {
        return
    }

    if (-not (Test-Path -LiteralPath $PostgresScript -PathType Leaf)) {
        throw "PostgreSQL is not listening on 127.0.0.1:$PostgresPort and helper script was not found: $PostgresScript"
    }

    Write-Output "PostgreSQL is not listening on 127.0.0.1:$PostgresPort; starting via scripts/postgres.ps1..."
    & $PostgresScript start
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to start PostgreSQL (exit code $LASTEXITCODE)."
    }

    if (-not (Test-TcpPortListening -ListenPort $PostgresPort)) {
        throw "PostgreSQL script finished, but 127.0.0.1:$PostgresPort is still not listening."
    }
}

function Stop-Client {
    $clientProcs = @(Get-ClientProcesses)
    $windowProcs = @(Get-ClientWindowProcesses)

    if ($clientProcs.Count -eq 0 -and $windowProcs.Count -eq 0) {
        Write-Output 'SketchupLink.Client is not running.'
        return
    }

    foreach ($p in $clientProcs) {
        Stop-Process -Id $p.Id -ErrorAction SilentlyContinue
    }
    foreach ($w in $windowProcs) {
        $null = $w.CloseMainWindow()
    }

    $deadline = (Get-Date).AddSeconds($StopTimeoutSeconds)
    while (((Get-ClientProcesses).Count -gt 0 -or (Get-ClientWindowProcesses).Count -gt 0 -or (Test-TcpPortListening -ListenPort $Port)) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 250
    }

    foreach ($p in @(Get-ClientProcesses)) {
        Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
    }
    foreach ($w in @(Get-ClientWindowProcesses)) {
        Stop-Process -Id $w.Id -Force -ErrorAction SilentlyContinue
    }

    $forceDeadline = (Get-Date).AddSeconds(3)
    while ((Test-TcpPortListening -ListenPort $Port) -and (Get-Date) -lt $forceDeadline) {
        Start-Sleep -Milliseconds 200
    }

    if (Test-TcpPortListening -ListenPort $Port) {
        $pids = (Get-ListenerPids -ListenPort $Port) -join ', '
        throw "Failed to stop SketchupLink.Client on 127.0.0.1:$Port (PID(s): $pids)."
    }

    Write-Output 'SketchupLink.Client stopped.'
}

function Start-Client {
    if (-not (Test-Path -LiteralPath $ProjectPath -PathType Leaf)) {
        throw "SketchupLink.Client project file not found: $ProjectPath"
    }

    $resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path

    if (Test-TcpPortListening -ListenPort $Port) {
        $pids = (Get-ListenerPids -ListenPort $Port) -join ', '
        Write-Output "SketchupLink.Client is already running (PID(s): $pids) and LISTENING on http://127.0.0.1:$Port/."
        return
    }

    Ensure-PostgresRunning

    if (-not $NoBuild) {
        Write-Output "Building SketchupLink.Client..."
        & dotnet build $resolvedProject
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet build failed with exit code $LASTEXITCODE."
        }
    }

    $runArgs = @('run', '--no-build', '--project', $resolvedProject)
    if ($WebOnly) {
        $runArgs += @('--', '--web-only')
    }

    if ($NoNewWindow) {
        Write-Output "Starting SketchupLink.Client in current terminal (http://127.0.0.1:$Port/)..."
        [Console]::Out.Flush()
        & dotnet @runArgs
        if ($LASTEXITCODE -ne 0) {
            throw "SketchupLink.Client exited with code $LASTEXITCODE."
        }
        return
    }

    $escapedProject = $resolvedProject.Replace("'", "''")
    $webOnlySuffix = if ($WebOnly) { " '--' '--web-only'" } else { '' }
    $innerScript = @"
`$Host.UI.RawUI.WindowTitle = '$WindowTitle'
& dotnet run --no-build --project '$escapedProject'$webOnlySuffix
"@
    $encodedCommand = [Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes($innerScript))

    $psArgs = @('-NoProfile')
    if ($NoExit) {
        $psArgs += '-NoExit'
    }
    $psArgs += @('-EncodedCommand', $encodedCommand)

    $windowProc = Start-Process -FilePath 'powershell.exe' -WorkingDirectory $RepoRoot -ArgumentList $psArgs -PassThru

    $deadline = (Get-Date).AddSeconds($StartTimeoutSeconds)
    $ready = $false
    while ((Get-Date) -lt $deadline) {
        $windowProc.Refresh()
        if ($windowProc.HasExited) {
            throw "SketchupLink.Client PowerShell window exited before server started (ExitCode: $($windowProc.ExitCode))."
        }
        if (Test-TcpPortListening -ListenPort $Port) {
            $ready = $true
            break
        }
        Start-Sleep -Milliseconds 500
    }

    if (-not $ready) {
        throw "SketchupLink.Client did not start listening on http://127.0.0.1:$Port/ within $StartTimeoutSeconds s."
    }

    $clientPids = (Get-ListenerPids -ListenPort $Port) -join ', '
    Write-Output "SketchupLink.Client started in PowerShell window (Window PID $($windowProc.Id), Client PID $clientPids) and is LISTENING on http://127.0.0.1:$Port/."

    if ($KeepAlive) {
        [Console]::Out.Flush()
        $windowProc.WaitForExit()
    }
}

switch ($Action) {
    'status' {
        Show-Status
    }
    'stop' {
        Stop-Client
    }
    'start' {
        Start-Client
    }
    'restart' {
        Stop-Client
        Start-Client
    }
}
