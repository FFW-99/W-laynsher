use directories::ProjectDirs;
use std::path::{Component, Path, PathBuf};

/// Корневая папка данных лаунчера. Можно переопределить переменной WLAUNCHER_HOME.
pub fn root() -> PathBuf {
    if let Ok(p) = std::env::var("WLAUNCHER_HOME")
        && !p.is_empty()
    {
        return PathBuf::from(p);
    }
    ProjectDirs::from("", "", "w-Launcher")
        .map(|d| d.data_dir().to_path_buf())
        .unwrap_or_else(|| PathBuf::from("w-launcher-data"))
}

pub fn versions() -> PathBuf {
    root().join("versions")
}
pub fn libraries() -> PathBuf {
    root().join("libraries")
}
pub fn assets() -> PathBuf {
    root().join("assets")
}
pub fn runtime() -> PathBuf {
    root().join("runtime")
}
pub fn instances() -> PathBuf {
    root().join("instances")
}
pub fn temp() -> PathBuf {
    root().join("tmp")
}
pub fn instance_dir(name: &str) -> PathBuf {
    instances().join(sanitize(name))
}
pub fn settings_file() -> PathBuf {
    root().join("settings.json")
}
pub fn instances_file() -> PathBuf {
    root().join("instances.json")
}
pub fn account_file() -> PathBuf {
    root().join("account.json")
}

/// Имя папки из названия сборки: только безопасные символы.
pub fn sanitize(name: &str) -> String {
    let s: String = name
        .chars()
        .map(|c| {
            if c.is_alphanumeric() || matches!(c, ' ' | '-' | '_' | '.') {
                c
            } else {
                '_'
            }
        })
        .collect();
    let s = s.trim().trim_matches('.').trim().to_string();
    if s.is_empty() { "instance".to_string() } else { s }
}

/// Склеивает базовую папку и относительный путь из внешних данных.
/// Отказывает, если путь абсолютный или выходит наверх через `..` (защита от zip-slip).
pub fn safe_join(base: &Path, rel: &str) -> Option<PathBuf> {
    let rel = rel.replace('\\', "/");
    let mut out = base.to_path_buf();
    for comp in Path::new(&rel).components() {
        match comp {
            Component::Normal(c) => out.push(c),
            Component::CurDir => {}
            _ => return None,
        }
    }
    if out == base { None } else { Some(out) }
}

pub fn open_folder(path: &Path) {
    let _ = std::fs::create_dir_all(path);
    let cmd = if cfg!(windows) {
        "explorer"
    } else if cfg!(target_os = "macos") {
        "open"
    } else {
        "xdg-open"
    };
    let _ = std::process::Command::new(cmd).arg(path).spawn();
}

/// Общая временная папка данных для тестов (переменная окружения одна на процесс).
#[cfg(test)]
pub fn test_home() -> PathBuf {
    use std::sync::OnceLock;
    static HOME: OnceLock<PathBuf> = OnceLock::new();
    HOME.get_or_init(|| {
        let dir = std::env::temp_dir().join(format!("wl-test-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        // SAFETY: выполняется один раз до любых сетевых/фоновых потоков тестов.
        unsafe {
            std::env::set_var("WLAUNCHER_HOME", &dir);
            std::env::set_var("NO_PROXY", "127.0.0.1,localhost");
            std::env::set_var("no_proxy", "127.0.0.1,localhost");
        }
        dir
    })
    .clone()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn safe_join_blocks_traversal() {
        let base = Path::new("/data/inst");
        assert!(safe_join(base, "mods/a.jar").is_some());
        assert!(safe_join(base, "../evil").is_none());
        assert!(safe_join(base, "a/../../evil").is_none());
        assert!(safe_join(base, "/etc/passwd").is_none());
        assert!(safe_join(base, "").is_none());
    }

    #[test]
    fn sanitize_names() {
        assert_eq!(sanitize("Моя сборка 1.21"), "Моя сборка 1.21");
        assert_eq!(sanitize("a/b\\c:d"), "a_b_c_d");
        assert_eq!(sanitize("..."), "instance");
    }
}
