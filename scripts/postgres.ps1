# Manages the SketchUp Link PostgreSQL container in WSL podman.
# Host port 5434 -> container port 5432 (5432 and 5433 are used by other servers).
# The port is bound to 127.0.0.1 inside WSL: wslrelay then forwards it to Windows
# 127.0.0.1:5434. With a wildcard bind rootless podman listens on IPv6 and Windows
# gets only [::1]:5434.
param(
    [ValidateSet('start', 'stop', 'status', 'logs', 'psql', 'remove')]
    [string]$Action = 'start'
)

$ErrorActionPreference = 'Stop'

$Container = 'sketchuplink-postgres'
$Volume = 'sketchuplink-pgdata'
$Image = 'docker.io/library/postgres:17-alpine'
$HostPort = 5434
$Database = 'sketchuplink'
$User = 'sketchuplink'
$Password = 'sketchuplink'

function Invoke-Podman {
    wsl -e podman @args
    if ($LASTEXITCODE -ne 0) { throw "podman $($args -join ' ') failed with exit code $LASTEXITCODE." }
}

function Test-Container {
    wsl -e podman container exists $Container
    return $LASTEXITCODE -eq 0
}

switch ($Action) {
    'start' {
        if (Test-Container) {
            Invoke-Podman start $Container | Out-Null
        }
        else {
            Invoke-Podman run -d `
                --name $Container `
                -p "127.0.0.1:${HostPort}:5432" `
                -e "POSTGRES_DB=$Database" `
                -e "POSTGRES_USER=$User" `
                -e "POSTGRES_PASSWORD=$Password" `
                -v "${Volume}:/var/lib/postgresql/data" `
                $Image | Out-Null
        }

        for ($i = 0; $i -lt 30; $i++) {
            wsl -e podman exec $Container pg_isready -U $User -d $Database *> $null
            if ($LASTEXITCODE -eq 0) {
                Write-Host "PostgreSQL is ready at 127.0.0.1:$HostPort (database '$Database')."
                return
            }
            Start-Sleep -Seconds 1
        }
        throw 'PostgreSQL did not become ready in 30 seconds.'
    }
    'stop' { Invoke-Podman stop $Container | Out-Null; Write-Host 'Stopped.' }
    'status' { Invoke-Podman ps -a --filter "name=$Container" }
    'logs' { Invoke-Podman logs --tail 100 $Container }
    'psql' { wsl -e podman exec -it $Container psql -U $User -d $Database }
    'remove' {
        # Removes the container; the data volume is kept.
        Invoke-Podman rm -f $Container | Out-Null
        Write-Host "Removed container. Data volume '$Volume' is kept."
    }
}
