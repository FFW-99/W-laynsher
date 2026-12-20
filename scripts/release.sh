#!/usr/bin/env bash
# Выпуск релиза одной командой:   ./scripts/release.sh 0.2.0
#
# Что делает: поднимает версию в Cargo.toml, гоняет тесты, коммитит, ставит тег v0.2.0
# и отправляет на GitHub. Дальше GitHub Actions сам собирает установщик и архив
# и публикует их в Releases. Лаунчеры у пользователей найдут обновление сами.
#
# SKIP_TESTS=1 ./scripts/release.sh 0.2.0   — без тестов (не рекомендуется)
set -euo pipefail
cd "$(dirname "$0")/.."

VERSION="${1:-}"
if ! [[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "Использование: $0 1.2.3   (версия вида число.число.число)"; exit 1
fi
if [ -n "$(git status --porcelain)" ]; then
  echo "Есть незакоммиченные изменения: сначала закоммитьте их."; exit 1
fi
if [ -n "$(git tag -l "v$VERSION")" ]; then
  echo "Тег v$VERSION уже существует."; exit 1
fi

for f in crates/launcher/Cargo.toml crates/installer/Cargo.toml; do
  awk -v v="$VERSION" '!done && /^version = "/ {print "version = \"" v "\""; done=1; next} {print}' "$f" > "$f.tmp"
  mv "$f.tmp" "$f"
done

if [ "${SKIP_TESTS:-0}" != "1" ]; then
  cargo test --workspace
else
  cargo update --workspace --offline >/dev/null 2>&1 || cargo metadata --format-version 1 >/dev/null
fi

git add -A
git commit -m "Release v$VERSION"
git tag "v$VERSION"
git push origin HEAD
git push origin "v$VERSION"

echo
echo "Готово: тег v$VERSION отправлен. GitHub Actions собирает релиз (вкладка Actions в репозитории)."
