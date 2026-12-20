use anyhow::{Context, Result, bail};
use serde::Deserialize;
use serde_json::Value;
use std::collections::HashSet;
use std::fs;
use std::path::{Path, PathBuf};
use std::process::Command;

use crate::model::Loader;
use crate::tasks::Reporter;
use crate::{mojang, net, paths, proc};

const FABRIC_META: &str = "https://meta.fabricmc.net/v2/versions/loader";
const QUILT_META: &str = "https://meta.quiltmc.org/v3/versions/loader";
const FORGE_META: &str = "https://maven.minecraftforge.net/net/minecraftforge/forge/maven-metadata.xml";
const NEOFORGE_META: &str = "https://maven.neoforged.net/releases/net/neoforged/neoforge/maven-metadata.xml";

#[derive(Deserialize)]
struct MetaItem {
    loader: MetaLoader,
}

#[derive(Deserialize)]
struct MetaLoader {
    version: String,
}

/// Все `<version>…</version>` из maven-metadata.xml.
pub fn parse_xml_versions(xml: &str) -> Vec<String> {
    let mut out = Vec::new();
    let mut rest = xml;
    while let Some(i) = rest.find("<version>") {
        let after = &rest[i + "<version>".len()..];
        let Some(j) = after.find("</version>") else {
            break;
        };
        out.push(after[..j].trim().to_string());
        rest = &after[j + "</version>".len()..];
    }
    out
}

/// Версия NeoForge → версия Minecraft: `21.1.77` → `1.21.1`, `21.0.5` → `1.21`.
pub fn neoforge_mc_version(v: &str) -> Option<String> {
    let mut it = v.split('.');
    let major: u32 = it.next()?.parse().ok()?;
    let minor: u32 = it.next()?.parse().ok()?;
    if major < 20 {
        return None;
    }
    Some(if minor == 0 {
        format!("1.{major}")
    } else {
        format!("1.{major}.{minor}")
    })
}

/// Список версий загрузчика для данной версии игры, новые первыми.
pub fn list_versions(loader: Loader, mc: &str) -> Result<Vec<String>> {
    match loader {
        Loader::Vanilla => Ok(Vec::new()),
        Loader::Fabric | Loader::Quilt => {
            let base = if loader == Loader::Fabric { FABRIC_META } else { QUILT_META };
            let items: Vec<MetaItem> = net::get_json(&format!("{base}/{mc}"))?;
            Ok(items.into_iter().map(|i| i.loader.version).collect())
        }
        Loader::Forge => {
            let xml = net::get_text(FORGE_META)?;
            let prefix = format!("{mc}-");
            let mut v: Vec<String> = parse_xml_versions(&xml)
                .into_iter()
                .filter_map(|s| s.strip_prefix(&prefix).map(String::from))
                .collect();
            v.reverse();
            Ok(v)
        }
        Loader::NeoForge => {
            let xml = net::get_text(NEOFORGE_META)?;
            let mut v: Vec<String> = parse_xml_versions(&xml)
                .into_iter()
                .filter(|s| neoforge_mc_version(s).as_deref() == Some(mc))
                .collect();
            v.reverse();
            Ok(v)
        }
    }
}

fn dirs_in(path: &Path) -> HashSet<String> {
    fs::read_dir(path)
        .map(|rd| {
            rd.filter_map(|e| e.ok())
                .filter(|e| e.path().is_dir())
                .filter_map(|e| e.file_name().into_string().ok())
                .collect()
        })
        .unwrap_or_default()
}

fn inherits_from(id: &str) -> Option<String> {
    let text = fs::read_to_string(mojang::version_json_path(id)).ok()?;
    let v: Value = serde_json::from_str(&text).ok()?;
    v.get("inheritsFrom")?.as_str().map(String::from)
}

fn install_fabric_like(loader: Loader, mc: &str, wanted: Option<&str>) -> Result<String> {
    let base = if loader == Loader::Fabric { FABRIC_META } else { QUILT_META };
    let ver = match wanted {
        Some(v) => v.to_string(),
        None => list_versions(loader, mc)?
            .into_iter()
            .next()
            .with_context(|| format!("для Minecraft {mc} нет версий {}", loader.name()))?,
    };
    let text = net::get_text(&format!("{base}/{mc}/{ver}/profile/json"))?;
    let val: Value = serde_json::from_str(&text).context("разбор профиля загрузчика")?;
    let id = val["id"]
        .as_str()
        .context("в профиле загрузчика нет id")?
        .to_string();
    let path = mojang::version_json_path(&id);
    if let Some(p) = path.parent() {
        fs::create_dir_all(p)?;
    }
    fs::write(&path, text)?;
    Ok(id)
}

