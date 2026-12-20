use anyhow::{Context, Result, bail};
use serde::Deserialize;
use serde_json::{Value, json};
use std::collections::{HashMap, HashSet};
use std::fs;
use std::io::Read;
use std::path::{Path, PathBuf};

use crate::download::{self, DlItem};
use crate::model::{Instance, Loader};
use crate::tasks::Reporter;
use crate::{net, paths};

const API: &str = "https://api.modrinth.com/v2";

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Kind {
    Mod,
    ResourcePack,
    Shader,
    Modpack,
}

impl Kind {
    pub const ALL: [Kind; 4] = [Kind::Mod, Kind::ResourcePack, Kind::Shader, Kind::Modpack];

    pub fn api_name(self) -> &'static str {
        match self {
            Kind::Mod => "mod",
            Kind::ResourcePack => "resourcepack",
            Kind::Shader => "shader",
            Kind::Modpack => "modpack",
        }
    }

    pub fn label(self) -> &'static str {
        match self {
            Kind::Mod => "Моды",
            Kind::ResourcePack => "Ресурспаки",
            Kind::Shader => "Шейдеры",
            Kind::Modpack => "Сборки",
        }
    }

    /// Папка внутри сборки.
    pub fn folder(self) -> &'static str {
        match self {
            Kind::Mod => "mods",
            Kind::ResourcePack => "resourcepacks",
            Kind::Shader => "shaderpacks",
            Kind::Modpack => "",
        }
    }

    pub fn from_api(s: &str) -> Kind {
        match s {
            "resourcepack" => Kind::ResourcePack,
            "shader" => Kind::Shader,
            "modpack" => Kind::Modpack,
            _ => Kind::Mod,
        }
    }
}

#[derive(Debug, Clone, Deserialize)]
pub struct Hit {
    pub project_id: String,
    pub title: String,
    #[serde(default)]
    pub description: String,
    #[serde(default)]
    pub downloads: u64,
    #[serde(default)]
    pub author: String,
    pub project_type: String,
}

#[derive(Deserialize)]
struct SearchResp {
    hits: Vec<Hit>,
}

#[derive(Debug, Clone, Deserialize)]
pub struct MFile {
    pub url: String,
    pub filename: String,
    #[serde(default)]
    pub primary: bool,
    #[serde(default)]
    pub hashes: HashMap<String, String>,
}

#[derive(Debug, Clone, Deserialize)]
pub struct Dep {
    pub project_id: Option<String>,
    pub dependency_type: String,
}

#[derive(Debug, Clone, Deserialize)]
#[allow(dead_code)] // поля описывают ответ API целиком
pub struct MVersion {
    pub id: String,
    pub project_id: String,
    #[serde(default)]
    pub version_number: String,
    #[serde(default)]
    pub version_type: String,
    #[serde(default)]
    pub files: Vec<MFile>,
    #[serde(default)]
    pub dependencies: Vec<Dep>,
}

impl MVersion {
    pub fn primary_file(&self) -> Option<&MFile> {
        self.files.iter().find(|f| f.primary).or(self.files.first())
    }
}

pub fn search(
    query: &str,
    kind: Kind,
    mc: &str,
    loader: Loader,
    offset: u32,
) -> Result<Vec<Hit>> {
    let mut facets = vec![json!([format!("project_type:{}", kind.api_name())])];
    if kind != Kind::Modpack {
        facets.push(json!([format!("versions:{mc}")]));
    }
    if kind == Kind::Mod
        && let Some(l) = loader.modrinth_id()
    {
        facets.push(json!([format!("categories:{l}")]));
    }
    let resp: SearchResp = net::client()
        .get(format!("{API}/search"))
        .query(&[
            ("query", query),
            ("facets", &Value::Array(facets).to_string()),
            ("limit", "20"),
            ("offset", &offset.to_string()),
            ("index", "relevance"),
        ])
        .send()
        .context("запрос к Modrinth")?
        .error_for_status()
        .context("ответ Modrinth")?
        .json()
        .context("разбор ответа Modrinth")?;
    Ok(resp.hits)
}

