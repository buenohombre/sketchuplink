---
name: build-webui
description: >-
  Use this skill when building or updating the Vue WebUI (client/SketchupLink.WebUI)
  via Docker and syncing the built static assets into client/SketchupLink.Client/wwwroot
  and any currently running SketchupLink.Client executable's wwwroot directory.
---

# Build and Live-Sync Vue WebUI

Builds `client/SketchupLink.WebUI` inside Docker (`node:22-alpine`, because `npm` is not installed locally) and optionally updates the running `SketchupLink.Client` process's `wwwroot` directory so changes appear on browser/`HtmlDialog` refresh (`F5`) without restarting the .NET client.

## Steps

1. **Build the Vue bundle into `client/SketchupLink.Client/wwwroot`** (reuses the `sketchuplink-node-modules` Docker volume; prepend `npm ci && ` if `package-lock.json` changed or the volume is empty):

   ```powershell
   docker run --rm -v "c:\Users\dmitry\source\repos\sketchupLink:/workspace" -v sketchuplink-node-modules:/workspace/client/SketchupLink.WebUI/node_modules -w /workspace/client/SketchupLink.WebUI node:22-alpine sh -c "npm run build"
   ```

2. **Check if `SketchupLink.Client` is running and locate its executable directory** (`Program.cs` serves static files from `Path.Combine(AppContext.BaseDirectory, "wwwroot")`, with `no-cache` on `index.html`):

   ```powershell
   $procs = Get-Process -Name "SketchupLink.Client" -ErrorAction SilentlyContinue
   foreach ($p in $procs) {
     $dst = Join-Path (Split-Path $p.Path) "wwwroot"
     if (Test-Path $dst) { Remove-Item -Recurse -Force $dst }
     Copy-Item -Recurse -Force "client\SketchupLink.Client\wwwroot" $dst
     Write-Host "Updated $dst"
   }
   ```

3. **Verify**:
   - Docker `vite build` exits with code `0` and writes fresh `index.html` and `assets/index-*.{css,js}` to `client\SketchupLink.Client\wwwroot`.
   - If `SketchupLink.Client` was running, confirm its `bin\...\wwwroot` contains the same hashed asset filenames, then tell the user to refresh (`F5`) the `Panel Containers` window.
