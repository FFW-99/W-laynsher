# Выпуск релиза одной командой:   .\scripts\release.ps1 0.2.0
#
# Что делает: поднимает версию в Cargo.toml, гоняет тесты, коммитит, ставит тег v0.2.0
# и отправляет на GitHub. Дальше GitHub Actions сам собирает установщик и архив
# и публикует их в Releases. Лаунчеры у пользователей найдут обновление сами.
#
# Нужны: git (с настроенным доступом к GitHub) и Rust.
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [switch]$SkipTests
)
$ErrorActionPreference = "Stop"
Set-Location (Split-Path $PSScriptRoot -Parent)

function Check-Exit($what) {
    if ($LASTEXITCODE -ne 0) { throw "Ошибка: $what" }
}

if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Версия должна быть вида 1.2.3" }
if (git status --porcelain) { throw "Есть незакоммиченные изменения: сначала закоммитьте их." }
if (git tag -l "v$Version") { throw "Тег v$Version уже существует." }

foreach ($f in "crates/launcher/Cargo.toml", "crates/installer/Cargo.toml") {
    $done = $false
    $lines = foreach ($line in (Get-Content $f -Encoding UTF8)) {
        if (-not $done -and $line -match '^version = "') {
            $done = $true
            "version = `"$Version`""
        } else {
            $line
        }
    }
    [IO.File]::WriteAllLines((Resolve-Path $f).Path, $lines, (New-Object Text.UTF8Encoding $false))
}

if (-not $SkipTests) {
    cargo test --workspace
    Check-Exit "тесты не прошли, релиз не выпущен (версию в Cargo.toml можно откатить командой: git checkout .)"
} else {
    cargo metadata --format-version 1 | Out-Null
    Check-Exit "cargo metadata"
}

git add -A;                       Check-Exit "git add"
git commit -m "Release v$Version"; Check-Exit "git commit"
git tag "v$Version";              Check-Exit "git tag"
git push origin HEAD;             Check-Exit "git push"
git push origin "v$Version";      Check-Exit "git push тега"

Write-Host ""
Write-Host "Готово: тег v$Version отправлен. GitHub Actions собирает релиз (вкладка Actions в репозитории)."
