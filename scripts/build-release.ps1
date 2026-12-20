# Локальная сборка релиза на Windows (нужен Rust: https://rustup.rs).
# Использование:  .\scripts\build-release.ps1 -Repo "владелец/w-launcher"
param([string]$Repo = "")

$ErrorActionPreference = "Stop"
if ($Repo -ne "") { $env:WLAUNCHER_REPO = $Repo }

cargo build --release --workspace
New-Item -ItemType Directory -Force dist | Out-Null
Compress-Archive -Path target\release\w-launcher.exe, LICENSE, NOTICE.md -DestinationPath dist\w-launcher-windows.zip -Force
Copy-Item target\release\w-installer.exe dist\w-Launcher-Setup.exe -Force

Write-Host ""
Write-Host "Готово:"
Write-Host "  dist\w-launcher-windows.zip  - архив лаунчера (его качает установщик)"
Write-Host "  dist\w-Launcher-Setup.exe    - установщик"
