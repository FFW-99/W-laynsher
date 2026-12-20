#!/usr/bin/env bash
# Локальная сборка релиза на Linux/macOS.  Использование: ./scripts/build-release.sh владелец/w-launcher
set -euo pipefail
[ -n "${1:-}" ] && export WLAUNCHER_REPO="$1"
cargo build --release --workspace
mkdir -p dist
os=linux; [ "$(uname)" = "Darwin" ] && os=macos
zip -q -j "dist/w-launcher-$os.zip" target/release/w-launcher LICENSE NOTICE.md
cp target/release/w-installer "dist/w-Launcher-Setup-$os"
echo "Готово: dist/w-launcher-$os.zip и dist/w-Launcher-Setup-$os"
