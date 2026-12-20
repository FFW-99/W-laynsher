use anyhow::{Context, Result, bail};
use serde::Deserialize;
use std::fs;
use std::io::Read;

use crate::{net, paths};

/// Репозиторий GitHub (`владелец/имя`), откуда берутся релизы. Задаётся при сборке:
/// `WLAUNCHER_REPO=owner/repo (по умолчанию FFW-99/W-laynsher) cargo build --release`.
pub const REPO: &str = match option_env!("WLAUNCHER_REPO") {
    Some(r) => r,
    None => "FFW-99/W-laynsher",
};

#[derive(Deserialize)]
struct Release {
    tag_name: String,
    assets: Vec<Asset>,
}

#[derive(Deserialize)]
struct Asset {
    name: String,
    browser_download_url: String,
}

/// Как часто лаунчер сам проверяет обновления.
pub const INTERVAL_SECS: u64 = 24 * 60 * 60;

/// Пауза перед повтором после неудачной проверки: первый повтор сразу,
/// затем 1, 2, 4… минут, но не дольше часа (чтобы без сети не долбить сервер в цикле).
pub fn retry_delay_secs(failures: u32) -> u64 {
    match failures {
        0 | 1 => 0,
        n => (60u64 << (n - 2).min(6)).min(3600),
    }
}

/// «45 с», «3 мин».
pub fn format_wait(secs: u64) -> String {
    if secs < 120 {
        format!("{secs} с")
    } else {
        format!("{} мин", secs / 60)
    }
}

/// Результат проверки релиза на GitHub.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Check {
    /// При сборке не задан репозиторий (`WLAUNCHER_REPO`).
    NoRepo,
    UpToDate,
    Available { tag: String, url: String },
}

/// Через сколько секунд пора проверять снова (0 = уже пора).
pub fn seconds_until_due(now: u64, last_check: u64) -> u64 {
    (last_check + INTERVAL_SECS).saturating_sub(now)
}

pub fn platform_asset_name() -> &'static str {
    if cfg!(windows) {
        "w-launcher-windows.zip"
    } else if cfg!(target_os = "macos") {
        "w-launcher-macos.zip"
    } else {
        "w-launcher-linux.zip"
    }
}

fn parse_ver(v: &str) -> Vec<u64> {
    v.trim_start_matches('v')
        .split(['.', '-'])
        .map_while(|p| p.parse().ok())
        .collect()
}

pub fn is_newer(remote: &str, local: &str) -> bool {
    parse_ver(remote) > parse_ver(local)
}

fn evaluate(rel: Release, local: &str, asset_name: &str) -> Result<Check> {
    if !is_newer(&rel.tag_name, local) {
        return Ok(Check::UpToDate);
    }
    let asset = rel
        .assets
        .into_iter()
        .find(|a| a.name == asset_name)
        .with_context(|| format!("в релизе {} нет файла {asset_name}", rel.tag_name))?;
    Ok(Check::Available {
        tag: rel.tag_name,
        url: asset.browser_download_url,
    })
}

/// Проверяет последний релиз на GitHub.
pub fn check() -> Result<Check> {
    if REPO.is_empty() {
        return Ok(Check::NoRepo);
    }
    let rel: Release = net::get_json(&format!("https://api.github.com/repos/{REPO}/releases/latest"))?;
    evaluate(rel, env!("CARGO_PKG_VERSION"), platform_asset_name())
}

