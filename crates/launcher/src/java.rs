use anyhow::{Context, Result};
use serde::Deserialize;
use std::collections::HashMap;
use std::fs;
use std::path::{Path, PathBuf};

use crate::download::{self, DlItem};
use crate::tasks::Reporter;
use crate::{net, paths};

const RUNTIME_INDEX: &str = "https://launchermeta.mojang.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json";

#[derive(Deserialize)]
struct RtIndex(HashMap<String, HashMap<String, Vec<RtEntry>>>);

#[derive(Deserialize)]
struct RtEntry {
    manifest: RtRef,
}

#[derive(Deserialize)]
struct RtRef {
    url: String,
}

#[derive(Deserialize)]
struct RtManifest {
    files: HashMap<String, RtFile>,
}

#[derive(Deserialize)]
struct RtFile {
    #[serde(rename = "type")]
    kind: String,
    #[serde(default)]
    executable: bool,
    downloads: Option<RtDownloads>,
    target: Option<String>,
}

#[derive(Deserialize)]
struct RtDownloads {
    raw: Option<RtRaw>,
}

#[derive(Deserialize)]
struct RtRaw {
    url: String,
    sha1: String,
    size: u64,
}

pub fn platform_key() -> &'static str {
    if cfg!(target_os = "windows") {
        if cfg!(target_arch = "aarch64") {
            "windows-arm64"
        } else if cfg!(target_arch = "x86") {
            "windows-x86"
        } else {
            "windows-x64"
        }
    } else if cfg!(target_os = "macos") {
        if cfg!(target_arch = "aarch64") { "mac-os-arm64" } else { "mac-os" }
    } else if cfg!(target_arch = "x86") {
        "linux-i386"
    } else {
        "linux"
    }
}

fn java_bin(dir: &Path) -> PathBuf {
    if cfg!(windows) {
        dir.join("bin").join("java.exe")
    } else if cfg!(target_os = "macos") {
        dir.join("jre.bundle/Contents/Home/bin/java")
    } else {
        dir.join("bin").join("java")
    }
}

/// Скачивает Java нужного поколения с серверов Mojang (как это делает официальный лаунчер).
pub fn ensure_runtime(component: &str, rep: &Reporter) -> Result<PathBuf> {
    let dir = paths::runtime().join(component);
    let bin = java_bin(&dir);
    if dir.join(".complete").exists() && bin.exists() {
        return Ok(bin);
    }

    rep.status(format!("Получение Java ({component})…"));
    let idx: RtIndex = net::get_json(RUNTIME_INDEX)?;
    let plat = platform_key();
    let entry = idx
        .0
        .get(plat)
        .and_then(|m| m.get(component))
        .and_then(|v| v.first())
        .with_context(|| format!("Mojang не публикует Java «{component}» для {plat}"))?;
    let man: RtManifest = net::get_json(&entry.manifest.url)?;

    let mut items = Vec::new();
    let mut exec_files = Vec::new();
    let mut links = Vec::new();
    for (rel, f) in &man.files {
        let Some(dest) = paths::safe_join(&dir, rel) else {
            continue;
        };
        match f.kind.as_str() {
            "directory" => fs::create_dir_all(&dest)?,
            "file" => {
                if let Some(raw) = f.downloads.as_ref().and_then(|d| d.raw.as_ref()) {
                    items.push(DlItem {
                        url: raw.url.clone(),
                        dest: dest.clone(),
                        sha1: Some(raw.sha1.clone()),
                        size: raw.size,
                        verify_existing: false,
                    });
                    if f.executable {
                        exec_files.push(dest);
                    }
                }
            }
            "link" => {
                if let Some(t) = &f.target {
                    links.push((dest, t.clone()));
                }
            }
            _ => {}
        }
    }
    download::download_all(items, "Java", rep)?;

    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt;
        for p in &exec_files {
            if let Ok(md) = fs::metadata(p) {
                let mut perm = md.permissions();
                perm.set_mode(perm.mode() | 0o755);
                let _ = fs::set_permissions(p, perm);
            }
        }
        for (link, target) in &links {
            if let Some(p) = link.parent() {
                fs::create_dir_all(p)?;
            }
            let _ = fs::remove_file(link);
            let _ = std::os::unix::fs::symlink(target, link);
        }
    }
    #[cfg(not(unix))]
    {
        let _ = (&exec_files, &links);
    }

    fs::write(dir.join(".complete"), "")?;
    Ok(bin)
}
