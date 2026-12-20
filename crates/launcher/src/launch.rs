use anyhow::{Context, Result, bail};
use std::fs;
use std::path::PathBuf;
use std::process::Command;
use std::time::Instant;

use crate::auth;
use crate::config::Settings;
use crate::model::{Instance, Loader, is_valid_nick, offline_uuid};
use crate::mojang::{self, ArgCtx, Manifest, Resolved};
use crate::tasks::{Msg, Reporter};
use crate::{download, java, loaders, paths, proc};

pub struct LaunchReq {
    pub inst: Instance,
    pub settings: Settings,
    pub account: Option<auth::Account>,
    pub nickname: String,
    pub manifest: Manifest,
}

struct AuthInfo {
    name: String,
    uuid: String,
    token: String,
    user_type: &'static str,
}

/// Точка входа фонового потока запуска.
pub fn run(req: LaunchReq, rep: Reporter) {
    if let Err(e) = run_inner(&req, &rep) {
        rep.send(Msg::TaskDone(Err(format!("{e:#}"))));
    }
}

fn java_for(res: &Resolved, s: &Settings, rep: &Reporter) -> Result<PathBuf> {
    if !s.java_path.trim().is_empty() {
        return Ok(PathBuf::from(s.java_path.trim()));
    }
    let component = res
        .json
        .java_version
        .as_ref()
        .map(|j| j.component.as_str())
        .unwrap_or("jre-legacy");
    match java::ensure_runtime(component, rep) {
        Ok(p) => Ok(p),
        Err(e) => {
            rep.log(format!(
                "ВНИМАНИЕ: не удалось получить Java от Mojang ({e:#}). Пробую системную Java из PATH."
            ));
            Ok(PathBuf::from("java"))
        }
    }
}

fn fetch_game_files(res: &Resolved, rep: &Reporter) -> Result<mojang::Plan> {
    let plan = mojang::plan_files(res)?;
    download::download_all(plan.items.clone(), "Библиотеки и игра", rep)?;
    Ok(plan)
}

fn run_inner(req: &LaunchReq, rep: &Reporter) -> Result<()> {
    let inst = &req.inst;
    let s = &req.settings;
    fs::create_dir_all(paths::root())?;

    // 1. Вход
    let auth = match &req.account {
        Some(acc) => {
            let acc = if acc.needs_refresh() {
                rep.status("Обновление входа Microsoft…");
                let n = auth::refresh(&s.client_id, acc)?;
                rep.send(Msg::AccountUpdated(n.clone()));
                n
            } else {
                acc.clone()
            };
            AuthInfo {
                name: acc.name,
                uuid: acc.uuid,
                token: acc.access_token,
                user_type: "msa",
            }
        }
        None => {
            if !is_valid_nick(&req.nickname) {
                bail!("Ник: 3–16 символов, латиница, цифры и «_».");
            }
            AuthInfo {
                uuid: offline_uuid(&req.nickname),
                name: req.nickname.clone(),
                token: "0".to_string(),
                user_type: "legacy",
            }
        }
    };

    // 2. Ванильная версия
    rep.status("Получение данных версии…");
    mojang::ensure_vanilla_json(&req.manifest, &inst.mc_version)?;
    let vanilla = mojang::resolve(&inst.mc_version)?;

    // 3. Загрузчик модов
    let version_id = if inst.loader == Loader::Vanilla {
        inst.mc_version.clone()
    } else {
        // Установщикам Forge/NeoForge нужны уже скачанные файлы ванильной версии и Java.
        fetch_game_files(&vanilla, rep)?;
        let java = java_for(&vanilla, s, rep)?;
        let id = loaders::ensure_installed(
            inst.loader,
            &inst.mc_version,
            inst.loader_version.as_deref(),
            inst.resolved_id.as_deref(),
            &java,
            rep,
        )?;
        rep.send(Msg::Resolved {
            instance: inst.name.clone(),
            id: id.clone(),
        });
        id
    };

    // 4. Файлы игры
    let res = mojang::resolve(&version_id)?;
    let java = java_for(&res, s, rep)?;
    let plan = fetch_game_files(&res, rep)?;
    let game_dir = paths::instance_dir(&inst.name);
    fs::create_dir_all(&game_dir)?;
    let assets = mojang::fetch_assets(&res, &game_dir, rep)?;

    let natives_dir = paths::versions().join(&version_id).join("natives");
    mojang::extract_natives(&plan.natives, &natives_dir)?;

    // 5. Команда запуска
    let sep = mojang::classpath_separator();
    let classpath = plan
        .classpath
        .iter()
        .map(|p| p.to_string_lossy().into_owned())
        .collect::<Vec<_>>()
        .join(sep);
    let assets_root = paths::assets();
    let version_type = res.json.kind.clone().unwrap_or_else(|| "release".into());
    let ctx = ArgCtx {
        version_name: &version_id,
        version_type: &version_type,
        game_dir: &game_dir,
        assets_root: &assets_root,
        assets_index: &assets.index_id,
        game_assets: &assets.game_assets,
        natives_dir: &natives_dir,
        classpath: &classpath,
        player_name: &auth.name,
        player_uuid: &auth.uuid,
        access_token: &auth.token,
        user_type: auth.user_type,
    };
    let (jvm_args, game_args) = mojang::build_args(&res.json, &ctx, plan.log_arg.as_deref());

    let mem = inst.memory_mb.unwrap_or(s.memory_mb).max(512);
    let mut args: Vec<String> = vec![format!("-Xmx{mem}M"), format!("-Xms{}M", mem.min(512))];
    args.extend(s.jvm_args.split_whitespace().map(String::from));
    args.extend(jvm_args);
    if res.json.main_class.is_empty() {
        bail!("в version.json не указан главный класс");
    }
    args.push(res.json.main_class.clone());
    args.extend(game_args);

    // Токен в лог не попадает.
    let shown: Vec<String> = args
        .iter()
        .map(|a| if !auth.token.is_empty() && a == &auth.token { "***".into() } else { a.clone() })
        .collect();
    rep.log(format!("Запуск: {} {}", java.display(), shown.join(" ")));

    let mut cmd = Command::new(&java);
    cmd.args(&args).current_dir(&game_dir);
    let start = Instant::now();
    let name = inst.name.clone();
    let status = proc::run_logged(&mut cmd, rep, || {
        rep.send(Msg::GameStarted(name.clone()));
    })
    .with_context(|| format!("запуск Java: {}", java.display()))?;

    rep.send(Msg::GameExited {
        instance: inst.name.clone(),
        secs: start.elapsed().as_secs(),
        code: status.code(),
    });
    Ok(())
}

