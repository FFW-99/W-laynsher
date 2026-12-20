use anyhow::{Context, Result, bail};
use serde::Deserialize;
use serde_json::Value;
use std::collections::{HashMap, HashSet};
use std::fs;
use std::path::{Path, PathBuf};

use crate::download::{self, DlItem};
use crate::tasks::Reporter;
use crate::{net, paths};

pub const MANIFEST_URL: &str = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
const RESOURCES_URL: &str = "https://resources.download.minecraft.net";
const DEFAULT_LIB_URL: &str = "https://libraries.minecraft.net/";

// ───────────────────────── манифест ─────────────────────────

#[derive(Debug, Clone, Deserialize)]
pub struct Manifest {
    pub latest: Latest,
    pub versions: Vec<VersionEntry>,
}

#[derive(Debug, Clone, Deserialize)]
#[allow(dead_code)]
pub struct Latest {
    pub release: String,
    pub snapshot: String,
}

#[derive(Debug, Clone, Deserialize)]
pub struct VersionEntry {
    pub id: String,
    #[serde(rename = "type")]
    pub kind: String,
    pub url: String,
    #[serde(default)]
    pub sha1: String,
}

impl Manifest {
    pub fn find(&self, id: &str) -> Option<&VersionEntry> {
        self.versions.iter().find(|v| v.id == id)
    }
}

pub fn fetch_manifest() -> Result<Manifest> {
    net::get_json(MANIFEST_URL)
}

pub fn version_json_path(id: &str) -> PathBuf {
    paths::versions().join(id).join(format!("{id}.json"))
}

pub fn ensure_vanilla_json(manifest: &Manifest, id: &str) -> Result<()> {
    let p = version_json_path(id);
    if p.exists() {
        return Ok(());
    }
    let e = manifest
        .find(id)
        .with_context(|| format!("версии {id} нет в списке Mojang"))?;
    net::download_to(&e.url, &p, Some(&e.sha1))
}

// ───────────────────────── правила ─────────────────────────

pub fn current_os() -> &'static str {
    if cfg!(windows) {
        "windows"
    } else if cfg!(target_os = "macos") {
        "osx"
    } else {
        "linux"
    }
}

fn current_arch() -> &'static str {
    if cfg!(target_arch = "x86") {
        "x86"
    } else if cfg!(target_arch = "aarch64") {
        "arm64"
    } else {
        "x86_64"
    }
}

#[derive(Debug, Clone, Deserialize)]
pub struct Rule {
    pub action: String,
    #[serde(default)]
    pub os: Option<OsRule>,
    #[serde(default)]
    pub features: Option<HashMap<String, bool>>,
}

#[derive(Debug, Clone, Deserialize)]
pub struct OsRule {
    pub name: Option<String>,
    pub arch: Option<String>,
}

fn os_matches(o: &OsRule) -> bool {
    if let Some(n) = &o.name
        && n != current_os()
    {
        return false;
    }
    if let Some(a) = &o.arch
        && a != current_arch()
    {
        return false;
    }
    true
}

/// Правила Mojang: по умолчанию запрещено, каждое подходящее правило переопределяет результат.
/// Все «фичи» (демо, свой размер окна, quick play) у нас выключены.
pub fn rules_allow(rules: &[Rule]) -> bool {
    if rules.is_empty() {
        return true;
    }
    let mut allowed = false;
    for r in rules {
        let os_ok = r.os.as_ref().is_none_or(os_matches);
        let feat_ok = r.features.as_ref().is_none_or(|f| f.values().all(|v| !*v));
        if os_ok && feat_ok {
            allowed = r.action == "allow";
        }
    }
    allowed
}

// ───────────────────────── version.json ─────────────────────────

#[derive(Debug, Clone, Deserialize)]
#[serde(untagged)]
pub enum StrOrVec {
    One(String),
    Many(Vec<String>),
}

#[derive(Debug, Clone, Deserialize)]
#[serde(untagged)]
pub enum Arg {
    Plain(String),
    Ruled { rules: Vec<Rule>, value: StrOrVec },
}

#[derive(Debug, Clone, Deserialize, Default)]
pub struct Arguments {
    #[serde(default)]
    pub game: Vec<Arg>,
    #[serde(default)]
    pub jvm: Vec<Arg>,
}