fn versions_of(project_id: &str, mc: Option<&str>, loader: Option<&str>) -> Result<Vec<MVersion>> {
    let mut q: Vec<(&str, String)> = Vec::new();
    if let Some(l) = loader {
        q.push(("loaders", json!([l]).to_string()));
    }
    if let Some(m) = mc {
        q.push(("game_versions", json!([m]).to_string()));
    }
    net::client()
        .get(format!("{API}/project/{project_id}/version"))
        .query(&q)
        .send()
        .context("запрос версий проекта")?
        .error_for_status()
        .context("ответ Modrinth (версии)")?
        .json()
        .context("разбор версий проекта")
}

/// Лучшая версия: самая свежая из релизов, иначе самая свежая вообще.
fn best(mut v: Vec<MVersion>) -> Option<MVersion> {
    if v.is_empty() {
        return None;
    }
    let idx = v.iter().position(|x| x.version_type == "release").unwrap_or(0);
    Some(v.swap_remove(idx))
}

fn safe_filename(name: &str) -> Option<String> {
    let n = name.rsplit(['/', '\\']).next()?.trim();
    if n.is_empty() || n == "." || n == ".." {
        None
    } else {
        Some(n.to_string())
    }
}

/// Устанавливает проект и все обязательные зависимости. Возвращает имена файлов.
pub fn install_project(
    project_id: &str,
    kind: Kind,
    mc: &str,
    loader: Loader,
    inst_dir: &Path,
    visited: &mut HashSet<String>,
    rep: &Reporter,
) -> Result<Vec<String>> {
    if !visited.insert(project_id.to_string()) {
        return Ok(Vec::new());
    }
    let loader_id = if kind == Kind::Mod { loader.modrinth_id() } else { None };
    let v = best(versions_of(project_id, Some(mc), loader_id)?)
        .with_context(|| format!("нет версии, подходящей под Minecraft {mc} и {}", loader.name()))?;
    let file = v.primary_file().context("у версии нет файлов")?;
    let name = safe_filename(&file.filename).context("некорректное имя файла")?;
    let dest = inst_dir.join(kind.folder()).join(&name);
    rep.status(format!("Скачивание {name}…"));
    net::download_to(&file.url, &dest, file.hashes.get("sha1").map(String::as_str))?;

    let mut installed = vec![name];
    if kind == Kind::Mod {
        for dep in &v.dependencies {
            if dep.dependency_type == "required"
                && let Some(pid) = &dep.project_id
            {
                installed.extend(install_project(pid, Kind::Mod, mc, loader, inst_dir, visited, rep)?);
            }
        }
    }
    Ok(installed)
}

// ───────────────────────── обновления ─────────────────────────

#[derive(Debug, Clone)]
pub struct UpdateInfo {
    pub old_path: PathBuf,
    pub old_name: String,
    pub new_version: MVersion,
}

pub fn check_updates(mods_dir: &Path, mc: &str, loader: Loader) -> Result<Vec<UpdateInfo>> {
    let Some(loader_id) = loader.modrinth_id() else {
        return Ok(Vec::new());
    };
    let mut by_hash: HashMap<String, PathBuf> = HashMap::new();
    if let Ok(rd) = fs::read_dir(mods_dir) {
        for e in rd.filter_map(|e| e.ok()) {
            let p = e.path();
            if p.extension().and_then(|x| x.to_str()) == Some("jar")
                && let Ok(h) = net::sha1_file(&p)
            {
                by_hash.insert(h, p);
            }
        }
    }
    if by_hash.is_empty() {
        return Ok(Vec::new());
    }
    let hashes: Vec<&String> = by_hash.keys().collect();
    let resp: HashMap<String, MVersion> = net::client()
        .post(format!("{API}/version_files/update"))
        .json(&json!({
            "hashes": hashes,
            "algorithm": "sha1",
            "loaders": [loader_id],
            "game_versions": [mc],
        }))
        .send()
        .context("запрос обновлений Modrinth")?
        .error_for_status()
        .context("ответ Modrinth (обновления)")?
        .json()
        .context("разбор ответа обновлений")?;

    let mut out = Vec::new();
    for (hash, ver) in resp {
        let Some(old_path) = by_hash.get(&hash) else { continue };
        let Some(f) = ver.primary_file() else { continue };
        let new_hash = f.hashes.get("sha1").map(String::as_str).unwrap_or("");
        if new_hash.eq_ignore_ascii_case(&hash) {
            continue; // уже последняя версия
        }
        out.push(UpdateInfo {
            old_name: old_path
                .file_name()
                .map(|n| n.to_string_lossy().into_owned())
                .unwrap_or_default(),
            old_path: old_path.clone(),
            new_version: ver,
        });
    }
    out.sort_by(|a, b| a.old_name.cmp(&b.old_name));
    Ok(out)
}