fn install_forge_like(
    loader: Loader,
    mc: &str,
    wanted: Option<&str>,
    java: &Path,
    rep: &Reporter,
) -> Result<String> {
    let ver = match wanted {
        Some(v) => v.to_string(),
        None => list_versions(loader, mc)?
            .into_iter()
            .next()
            .with_context(|| format!("для Minecraft {mc} нет версий {}", loader.name()))?,
    };
    let (url, file) = if loader == Loader::Forge {
        (
            format!(
                "https://maven.minecraftforge.net/net/minecraftforge/forge/{mc}-{ver}/forge-{mc}-{ver}-installer.jar"
            ),
            format!("forge-{mc}-{ver}-installer.jar"),
        )
    } else {
        (
            format!(
                "https://maven.neoforged.net/releases/net/neoforged/neoforge/{ver}/neoforge-{ver}-installer.jar"
            ),
            format!("neoforge-{ver}-installer.jar"),
        )
    };

    let root = paths::root();
    let jar: PathBuf = root.join("installers").join(&file);
    if !jar.exists() {
        rep.status(format!("Загрузка установщика {}…", loader.name()));
        net::download_to(&url, &jar, None)?;
    }

    // Установщик Forge/NeoForge требует, чтобы в папке был launcher_profiles.json.
    let profiles = root.join("launcher_profiles.json");
    if !profiles.exists() {
        fs::write(&profiles, r#"{"profiles":{}}"#)?;
    }

    rep.status(format!("Установка {} {ver}…", loader.name()));
    rep.progress(&format!("Установка {}", loader.name()), 0, 0);
    let before = dirs_in(&paths::versions());
    let mut cmd = Command::new(java);
    cmd.arg("-jar")
        .arg(&jar)
        .arg("--installClient")
        .arg(&root)
        .current_dir(&root);
    let status = proc::run_logged(&mut cmd, rep, || {})?;
    if !status.success() {
        bail!(
            "установщик {} завершился с ошибкой (код {:?}); подробности во вкладке «Консоль»",
            loader.name(),
            status.code()
        );
    }

    let after = dirs_in(&paths::versions());
    // Сначала ищем профиль, созданный для нужной версии игры и загрузчика.
    let mut candidates: Vec<String> = after
        .iter()
        .filter(|id| inherits_from(id).as_deref() == Some(mc) && id.contains(&ver))
        .cloned()
        .collect();
    if candidates.is_empty() {
        candidates = after.difference(&before).cloned().collect();
    }
    candidates.sort();
    candidates
        .into_iter()
        .next()
        .context("установщик отработал, но профиль загрузчика не найден")
}

/// Возвращает id установленной версии-профиля (её можно запускать).
/// `java` нужна только установщикам Forge/NeoForge.
pub fn ensure_installed(
    loader: Loader,
    mc: &str,
    wanted: Option<&str>,
    cached: Option<&str>,
    java: &Path,
    rep: &Reporter,
) -> Result<String> {
    if loader == Loader::Vanilla {
        return Ok(mc.to_string());
    }
    if let Some(id) = cached
        && mojang::version_json_path(id).exists()
    {
        return Ok(id.to_string());
    }
    match loader {
        Loader::Fabric | Loader::Quilt => install_fabric_like(loader, mc, wanted),
        _ => install_forge_like(loader, mc, wanted, java, rep),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn xml_versions() {
        let xml = "<metadata><versioning><versions>\
            <version>1.20.1-47.3.0</version>\n<version>1.20.1-47.3.1</version>\
            <version>1.21-51.0.1</version></versions></versioning></metadata>";
        assert_eq!(
            parse_xml_versions(xml),
            vec!["1.20.1-47.3.0", "1.20.1-47.3.1", "1.21-51.0.1"]
        );
    }

    #[test]
    fn neoforge_version_mapping() {
        assert_eq!(neoforge_mc_version("21.1.77").as_deref(), Some("1.21.1"));
        assert_eq!(neoforge_mc_version("21.0.5-beta").as_deref(), Some("1.21"));
        assert_eq!(neoforge_mc_version("20.4.237").as_deref(), Some("1.20.4"));
        assert_eq!(neoforge_mc_version("19.2.0"), None);
        assert_eq!(neoforge_mc_version("abc"), None);
    }
}
