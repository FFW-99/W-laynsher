//! Minecraft Bedrock Edition для ПК. Игру нельзя скачать с серверов Mojang как Java:
//! её ставит Microsoft Store. Лаунчер находит установленную игру и запускает её.

#[allow(dead_code)] // используется только в Windows
pub const PACKAGE_FAMILY: &str = "Microsoft.MinecraftUWP_8wekyb3d8bbwe";
#[allow(dead_code)]
pub const STORE_URI: &str = "ms-windows-store://pdp/?productid=9NBLGGH2JHXJ";

pub fn supported() -> bool {
    cfg!(windows)
}

/// Установлена ли Bedrock (Windows).
pub fn installed() -> bool {
    #[cfg(windows)]
    {
        // Список установленных приложений Microsoft Store лежит в реестре пользователя.
        // Читаем его напрямую, без запуска PowerShell.
        use winreg::{RegKey, enums::HKEY_CURRENT_USER};
        let path = r"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
        return RegKey::predef(HKEY_CURRENT_USER)
            .open_subkey(path)
            .map(|k| {
                k.enum_keys()
                    .flatten()
                    .any(|n| n.starts_with("Microsoft.MinecraftUWP_"))
            })
            .unwrap_or(false);
    }
    #[allow(unreachable_code)]
    false
}

pub fn launch() -> std::io::Result<()> {
    #[cfg(windows)]
    {
        std::process::Command::new("explorer.exe")
            .arg(format!(r"shell:appsFolder\{PACKAGE_FAMILY}!App"))
            .spawn()?;
        return Ok(());
    }
    #[allow(unreachable_code)]
    Err(std::io::Error::other("Bedrock запускается только на Windows"))
}

pub fn open_store() {
    #[cfg(windows)]
    {
        let _ = std::process::Command::new("explorer.exe").arg(STORE_URI).spawn();
    }
}