#[derive(Debug, Clone, Deserialize)]
pub struct Artifact {
    pub path: Option<String>,
    #[serde(default)]
    pub url: String,
    pub sha1: Option<String>,
    pub size: Option<u64>,
}

#[derive(Debug, Clone, Deserialize, Default)]
pub struct LibDownloads {
    pub artifact: Option<Artifact>,
    pub classifiers: Option<HashMap<String, Artifact>>,
}

#[derive(Debug, Clone, Deserialize, Default)]
pub struct Extract {
    #[serde(default)]
    pub exclude: Vec<String>,
}

#[derive(Debug, Clone, Deserialize, Default)]
pub struct Library {
    pub name: String,
    pub downloads: Option<LibDownloads>,
    pub rules: Option<Vec<Rule>>,
    pub natives: Option<HashMap<String, String>>,
    pub extract: Option<Extract>,
    pub url: Option<String>,
    pub sha1: Option<String>,
    pub size: Option<u64>,
}

#[derive(Debug, Clone)]
pub struct FileRef {
    pub path: String,
    pub url: String,
    pub sha1: Option<String>,
    pub size: u64,
}

/// `group:artifact:version[:classifier][@ext]` → путь в maven-репозитории.
pub fn maven_path(name: &str) -> String {
    let (coords, ext) = name.split_once('@').unwrap_or((name, "jar"));
    let p: Vec<&str> = coords.split(':').collect();
    if p.len() < 3 {
        return name.to_string();
    }
    let (g, a, v) = (p[0], p[1], p[2]);
    let class = p.get(3).map(|c| format!("-{c}")).unwrap_or_default();
    format!("{}/{a}/{v}/{a}-{v}{class}.{ext}", g.replace('.', "/"))
}

fn with_slash(s: &str) -> String {
    if s.ends_with('/') {
        s.to_string()
    } else {
        format!("{s}/")
    }
}

impl Library {
    pub fn allowed(&self) -> bool {
        self.rules.as_deref().is_none_or(rules_allow)
    }

    /// Ключ для устранения дублей: `группа:артефакт[:классификатор]` без версии.
    pub fn key(&self) -> String {
        let p: Vec<&str> = self.name.split('@').next().unwrap_or("").split(':').collect();
        match p.as_slice() {
            [g, a, _v, c, ..] => format!("{g}:{a}:{c}"),
            [g, a, ..] => format!("{g}:{a}"),
            _ => self.name.clone(),
        }
    }

    /// Основной jar библиотеки (идёт в classpath).
    pub fn artifact(&self) -> Option<FileRef> {
        if let Some(a) = self.downloads.as_ref().and_then(|d| d.artifact.as_ref()) {
            return Some(FileRef {
                path: a.path.clone().unwrap_or_else(|| maven_path(&self.name)),
                url: a.url.clone(),
                sha1: a.sha1.clone(),
                size: a.size.unwrap_or(0),
            });
        }
        if self.downloads.is_some() {
            // только classifiers (старые natives)
            return None;
        }
        // Библиотеки Fabric/Quilt/Forge без блока downloads: адрес берётся из maven-имени.
        let path = maven_path(&self.name);
        let base = self.url.as_deref().unwrap_or(DEFAULT_LIB_URL);
        Some(FileRef {
            url: format!("{}{path}", with_slash(base)),
            path,
            sha1: self.sha1.clone(),
            size: self.size.unwrap_or(0),
        })
    }

    /// Старый формат natives: отдельный jar с нативными библиотеками под текущую ОС.
    pub fn native(&self) -> Option<FileRef> {
        let map = self.natives.as_ref()?;
        let arch = if cfg!(target_pointer_width = "64") { "64" } else { "32" };
        let class = map.get(current_os())?.replace("${arch}", arch);
        let a = self.downloads.as_ref()?.classifiers.as_ref()?.get(&class)?;
        Some(FileRef {
            path: a
                .path
                .clone()
                .unwrap_or_else(|| maven_path(&format!("{}:{class}", self.name))),
            url: a.url.clone(),
            sha1: a.sha1.clone(),
            size: a.size.unwrap_or(0),
        })
    }
}

#[derive(Debug, Clone, Deserialize)]
pub struct AssetIndexRef {
    pub id: String,
    #[serde(default)]
    pub url: String,
    pub sha1: Option<String>,
    pub size: Option<u64>,
}

