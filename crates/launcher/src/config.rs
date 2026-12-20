use serde::de::DeserializeOwned;
use serde::{Deserialize, Serialize};
use std::fs;
use std::path::Path;

use crate::auth::Account;
use crate::model::Instance;
use crate::paths;

#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(default)]
pub struct Settings {
    pub nickname: String,
    pub memory_mb: u32,
    pub java_path: String,
    pub jvm_args: String,
    /// Application (client) ID приложения Azure — нужен для входа через Microsoft.
    pub client_id: String,
    pub show_snapshots: bool,
    pub show_old: bool,
    pub selected: usize,
    /// Проверять обновления лаунчера раз в 24 часа.
    pub auto_update: bool,
    /// Ставить найденное обновление без вопросов.
    pub auto_install: bool,
    /// Время последней проверки (unix, секунды).
    pub last_update_check: u64,
}

impl Default for Settings {
    fn default() -> Self {
        Self {
            nickname: "Player".to_string(),
            memory_mb: 2048,
            java_path: String::new(),
            jvm_args: String::new(),
            client_id: String::new(),
            show_snapshots: false,
            show_old: false,
            selected: 0,
            auto_update: true,
            auto_install: false,
            last_update_check: 0,
        }
    }
}

#[derive(Default)]
pub struct Store {
    pub settings: Settings,
    pub instances: Vec<Instance>,
    pub account: Option<Account>,
}

fn read_json<T: DeserializeOwned>(path: &Path) -> Option<T> {
    let text = fs::read_to_string(path).ok()?;
    match serde_json::from_str(&text) {
        Ok(v) => Some(v),
        Err(_) => {
            // Повреждённый файл не затираем молча: сохраняем копию.
            let _ = fs::copy(path, path.with_extension("json.bad"));
            None
        }
    }
}

fn write_json<T: Serialize>(path: &Path, value: &T, private: bool) {
    let Ok(data) = serde_json::to_vec_pretty(value) else {
        return;
    };
    if let Some(p) = path.parent() {
        let _ = fs::create_dir_all(p);
    }
    let tmp = path.with_extension("json.tmp");
    if fs::write(&tmp, data).is_err() {
        return;
    }
    #[cfg(unix)]
    if private {
        use std::os::unix::fs::PermissionsExt;
        let _ = fs::set_permissions(&tmp, fs::Permissions::from_mode(0o600));
    }
    let _ = private;
    let _ = fs::remove_file(path);
    let _ = fs::rename(&tmp, path);
}

impl Store {
    pub fn load() -> Self {
        Self {
            settings: read_json(&paths::settings_file()).unwrap_or_default(),
            instances: read_json(&paths::instances_file()).unwrap_or_default(),
            account: read_json(&paths::account_file()),
        }
    }

    pub fn save_settings(&self) {
        write_json(&paths::settings_file(), &self.settings, false);
    }

    pub fn save_instances(&self) {
        write_json(&paths::instances_file(), &self.instances, false);
    }

    pub fn save_account(&self) {
        let p = paths::account_file();
        match &self.account {
            Some(a) => write_json(&p, a, true),
            None => {
                let _ = fs::remove_file(p);
            }
        }
    }

    pub fn save_all(&self) {
        self.save_settings();
        self.save_instances();
    }
}
