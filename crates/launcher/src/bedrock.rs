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
        use std::os::windows::process::CommandExt;
        let out = std::process::Command::new("powershell")
            .args([
                "-NoProfile",
                "-Command",
                "(Get-AppxPackage -Name Microsoft.MinecraftUWP | Measure-Object).Count",
            ])
            .creation_flags(0x0800_0000)
            .output();
        return out
            .ok()
            .map(|o| String::from_utf8_lossy(&o.stdout).trim().parse::<u32>().unwrap_or(0) > 0)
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