/// Скачивает ZIP и раскладывает поверх текущей установки.
/// Запущенный exe переименовывается в `.old` (на Windows так можно), новый кладётся рядом.
pub fn apply(url: &str) -> Result<()> {
    let exe = std::env::current_exe().context("путь к программе")?;
    let dir = exe.parent().context("папка программы")?.to_path_buf();
    let zip_path = paths::temp().join("w-launcher-update.zip");
    net::download_to(url, &zip_path, None)?;

    let mut zip = zip::ZipArchive::new(fs::File::open(&zip_path)?).context("архив обновления")?;
    for i in 0..zip.len() {
        let mut e = zip.by_index(i)?;
        if e.is_dir() {
            continue;
        }
        let ename = String::from_utf8_lossy(e.name_raw()).into_owned();
        let Some(dest) = paths::safe_join(&dir, &ename) else {
            bail!("небезопасный путь в архиве обновления: {ename}");
        };
        if dest.exists() {
            let mut old = dest.as_os_str().to_owned();
            old.push(".old");
            let _ = fs::remove_file(&old);
            fs::rename(&dest, &old).with_context(|| format!("замена {}", dest.display()))?;
        }
        if let Some(p) = dest.parent() {
            fs::create_dir_all(p)?;
        }
        let mut data = Vec::new();
        e.read_to_end(&mut data)?;
        fs::write(&dest, data)?;
        #[cfg(unix)]
        {
            use std::os::unix::fs::PermissionsExt;
            if let Some(mode) = e.unix_mode() {
                let _ = fs::set_permissions(&dest, fs::Permissions::from_mode(mode));
            }
        }
    }
    let _ = fs::remove_file(&zip_path);
    Ok(())
}

/// Удаляет файлы `.old`, оставшиеся после прошлого обновления.
pub fn cleanup_old() {
    let Ok(exe) = std::env::current_exe() else { return };
    let Some(dir) = exe.parent() else { return };
    if let Ok(rd) = fs::read_dir(dir) {
        for e in rd.filter_map(|e| e.ok()) {
            if e.path().extension().and_then(|x| x.to_str()) == Some("old") {
                let _ = fs::remove_file(e.path());
            }
        }
    }
}

#[cfg(test)]
mod tests {
    /// Настоящий запрос к GitHub: `cargo test -- --ignored live_check`.
    #[test]
    #[ignore]
    fn live_check_against_github() {
        let r = check().expect("запрос к GitHub должен пройти");
        println!("результат проверки: {:?}", match &r {
            Check::NoRepo => "NoRepo".to_string(),
            Check::UpToDate => "UpToDate".to_string(),
            Check::Available { tag, url } => format!("Available {tag} {url}"),
        });
    }

    use super::*;

    fn release(tag: &str, assets: &[&str]) -> Release {
        Release {
            tag_name: tag.into(),
            assets: assets
                .iter()
                .map(|n| Asset {
                    name: (*n).into(),
                    browser_download_url: format!("https://example.invalid/{n}"),
                })
                .collect(),
        }
    }

    #[test]
    fn evaluate_release() {
        let name = "w-launcher-windows.zip";
        assert_eq!(
            evaluate(release("v0.1.0", &[name]), "0.1.0", name).unwrap(),
            Check::UpToDate
        );
        assert_eq!(
            evaluate(release("v0.2.0", &["other.zip", name]), "0.1.0", name).unwrap(),
            Check::Available {
                tag: "v0.2.0".into(),
                url: format!("https://example.invalid/{name}")
            }
        );
        // новая версия есть, но архива под эту систему нет — понятная ошибка
        assert!(evaluate(release("v0.2.0", &["other.zip"]), "0.1.0", name).is_err());
    }

    #[test]
    fn retry_backoff() {
        let d: Vec<u64> = (0..10).map(retry_delay_secs).collect();
        assert_eq!(d, vec![0, 0, 60, 120, 240, 480, 960, 1920, 3600, 3600]);
        assert_eq!(format_wait(45), "45 с");
        assert_eq!(format_wait(240), "4 мин");
    }

    #[test]
    fn schedule_every_24_hours() {
        let day = INTERVAL_SECS;
        assert_eq!(seconds_until_due(1_000_000, 0), 0, "никогда не проверяли — пора");
        assert_eq!(seconds_until_due(1_000_000, 1_000_000), day);
        assert_eq!(seconds_until_due(1_000_000 + day - 10, 1_000_000), 10);
        assert_eq!(seconds_until_due(1_000_000 + day, 1_000_000), 0);
        assert_eq!(seconds_until_due(1_000_000 + 5 * day, 1_000_000), 0);
    }

    #[test]
    fn version_compare() {
        assert!(is_newer("v0.2.0", "0.1.0"));
        assert!(is_newer("1.0.0", "0.9.9"));
        assert!(is_newer("0.1.10", "0.1.9"));
        assert!(!is_newer("v0.1.0", "0.1.0"));
        assert!(!is_newer("0.0.9", "0.1.0"));
    }
}