#[cfg(all(test, unix))]
mod tests {
    use super::*;
    use crate::net;
    use serde_json::json;
    use sha1::{Digest, Sha1};
    use std::collections::HashMap;
    use std::io::{Read, Write};
    use std::net::TcpListener;
    use std::sync::Arc;
    use std::sync::mpsc::channel;

    fn sha(data: &[u8]) -> String {
        net::hex(Sha1::digest(data))
    }

    #[test]
    fn full_launch_pipeline_with_mock_mojang() {
        use std::os::unix::fs::PermissionsExt;
        let home = paths::test_home();
        std::fs::create_dir_all(&home).unwrap();

        let client = b"client-jar-bytes".to_vec();
        let lib = b"library-jar-bytes".to_vec();
        let asset = b"asset-data".to_vec();
        let asset_hash = sha(&asset);
        let index = json!({"objects": {"icons/a.png": {"hash": asset_hash, "size": asset.len()}}})
            .to_string()
            .into_bytes();

        // Порт нужен для ссылок внутри json, поэтому сначала резервируем его.
        let probe = TcpListener::bind("127.0.0.1:0").unwrap();
        let port = probe.local_addr().unwrap().port();
        drop(probe);
        let base = format!("http://127.0.0.1:{port}");

        let version = json!({
            "id": "9.9", "type": "release", "mainClass": "test.Main", "assets": "idx",
            "assetIndex": {"id": "idx", "url": format!("{base}/idx.json"), "sha1": sha(&index), "size": index.len()},
            "downloads": {"client": {"url": format!("{base}/client.jar"), "sha1": sha(&client), "size": client.len()}},
            "libraries": [{"name": "x:y:1", "downloads": {"artifact": {
                "path": "x/y/1/y-1.jar", "url": format!("{base}/lib.jar"), "sha1": sha(&lib), "size": lib.len()}}}],
            "javaVersion": {"component": "jre-test", "majorVersion": 17},
            "arguments": {
                "game": ["--username", "${auth_player_name}", "--uuid", "${auth_uuid}", "--accessToken", "${auth_access_token}"],
                "jvm": ["-Djava.library.path=${natives_directory}", "-cp", "${classpath}"]
            }
        })
        .to_string()
        .into_bytes();

        let mut files = HashMap::new();
        files.insert("/v.json".to_string(), version.clone());
        files.insert("/idx.json".to_string(), index);
        files.insert("/client.jar".to_string(), client);
        files.insert("/lib.jar".to_string(), lib);
        files.insert(
            format!("/{}/{}", &asset_hash[..2], asset_hash),
            asset,
        );
        // Сервер ресурсов Mojang захардкожен, поэтому для объекта кладём файл заранее.
        let obj_dir = paths::assets().join("objects").join(&asset_hash[..2]);
        std::fs::create_dir_all(&obj_dir).unwrap();
        std::fs::write(obj_dir.join(&asset_hash), b"asset-data").unwrap();

        let real_port = {
            let l = TcpListener::bind(("127.0.0.1", port)).unwrap();
            drop(l);
            port
        };
        let served = serve_on(real_port, files);
        assert_eq!(served, port);

        // Поддельная Java: печатает аргументы и завершается.
        let fake_java = home.join("fake-java.sh");
        std::fs::write(&fake_java, "#!/bin/sh\necho \"ARGS: $@\"\necho \"to-stderr\" >&2\nexit 0\n").unwrap();
        std::fs::set_permissions(&fake_java, std::fs::Permissions::from_mode(0o755)).unwrap();

        let manifest: Manifest = serde_json::from_value(json!({
            "latest": {"release": "9.9", "snapshot": "9.9"},
            "versions": [{"id": "9.9", "type": "release", "url": format!("{base}/v.json"), "sha1": sha(&version)}]
        }))
        .unwrap();

        let settings = Settings {
            java_path: fake_java.to_string_lossy().into_owned(),
            ..Settings::default()
        };
        let req = LaunchReq {
            inst: Instance::new("LaunchTest", "9.9", Loader::Vanilla),
            settings,
            account: None,
            nickname: "Steve".into(),
            manifest,
        };

        let (tx, rx) = channel();
        let rep = Reporter { tx, ctx: eframe::egui::Context::default() };
        run_inner(&req, &rep).expect("запуск должен пройти");
        drop(rep);

        let msgs: Vec<Msg> = rx.try_iter().collect();
        let logs: Vec<&String> = msgs.iter().filter_map(|m| if let Msg::Log(l) = m { Some(l) } else { None }).collect();
        assert!(msgs.iter().any(|m| matches!(m, Msg::GameStarted(n) if n == "LaunchTest")), "нет GameStarted");
        assert!(msgs.iter().any(|m| matches!(m, Msg::GameExited { code: Some(0), .. })), "нет GameExited с кодом 0");
        let args_line = logs.iter().find(|l| l.starts_with("ARGS:")).expect("вывод Java не дошёл до консоли");
        assert!(args_line.contains("--username Steve"));
        assert!(args_line.contains(&offline_uuid("Steve")));
        assert!(args_line.contains("-Xmx2048M"));
        assert!(args_line.contains("test.Main"));
        assert!(args_line.contains("x/y/1/y-1.jar"), "библиотека должна быть в classpath");
        assert!(logs.iter().any(|l| l.as_str() == "to-stderr"), "stderr не перехвачен");
        // токен не светится в логе запуска
        let launch_line = logs.iter().find(|l| l.starts_with("Запуск:")).unwrap();
        assert!(launch_line.contains("--accessToken ***"));

        assert!(paths::libraries().join("x/y/1/y-1.jar").exists());
        assert!(paths::versions().join("9.9/9.9.jar").exists());
        assert!(paths::instance_dir("LaunchTest").exists());
    }

    /// Мини-HTTP-сервер, имитирующий серверы Mojang, на конкретном порту.
    fn serve_on(port: u16, files: HashMap<String, Vec<u8>>) -> u16 {
        let listener = TcpListener::bind(("127.0.0.1", port)).unwrap();
        let files = Arc::new(files);
        std::thread::spawn(move || {
            for stream in listener.incoming().flatten() {
                let files = files.clone();
                std::thread::spawn(move || {
                    let mut stream = stream;
                    let mut buf = [0u8; 4096];
                    let n = stream.read(&mut buf).unwrap_or(0);
                    let req = String::from_utf8_lossy(&buf[..n]);
                    let path = req.split_whitespace().nth(1).unwrap_or("/").to_string();
                    match files.get(&path) {
                        Some(body) => {
                            let head = format!(
                                "HTTP/1.1 200 OK\r\nContent-Length: {}\r\nConnection: close\r\n\r\n",
                                body.len()
                            );
                            let _ = stream.write_all(head.as_bytes());
                            let _ = stream.write_all(body);
                        }
                        None => {
                            let _ = stream.write_all(
                                b"HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n",
                            );
                        }
                    }
                });
            }
        });
        port
    }
}