pub fn apply_update(info: &UpdateInfo, mods_dir: &Path) -> Result<()> {
    let f = info.new_version.primary_file().context("у версии нет файлов")?;
    let name = safe_filename(&f.filename).context("некорректное имя файла")?;
    let dest = mods_dir.join(&name);
    net::download_to(&f.url, &dest, f.hashes.get("sha1").map(String::as_str))?;
    if dest != info.old_path {
        let _ = fs::remove_file(&info.old_path);
    }
    Ok(())
}

// ───────────────────────── модпаки (.mrpack) ─────────────────────────

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct MrIndex {
    name: String,
    files: Vec<MrFile>,
    dependencies: HashMap<String, String>,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct MrFile {
    path: String,
    #[serde(default)]
    hashes: HashMap<String, String>,
    #[serde(default)]
    downloads: Vec<String>,
    #[serde(default)]
    env: Option<HashMap<String, String>>,
    #[serde(default)]
    file_size: u64,
}

struct PackInfo {
    mc: String,
    loader: Loader,
    loader_version: Option<String>,
    items: Vec<(String, DlItem)>, // (путь внутри сборки, загрузка)
}

fn parse_index(text: &str, inst_dir: &Path) -> Result<PackInfo> {
    let idx: MrIndex = serde_json::from_str(text).context("разбор modrinth.index.json")?;
    let mc = idx
        .dependencies
        .get("minecraft")
        .cloned()
        .context("в сборке не указана версия Minecraft")?;
    let (loader, loader_version) = [
        ("fabric-loader", Loader::Fabric),
        ("quilt-loader", Loader::Quilt),
        ("neoforge", Loader::NeoForge),
        ("forge", Loader::Forge),
    ]
    .iter()
    .find_map(|(key, l)| idx.dependencies.get(*key).map(|v| (*l, Some(v.clone()))))
    .unwrap_or((Loader::Vanilla, None));

    let mut items = Vec::new();
    for f in idx.files {
        if f.env
            .as_ref()
            .and_then(|e| e.get("client"))
            .is_some_and(|c| c == "unsupported")
        {
            continue;
        }
        let Some(dest) = paths::safe_join(inst_dir, &f.path) else {
            bail!("небезопасный путь в сборке: {}", f.path);
        };
        let Some(url) = f.downloads.first() else { continue };
        items.push((
            f.path,
            DlItem {
                url: url.clone(),
                dest,
                sha1: f.hashes.get("sha1").cloned(),
                size: f.file_size,
                verify_existing: true,
            },
        ));
    }
    Ok(PackInfo {
        mc,
        loader,
        loader_version,
        items,
    })
}

fn unique_instance_name(base: &str) -> String {
    let mut name = paths::sanitize(base);
    let mut n = 2;
    while paths::instance_dir(&name).exists() {
        name = format!("{} ({n})", paths::sanitize(base));
        n += 1;
    }
    name
}

/// Скачивает .mrpack выбранного проекта и создаёт из него новую сборку.
pub fn install_modpack(project_id: &str, rep: &Reporter) -> Result<Instance> {
    let v = best(versions_of(project_id, None, None)?).context("у сборки нет версий")?;
    let f = v.primary_file().context("у сборки нет файлов")?;
    let fname = safe_filename(&f.filename).context("некорректное имя файла")?;
    let pack_path = paths::temp().join(&fname);
    rep.status(format!("Скачивание сборки {fname}…"));
    net::download_to(&f.url, &pack_path, f.hashes.get("sha1").map(String::as_str))?;

    let file = fs::File::open(&pack_path)?;
    let mut zip = zip::ZipArchive::new(file).context("файл сборки не является архивом")?;
    let index_text = {
        let mut e = zip
            .by_name("modrinth.index.json")
            .context("в архиве нет modrinth.index.json")?;
        let mut s = String::new();
        e.read_to_string(&mut s)?;
        s
    };

    // Имя папки подбираем заранее, чтобы пути файлов вычислялись от неё.
    let preview: MrIndex = serde_json::from_str(&index_text).context("разбор modrinth.index.json")?;
    let name = unique_instance_name(&preview.name);
    let inst_dir = paths::instance_dir(&name);
    fs::create_dir_all(&inst_dir)?;

    let info = parse_index(&index_text, &inst_dir)?;
    let items: Vec<DlItem> = info.items.into_iter().map(|(_, i)| i).collect();
    download::download_all(items, "Файлы сборки", rep)?;

    // overrides/ и client-overrides/ копируются в папку сборки.
    for i in 0..zip.len() {
        let mut e = zip.by_index(i)?;
        if e.is_dir() {
            continue;
        }
        let ename = String::from_utf8_lossy(e.name_raw()).into_owned();
        let rel = ename
            .strip_prefix("overrides/")
            .or_else(|| ename.strip_prefix("client-overrides/"));
        let Some(rel) = rel else { continue };
        let Some(dest) = paths::safe_join(&inst_dir, rel) else { continue };
        if let Some(p) = dest.parent() {
            fs::create_dir_all(p)?;
        }
        let mut out = fs::File::create(&dest)?;
        std::io::copy(&mut e, &mut out)?;
    }
    let _ = fs::remove_file(&pack_path);

    let mut inst = Instance::new(name, info.mc, info.loader);
    inst.loader_version = info.loader_version;
    Ok(inst)
}

#[cfg(test)]
mod tests {
    use super::*;

    const INDEX: &str = r#"{
        "formatVersion": 1, "game": "minecraft", "versionId": "1.0.0", "name": "Тест Pack",
        "files": [
            {"path": "mods/a.jar", "hashes": {"sha1": "aa"}, "downloads": ["https://cdn.modrinth.com/a.jar"], "fileSize": 10},
            {"path": "mods/server-only.jar", "hashes": {"sha1": "bb"}, "env": {"client": "unsupported", "server": "required"}, "downloads": ["https://cdn.modrinth.com/b.jar"], "fileSize": 5}
        ],
        "dependencies": {"minecraft": "1.20.1", "fabric-loader": "0.15.11"}
    }"#;

    #[test]
    fn parses_mrpack_index() {
        let info = parse_index(INDEX, Path::new("/inst")).unwrap();
        assert_eq!(info.mc, "1.20.1");
        assert_eq!(info.loader, Loader::Fabric);
        assert_eq!(info.loader_version.as_deref(), Some("0.15.11"));
        assert_eq!(info.items.len(), 1, "серверные файлы пропускаются");
        assert_eq!(info.items[0].1.dest, Path::new("/inst/mods/a.jar"));
    }

    #[test]
    fn rejects_path_traversal_in_pack() {
        let bad = INDEX.replace("mods/a.jar", "../../evil.jar");
        assert!(parse_index(&bad, Path::new("/inst")).is_err());
    }

    #[test]
    fn picks_release_over_beta() {
        let mk = |id: &str, t: &str| MVersion {
            id: id.into(),
            project_id: "p".into(),
            version_number: String::new(),
            version_type: t.into(),
            files: vec![],
            dependencies: vec![],
        };
        let b = best(vec![mk("1", "beta"), mk("2", "release"), mk("3", "release")]).unwrap();
        assert_eq!(b.id, "2");
        assert!(best(vec![]).is_none());
    }

    #[test]
    fn filename_sanitizing() {
        assert_eq!(safe_filename("a/b/c.jar").as_deref(), Some("c.jar"));
        assert_eq!(safe_filename("..\\x.jar").as_deref(), Some("x.jar"));
        assert!(safe_filename("..").is_none());
    }
}