#[derive(Debug, Clone, Deserialize)]
pub struct JarDownload {
    pub url: String,
    pub sha1: Option<String>,
    pub size: Option<u64>,
}

#[derive(Debug, Clone, Deserialize, Default)]
pub struct VDownloads {
    pub client: Option<JarDownload>,
}

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
#[allow(dead_code)]
pub struct JavaVersion {
    pub component: String,
    #[serde(default)]
    pub major_version: u32,
}

#[derive(Debug, Clone, Deserialize)]
pub struct LogFile {
    pub id: String,
    pub url: String,
    pub sha1: Option<String>,
    pub size: Option<u64>,
}

#[derive(Debug, Clone, Deserialize)]
pub struct LogClient {
    pub argument: String,
    pub file: LogFile,
}

#[derive(Debug, Clone, Deserialize)]
pub struct Logging {
    pub client: Option<LogClient>,
}

#[derive(Debug, Clone, Deserialize, Default)]
#[serde(rename_all = "camelCase")]
#[allow(dead_code)]
pub struct VersionJson {
    #[serde(default)]
    pub id: String,
    #[serde(default)]
    pub main_class: String,
    pub minecraft_arguments: Option<String>,
    pub arguments: Option<Arguments>,
    #[serde(default)]
    pub libraries: Vec<Library>,
    pub asset_index: Option<AssetIndexRef>,
    pub assets: Option<String>,
    pub downloads: Option<VDownloads>,
    pub java_version: Option<JavaVersion>,
    pub logging: Option<Logging>,
    #[serde(rename = "type")]
    pub kind: Option<String>,
}

pub struct Resolved {
    pub json: VersionJson,
    /// Версия, чей client.jar используется (корень цепочки inheritsFrom).
    pub jar_id: String,
}

/// Склеивает родительскую версию (ванильную) и дочернюю (Fabric/Forge...).
pub fn merge(mut parent: Value, child: Value) -> Value {
    let Value::Object(c) = child else {
        return parent;
    };
    let Some(p) = parent.as_object_mut() else {
        return Value::Object(c);
    };
    for (k, v) in c {
        match k.as_str() {
            "libraries" => {
                // Библиотеки дочерней версии идут первыми: при дублях побеждают они.
                let mut libs = v.as_array().cloned().unwrap_or_default();
                if let Some(pl) = p.get("libraries").and_then(|x| x.as_array()) {
                    libs.extend(pl.iter().cloned());
                }
                p.insert(k, Value::Array(libs));
            }
            "arguments" => {
                let mut merged = p
                    .get("arguments")
                    .cloned()
                    .unwrap_or_else(|| Value::Object(Default::default()));
                if let (Some(m), Some(cv)) = (merged.as_object_mut(), v.as_object()) {
                    for key in ["game", "jvm"] {
                        if let Some(ca) = cv.get(key).and_then(|x| x.as_array()) {
                            let mut arr = m
                                .get(key)
                                .and_then(|x| x.as_array())
                                .cloned()
                                .unwrap_or_default();
                            arr.extend(ca.iter().cloned());
                            m.insert(key.to_string(), Value::Array(arr));
                        }
                    }
                }
                p.insert(k, merged);
            }
            _ => {
                p.insert(k, v);
            }
        }
    }
    parent
}

fn load_merged(id: &str, depth: u8) -> Result<(Value, String)> {
    if depth > 8 {
        bail!("слишком длинная цепочка inheritsFrom у версии {id}");
    }
    let path = version_json_path(id);
    let text = fs::read_to_string(&path)
        .with_context(|| format!("чтение {}", path.display()))?;
    let child: Value =
        serde_json::from_str(&text).with_context(|| format!("разбор {}", path.display()))?;
    let parent_id = child
        .get("inheritsFrom")
        .and_then(|v| v.as_str())
        .map(String::from);
    match parent_id {
        None => Ok((child, id.to_string())),
        Some(pid) => {
            let (parent, jar) = load_merged(&pid, depth + 1)?;
            Ok((merge(parent, child), jar))
        }
    }
}

pub fn resolve(id: &str) -> Result<Resolved> {
    let (val, jar_id) = load_merged(id, 0)?;
    let json: VersionJson = serde_json::from_value(val)
        .with_context(|| format!("структура version.json версии {id}"))?;
    Ok(Resolved { json, jar_id })
}

// ───────────────────────── план загрузки ─────────────────────────

