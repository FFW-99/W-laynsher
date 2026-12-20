use serde::{Deserialize, Serialize};
use std::time::{SystemTime, UNIX_EPOCH};

#[derive(Clone, Copy, PartialEq, Eq, Debug, Serialize, Deserialize)]
pub enum Loader {
    Vanilla,
    Fabric,
    Forge,
    NeoForge,
    Quilt,
}

impl Loader {
    pub const ALL: [Loader; 5] = [
        Loader::Vanilla,
        Loader::Fabric,
        Loader::Forge,
        Loader::NeoForge,
        Loader::Quilt,
    ];

    pub fn name(self) -> &'static str {
        match self {
            Loader::Vanilla => "Vanilla",
            Loader::Fabric => "Fabric",
            Loader::Forge => "Forge",
            Loader::NeoForge => "NeoForge",
            Loader::Quilt => "Quilt",
        }
    }

    /// Название загрузчика в API Modrinth.
    pub fn modrinth_id(self) -> Option<&'static str> {
        match self {
            Loader::Vanilla => None,
            Loader::Fabric => Some("fabric"),
            Loader::Forge => Some("forge"),
            Loader::NeoForge => Some("neoforge"),
            Loader::Quilt => Some("quilt"),
        }
    }
}

/// Одна сборка (профиль) в библиотеке.
#[derive(Clone, Debug, Serialize, Deserialize)]
pub struct Instance {
    pub name: String,
    pub mc_version: String,
    pub loader: Loader,
    /// None = последняя доступная версия загрузчика.
    #[serde(default)]
    pub loader_version: Option<String>,
    /// Установленная версия-профиль загрузчика (кэш). Сбрасывается при смене версии/загрузчика.
    #[serde(default)]
    pub resolved_id: Option<String>,
    /// Своя память для сборки (МБ). None = общая настройка.
    #[serde(default)]
    pub memory_mb: Option<u32>,
    #[serde(default)]
    pub playtime_secs: u64,
    #[serde(default)]
    pub launches: u32,
    #[serde(default)]
    pub last_played: Option<u64>,
}

impl Instance {
    pub fn new(name: impl Into<String>, mc_version: impl Into<String>, loader: Loader) -> Self {
        Self {
            name: name.into(),
            mc_version: mc_version.into(),
            loader,
            loader_version: None,
            resolved_id: None,
            memory_mb: None,
            playtime_secs: 0,
            launches: 0,
            last_played: None,
        }
    }

    pub fn reset_loader_cache(&mut self) {
        self.resolved_id = None;
    }
}

pub fn now_secs() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs())
        .unwrap_or(0)
}

/// «12 ч 30 мин», как в библиотеке Steam.
pub fn format_playtime(secs: u64) -> String {
    let h = secs / 3600;
    let m = (secs % 3600) / 60;
    match (h, m) {
        (0, 0) => "0 мин".to_string(),
        (0, m) => format!("{m} мин"),
        (h, 0) => format!("{h} ч"),
        (h, m) => format!("{h} ч {m} мин"),
    }
}

/// «сегодня», «вчера», «5 дн. назад».
pub fn format_ago(now: u64, ts: u64) -> String {
    let days = now.saturating_sub(ts) / 86_400;
    match days {
        0 => "сегодня".to_string(),
        1 => "вчера".to_string(),
        d => format!("{d} дн. назад"),
    }
}

/// Ник в Minecraft: 3–16 символов, латиница, цифры и `_`.
pub fn is_valid_nick(nick: &str) -> bool {
    let len = nick.chars().count();
    (3..=16).contains(&len) && nick.chars().all(|c| c.is_ascii_alphanumeric() || c == '_')
}

/// UUID офлайн-игрока, как у ванильного сервера (`OfflinePlayer:<ник>`), без дефисов.
pub fn offline_uuid(name: &str) -> String {
    let mut d = md5::compute(format!("OfflinePlayer:{name}")).0;
    d[6] = (d[6] & 0x0f) | 0x30;
    d[8] = (d[8] & 0x3f) | 0x80;
    d.iter().map(|b| format!("{b:02x}")).collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn playtime_format() {
        assert_eq!(format_playtime(0), "0 мин");
        assert_eq!(format_playtime(59), "0 мин");
        assert_eq!(format_playtime(60 * 5), "5 мин");
        assert_eq!(format_playtime(3600 * 2), "2 ч");
        assert_eq!(format_playtime(3600 * 12 + 60 * 30), "12 ч 30 мин");
    }

    #[test]
    fn ago_format() {
        assert_eq!(format_ago(100_000, 100_000), "сегодня");
        assert_eq!(format_ago(100_000, 100_000 - 86_400), "вчера");
        assert_eq!(format_ago(1_000_000, 1_000_000 - 5 * 86_400), "5 дн. назад");
    }

    #[test]
    fn nick_validation() {
        assert!(is_valid_nick("Slavik"));
        assert!(is_valid_nick("w_Player_1"));
        assert!(!is_valid_nick("ab"));
        assert!(!is_valid_nick("this_nick_is_too_long"));
        assert!(!is_valid_nick("ник"));
        assert!(!is_valid_nick("a b c"));
    }

    #[test]
    fn offline_uuid_matches_java_algorithm() {
        // UUID.nameUUIDFromBytes("OfflinePlayer:Notch".getBytes(UTF_8)) — известное значение.
        assert_eq!(offline_uuid("Notch"), "b50ad385829d3141a2167e7d7539ba7f");
        assert_eq!(offline_uuid("Notch").len(), 32);
    }
}
