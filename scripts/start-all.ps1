param(
    [switch]$NoBuild,
    [switch]$SkipCopyPlugin,
    [switch]$KeepAlive
)

$ErrorActionPreference = 'Stop'

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$CopyPluginScript = Join-Path $RepoRoot '.agents\skills\copy-plugin-to-su\scripts\copy_plugin.ps1'
$ControlClientScript = Join-Path $RepoRoot '.agents\skills\start-stop-client\scripts\control_client.ps1'
$ControlSuScript = Join-Path $RepoRoot '.agents\skills\start-stop-su\scripts\control_su.ps1'

if (-not $SkipCopyPlugin) {
    & $CopyPluginScript
}

# Start SketchupLink.Client FIRST and wait until http://127.0.0.1:43126/ is listening,
# so SketchUp's Panel Containers window loads cleanly right away.
$clientArgs = @{ Action = 'start' }
if ($NoBuild) { $clientArgs['NoBuild'] = $true }
& $ControlClientScript @clientArgs

$suArgs = @{
    Action              = 'start'
    StartBridge         = $true
    OpenPanelContainers = $true
}
if ($KeepAlive) { $suArgs['KeepAlive'] = $true }
& $ControlSuScript @suArgs