pub struct Plan {
    pub items: Vec<DlItem>,
    pub classpath: Vec<PathBuf>,
    /// (jar с natives, исключения при распаковке)
    pub natives: Vec<(PathBuf, Vec<String>)>,
    pub log_arg: Option<String>,
}

fn lib_item(f: &FileRef, dest: PathBuf) -> DlItem {
    DlItem {
        url: f.url.clone(),
        dest,
        sha1: f.sha1.clone(),
        size: f.size,
        verify_existing: true,
    }
}

pub fn plan_files(res: &Resolved) -> Result<Plan> {
    let mut items = Vec::new();
    let mut classpath = Vec::new();
    let mut natives = Vec::new();
    let mut seen: HashSet<String> = HashSet::new();
    let libs_dir = paths::libraries();

    for lib in &res.json.libraries {
        if !lib.allowed() {
            continue;
        }
        if let Some(a) = lib.artifact()
            && seen.insert(lib.key())
        {
            let dest = paths::safe_join(&libs_dir, &a.path)
                .with_context(|| format!("небезопасный путь библиотеки {}", a.path))?;
            classpath.push(dest.clone());
            items.push(lib_item(&a, dest));
        }
        if let Some(n) = lib.native() {
            let dest = paths::safe_join(&libs_dir, &n.path)
                .with_context(|| format!("небезопасный путь natives {}", n.path))?;
            items.push(lib_item(&n, dest.clone()));
            let exclude = lib.extract.as_ref().map(|e| e.exclude.clone()).unwrap_or_default();
            natives.push((dest, exclude));
        }
    }

    let jar_path = paths::versions()
        .join(&res.jar_id)
        .join(format!("{}.jar", res.jar_id));
    if let Some(c) = res.json.downloads.as_ref().and_then(|d| d.client.as_ref()) {
        items.push(DlItem {
            url: c.url.clone(),
            dest: jar_path.clone(),
            sha1: c.sha1.clone(),
            size: c.size.unwrap_or(0),
            verify_existing: true,
        });
    }
    classpath.push(jar_path);

    let mut log_arg = None;
    if let Some(lc) = res.json.logging.as_ref().and_then(|l| l.client.as_ref()) {
        let dest = paths::assets().join("log_configs").join(&lc.file.id);
        items.push(DlItem {
            url: lc.file.url.clone(),
            dest: dest.clone(),
            sha1: lc.file.sha1.clone(),
            size: lc.file.size.unwrap_or(0),
            verify_existing: true,
        });
        log_arg = Some(lc.argument.replace("${path}", &dest.to_string_lossy()));
    }

    Ok(Plan {
        items,
        classpath,
        natives,
        log_arg,
    })
}

/// Распаковывает natives-jar'ы в папку (без META-INF и исключений).
pub fn extract_natives(natives: &[(PathBuf, Vec<String>)], dir: &Path) -> Result<()> {
    fs::create_dir_all(dir)?;
    for (jar, exclude) in natives {
        let f = fs::File::open(jar).with_context(|| format!("открытие {}", jar.display()))?;
        let mut zip = zip::ZipArchive::new(f)
            .with_context(|| format!("чтение архива {}", jar.display()))?;
        for i in 0..zip.len() {
            let mut entry = zip.by_index(i)?;
            if entry.is_dir() {
                continue;
            }
            let name = String::from_utf8_lossy(entry.name_raw()).into_owned();
            if name.starts_with("META-INF") || exclude.iter().any(|e| name.starts_with(e.as_str()))
            {
                continue;
            }
            let Some(dest) = paths::safe_join(dir, &name) else {
                continue;
            };
            if let Ok(md) = fs::metadata(&dest)
                && md.len() == entry.size()
            {
                continue; // уже распаковано (файл может быть занят запущенной игрой)
            }
            if let Some(p) = dest.parent() {
                fs::create_dir_all(p)?;
            }
            let mut out = fs::File::create(&dest)
                .with_context(|| format!("запись {}", dest.display()))?;
            std::io::copy(&mut entry, &mut out)?;
        }
    }
    Ok(())
}

// ───────────────────────── ресурсы (assets) ─────────────────────────

#[derive(Deserialize)]
struct AssetObj {
    hash: String,
    #[serde(default)]
    size: u64,
}

#[derive(Deserialize)]
struct AssetIndex {
    objects: HashMap<String, AssetObj>,
    #[serde(default, rename = "virtual")]
    is_virtual: bool,
    #[serde(default)]
    map_to_resources: bool,
}

pub struct AssetsInfo {
    pub index_id: String,
    /// Для старых версий: папка с «виртуальными» ресурсами.
    pub game_assets: PathBuf,
}

pub fn fetch_assets(res: &Resolved, game_dir: &Path, rep: &Reporter) -> Result<AssetsInfo> {
    let ai = res
        .json
        .asset_index
        .as_ref()
        .context("в version.json нет assetIndex")?;
    let root = paths::assets();
    let idx_path = root.join("indexes").join(format!("{}.json", ai.id));
    let idx_item = DlItem {
        url: ai.url.clone(),
        dest: idx_path.clone(),
        sha1: ai.sha1.clone(),
        size: ai.size.unwrap_or(0),
        verify_existing: true,
    };
    if download::needs_download(&idx_item) {
        net::download_to(&idx_item.url, &idx_item.dest, idx_item.sha1.as_deref())?;
    }
    let text = fs::read_to_string(&idx_path)?;
    let index: AssetIndex = serde_json::from_str(&text).context("разбор индекса ресурсов")?;

    let mut seen = HashSet::new();
    let mut items = Vec::new();
    for obj in index.objects.values() {
        if obj.hash.len() < 2 || !seen.insert(obj.hash.clone()) {
            continue;
        }
        let prefix = &obj.hash[..2];
        items.push(DlItem {
            url: format!("{RESOURCES_URL}/{prefix}/{}", obj.hash),
            dest: root.join("objects").join(prefix).join(&obj.hash),
            sha1: Some(obj.hash.clone()),
            size: obj.size,
            verify_existing: false,
        });
    }
    download::download_all(items, "Ресурсы игры", rep)?;

    let virtual_dir = root.join("virtual").join("legacy");
    if index.is_virtual || index.map_to_resources {
        let target = if index.map_to_resources {
            game_dir.join("resources")
        } else {
            virtual_dir.clone()
        };
        for (name, obj) in &index.objects {
            let Some(dest) = paths::safe_join(&target, name) else {
                continue;
            };
            if dest.exists() {
                continue;
            }
            let src = root.join("objects").join(&obj.hash[..2]).join(&obj.hash);
            if let Some(p) = dest.parent() {
                fs::create_dir_all(p)?;
            }
            fs::copy(&src, &dest)?;
        }
    }

    Ok(AssetsInfo {
        index_id: ai.id.clone(),
        game_assets: virtual_dir,
    })
}

// ───────────────────────── аргументы запуска ─────────────────────────

pub struct ArgCtx<'a> {
    pub version_name: &'a str,
    pub version_type: &'a str,
    pub game_dir: &'a Path,
    pub assets_root: &'a Path,
    pub assets_index: &'a str,
    pub game_assets: &'a Path,
    pub natives_dir: &'a Path,
    pub classpath: &'a str,
    pub player_name: &'a str,
    pub player_uuid: &'a str,
    pub access_token: &'a str,
    pub user_type: &'a str,
}

pub fn classpath_separator() -> &'static str {
    if cfg!(windows) { ";" } else { ":" }
}

fn collect_args(list: &[Arg]) -> Vec<String> {
    let mut out = Vec::new();
    for a in list {
        match a {
            Arg::Plain(s) => out.push(s.clone()),
            Arg::Ruled { rules, value } => {
                if rules_allow(rules) {
                    match value {
                        StrOrVec::One(s) => out.push(s.clone()),
                        StrOrVec::Many(v) => out.extend(v.iter().cloned()),
                    }
                }
            }
        }
    }
    out
}

fn substitute(s: &str, vars: &[(&str, String)]) -> String {
    let mut out = s.to_string();
    for (k, v) in vars {
        out = out.replace(&format!("${{{k}}}"), v);
    }
    out
}

/// Возвращает (JVM-аргументы, аргументы игры). Главный класс добавляет вызывающий.
pub fn build_args(
    json: &VersionJson,
    ctx: &ArgCtx,
    log_arg: Option<&str>,
) -> (Vec<String>, Vec<String>) {
    let vars: Vec<(&str, String)> = vec![
        ("auth_player_name", ctx.player_name.to_string()),
        ("version_name", ctx.version_name.to_string()),
        ("game_directory", ctx.game_dir.to_string_lossy().into_owned()),
        ("assets_root", ctx.assets_root.to_string_lossy().into_owned()),
        ("assets_index_name", ctx.assets_index.to_string()),
        ("auth_uuid", ctx.player_uuid.to_string()),
        ("auth_access_token", ctx.access_token.to_string()),
        ("auth_session", ctx.access_token.to_string()),
        ("user_type", ctx.user_type.to_string()),
        ("version_type", ctx.version_type.to_string()),
        ("natives_directory", ctx.natives_dir.to_string_lossy().into_owned()),
        ("launcher_name", "w-Launcher".to_string()),
        ("launcher_version", env!("CARGO_PKG_VERSION").to_string()),
        ("classpath", ctx.classpath.to_string()),
        ("library_directory", paths::libraries().to_string_lossy().into_owned()),
        ("classpath_separator", classpath_separator().to_string()),
        ("game_assets", ctx.game_assets.to_string_lossy().into_owned()),
        ("user_properties", "{}".to_string()),
        ("clientid", String::new()),
        ("auth_xuid", "0".to_string()),
    ];

    let (mut jvm, game) = match (&json.arguments, &json.minecraft_arguments) {
        (Some(a), _) => (collect_args(&a.jvm), collect_args(&a.game)),
        (None, Some(old)) => (
            vec![
                "-Djava.library.path=${natives_directory}".to_string(),
                "-Dminecraft.launcher.brand=${launcher_name}".to_string(),
                "-Dminecraft.launcher.version=${launcher_version}".to_string(),
                "-cp".to_string(),
                "${classpath}".to_string(),
            ],
            old.split_whitespace().map(String::from).collect(),
        ),
        (None, None) => (Vec::new(), Vec::new()),
    };

    if let Some(l) = log_arg {
        jvm.push(l.to_string());
    }
    let jvm = jvm.iter().map(|s| substitute(s, &vars)).collect();
    let game = game.iter().map(|s| substitute(s, &vars)).collect();
    (jvm, game)
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    fn rule(action: &str, os: Option<&str>) -> Rule {
        Rule {
            action: action.into(),
            os: os.map(|n| OsRule {
                name: Some(n.into()),
                arch: None,
            }),
            features: None,
        }
    }

    #[test]
    fn rules_default_deny_and_override() {
        assert!(rules_allow(&[]));
        assert!(rules_allow(&[rule("allow", None)]));
        assert!(!rules_allow(&[rule("allow", Some("some-other-os"))]));
        // allow для всех, но запрет для текущей ОС
        assert!(!rules_allow(&[rule("allow", None), rule("disallow", Some(current_os()))]));
        assert!(rules_allow(&[rule("allow", None), rule("disallow", Some("some-other-os"))]));
    }

    #[test]
    fn features_are_disabled() {
        let r = Rule {
            action: "allow".into(),
            os: None,
            features: Some(HashMap::from([("is_demo_user".to_string(), true)])),
        };
        assert!(!rules_allow(&[r]));
    }

    #[test]
    fn maven_paths() {
        assert_eq!(
            maven_path("net.fabricmc:fabric-loader:0.15.11"),
            "net/fabricmc/fabric-loader/0.15.11/fabric-loader-0.15.11.jar"
        );
        assert_eq!(
            maven_path("org.lwjgl:lwjgl:3.3.3:natives-windows"),
            "org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3-natives-windows.jar"
        );
        assert_eq!(maven_path("a.b:c:1.0@zip"), "a/b/c/1.0/c-1.0.zip");
    }

    #[test]
    fn library_without_downloads_uses_maven_url() {
        let lib: Library = serde_json::from_value(json!({
            "name": "net.fabricmc:intermediary:1.20.1",
            "url": "https://maven.fabricmc.net/"
        }))
        .unwrap();
        let a = lib.artifact().unwrap();
        assert_eq!(a.url, "https://maven.fabricmc.net/net/fabricmc/intermediary/1.20.1/intermediary-1.20.1.jar");
        assert_eq!(lib.key(), "net.fabricmc:intermediary");
    }

    #[test]
    fn legacy_natives_selected_for_current_os() {
        let lib: Library = serde_json::from_value(json!({
            "name": "org.lwjgl.lwjgl:lwjgl-platform:2.9.4",
            "natives": {"linux": "natives-linux", "windows": "natives-windows", "osx": "natives-osx"},
            "downloads": {"classifiers": {
                "natives-linux": {"path": "p/linux.jar", "url": "u/linux", "sha1": "a", "size": 1},
                "natives-windows": {"path": "p/win.jar", "url": "u/win", "sha1": "b", "size": 2},
                "natives-osx": {"path": "p/osx.jar", "url": "u/osx", "sha1": "c", "size": 3}
            }}
        }))
        .unwrap();
        assert!(lib.artifact().is_none());
        let n = lib.native().unwrap();
        let expected = match current_os() {
            "windows" => "p/win.jar",
            "osx" => "p/osx.jar",
            _ => "p/linux.jar",
        };
        assert_eq!(n.path, expected);
    }

    #[test]
    fn merge_child_libraries_first_and_args_appended() {
        let parent = json!({
            "id": "1.20.1", "mainClass": "net.minecraft.client.main.Main",
            "libraries": [{"name": "a:b:1"}],
            "arguments": {"game": ["--a"], "jvm": ["-Xa"]},
            "assets": "5"
        });
        let child = json!({
            "id": "fabric-loader-0.15-1.20.1", "inheritsFrom": "1.20.1",
            "mainClass": "net.fabricmc.loader.impl.launch.knot.KnotClient",
            "libraries": [{"name": "c:d:2"}],
            "arguments": {"game": ["--b"], "jvm": ["-Xb"]}
        });
        let m = merge(parent, child);
        assert_eq!(m["mainClass"], "net.fabricmc.loader.impl.launch.knot.KnotClient");
        assert_eq!(m["assets"], "5");
        assert_eq!(m["libraries"][0]["name"], "c:d:2");
        assert_eq!(m["libraries"][1]["name"], "a:b:1");
        assert_eq!(m["arguments"]["game"], json!(["--a", "--b"]));
        assert_eq!(m["arguments"]["jvm"], json!(["-Xa", "-Xb"]));
    }

    #[test]
    fn modern_arguments_are_built_and_substituted() {
        let json: VersionJson = serde_json::from_value(json!({
            "id": "1.20.1", "mainClass": "M",
            "arguments": {
                "game": [
                    "--username", "${auth_player_name}",
                    {"rules": [{"action": "allow", "features": {"is_demo_user": true}}], "value": "--demo"},
                    {"rules": [{"action": "allow", "features": {"has_custom_resolution": true}}], "value": ["--width", "${resolution_width}"]}
                ],
                "jvm": [
                    {"rules": [{"action": "allow", "os": {"name": "some-other-os"}}], "value": "-XBad"},
                    "-Djava.library.path=${natives_directory}", "-cp", "${classpath}"
                ]
            }
        }))
        .unwrap();
        let ctx = ArgCtx {
            version_name: "1.20.1", version_type: "release",
            game_dir: Path::new("/g"), assets_root: Path::new("/a"),
            assets_index: "5", game_assets: Path::new("/va"),
            natives_dir: Path::new("/n"), classpath: "/cp.jar",
            player_name: "Steve", player_uuid: "u", access_token: "t", user_type: "msa",
        };
        let (jvm, game) = build_args(&json, &ctx, Some("-Dlog=x"));
        assert_eq!(game, vec!["--username", "Steve"]);
        assert_eq!(jvm, vec!["-Djava.library.path=/n", "-cp", "/cp.jar", "-Dlog=x"]);
    }

    #[test]
    fn legacy_arguments_get_default_jvm() {
        let json: VersionJson = serde_json::from_value(json!({
            "id": "1.7.10", "mainClass": "M",
            "minecraftArguments": "--username ${auth_player_name} --session ${auth_session}"
        }))
        .unwrap();
        let ctx = ArgCtx {
            version_name: "1.7.10", version_type: "release",
            game_dir: Path::new("/g"), assets_root: Path::new("/a"),
            assets_index: "pre-1.6", game_assets: Path::new("/va"),
            natives_dir: Path::new("/n"), classpath: "/cp.jar",
            player_name: "Steve", player_uuid: "u", access_token: "tok", user_type: "legacy",
        };
        let (jvm, game) = build_args(&json, &ctx, None);
        assert!(jvm.contains(&"-Djava.library.path=/n".to_string()));
        assert!(jvm.windows(2).any(|w| w == ["-cp", "/cp.jar"]));
        assert_eq!(game, vec!["--username", "Steve", "--session", "tok"]);
    }
}
