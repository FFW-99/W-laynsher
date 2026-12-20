// Без чёрного окна консоли на Windows.
#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod crash;

use anyhow::{Context, Result, bail};
use directories::{BaseDirs, UserDirs};
use eframe::egui;
use std::io::{Read, Write};
use std::path::{Component, Path, PathBuf};
use std::process::Command;
use std::sync::{Arc, Mutex};

/// Репозиторий GitHub с релизами. Задаётся при сборке: `WLAUNCHER_REPO=owner/repo (по умолчанию FFW-99/W-laynsher)`.
const REPO: &str = match option_env!("WLAUNCHER_REPO") {
    Some(r) => r,
    None => "FFW-99/W-laynsher",
};

fn asset_name() -> &'static str {
    if cfg!(windows) {
        "w-launcher-windows.zip"
    } else if cfg!(target_os = "macos") {
        "w-launcher-macos.zip"
    } else {
        "w-launcher-linux.zip"
    }
}

fn exe_name() -> &'static str {
    if cfg!(windows) { "w-launcher.exe" } else { "w-launcher" }
}

fn default_zip_url() -> String {
    if REPO.is_empty() {
        String::new()
    } else {
        format!("https://github.com/{REPO}/releases/latest/download/{}", asset_name())
    }
}

fn default_install_dir() -> PathBuf {
    BaseDirs::new()
        .map(|d| d.data_local_dir().join("w-Launcher"))
        .unwrap_or_else(|| PathBuf::from("w-Launcher"))
}

#[derive(Clone, Default)]
struct Progress {
    text: String,
    fraction: Option<f32>,
    done: bool,
    error: Option<String>,
    launcher: Option<PathBuf>,
}

struct Options {
    url: String,
    dir: PathBuf,
    desktop: bool,
    start_menu: bool,
    run_after: bool,
}

/// Безопасное объединение пути из архива с папкой установки (защита от zip-slip).
fn safe_join(base: &Path, rel: &str) -> Option<PathBuf> {
    let rel = rel.replace('\\', "/");
    let mut out = base.to_path_buf();
    for c in Path::new(&rel).components() {
        match c {
            Component::Normal(p) => out.push(p),
            Component::CurDir => {}
            _ => return None,
        }
    }
    if out == base { None } else { Some(out) }
}

fn set(p: &Arc<Mutex<Progress>>, ctx: &egui::Context, f: impl FnOnce(&mut Progress)) {
    f(&mut p.lock().unwrap());
    ctx.request_repaint();
}

fn download(url: &str, p: &Arc<Mutex<Progress>>, ctx: &egui::Context) -> Result<Vec<u8>> {
    let client = reqwest::blocking::Client::builder()
        .user_agent(concat!("w-Installer/", env!("CARGO_PKG_VERSION")))
        .connect_timeout(std::time::Duration::from_secs(15))
        .timeout(std::time::Duration::from_secs(900))
        .build()?;
    let mut resp = client
        .get(url)
        .send()
        .with_context(|| format!("не удалось подключиться к {url}"))?
        .error_for_status()
        .with_context(|| format!("сервер отклонил запрос {url} (проверьте, что релиз опубликован)"))?;
    let total = resp.content_length();
    let mut data = Vec::with_capacity(total.unwrap_or(0) as usize);
    let mut buf = [0u8; 65536];
    loop {
        let n = resp.read(&mut buf)?;
        if n == 0 {
            break;
        }
        data.extend_from_slice(&buf[..n]);
        let frac = total.map(|t| data.len() as f32 / t.max(1) as f32);
        set(p, ctx, |s| {
            s.text = format!("Скачивание: {:.1} МБ", data.len() as f64 / 1_048_576.0);
            s.fraction = frac;
        });
    }
    Ok(data)
}

/// ZIP можно взять по ссылке (http/https) или из файла на диске.
fn fetch(src: &str, p: &Arc<Mutex<Progress>>, ctx: &egui::Context) -> Result<Vec<u8>> {
    let src = src.trim().trim_matches('"');
    if src.starts_with("http://") || src.starts_with("https://") {
        return download(src, p, ctx);
    }
    set(p, ctx, |s| s.text = "Чтение архива с диска…".into());
    std::fs::read(src).with_context(|| format!("не удалось прочитать файл {src}"))
}

fn extract(data: Vec<u8>, dir: &Path, p: &Arc<Mutex<Progress>>, ctx: &egui::Context) -> Result<()> {
    let mut zip = zip::ZipArchive::new(std::io::Cursor::new(data))
        .context("скачанный файл не является ZIP-архивом")?;
    let total = zip.len();
    std::fs::create_dir_all(dir)?;
    for i in 0..total {
        let mut e = zip.by_index(i)?;
        let name = String::from_utf8_lossy(e.name_raw()).into_owned();
        let Some(dest) = safe_join(dir, &name) else {
            if e.is_dir() {
                continue;
            }
            bail!("небезопасный путь в архиве: {name}");
        };
        if e.is_dir() {
            std::fs::create_dir_all(&dest)?;
        } else {
            if let Some(parent) = dest.parent() {
                std::fs::create_dir_all(parent)?;
            }
            // Если лаунчер уже установлен и запущен — переименуем старый файл.
            if dest.exists() && std::fs::remove_file(&dest).is_err() {
                let mut old = dest.as_os_str().to_owned();
                old.push(".old");
                let _ = std::fs::remove_file(&old);
                std::fs::rename(&dest, &old)
                    .with_context(|| format!("файл {} занят, закройте лаунчер", dest.display()))?;
            }
            let mut out = std::fs::File::create(&dest)
                .with_context(|| format!("запись {}", dest.display()))?;
            std::io::copy(&mut e, &mut out)?;
            out.flush()?;
            #[cfg(unix)]
            {
                use std::os::unix::fs::PermissionsExt;
                if let Some(mode) = e.unix_mode() {
                    let _ = std::fs::set_permissions(&dest, std::fs::Permissions::from_mode(mode));
                }
            }
        }
        set(p, ctx, |s| {
            s.text = format!("Распаковка: {} / {total}", i + 1);
            s.fraction = Some((i + 1) as f32 / total as f32);
        });
    }
    Ok(())
}

#[cfg(windows)]
fn make_shortcut(link: &Path, target: &Path, workdir: &Path) -> Result<()> {
    // Ярлык .lnk пишется напрямую, без запуска PowerShell: антивирусы подозрительно
    // относятся к неподписанным программам, которые запускают PowerShell.
    let mut sl = mslnk::ShellLink::new(target)
        .map_err(|e| anyhow::anyhow!("ярлык: {e}"))?;
    sl.set_working_dir(Some(workdir.to_string_lossy().into_owned()));
    sl.set_icon_location(Some(target.to_string_lossy().into_owned()));
    sl.create_lnk(link)
        .map_err(|e| anyhow::anyhow!("не удалось создать ярлык {}: {e}", link.display()))?;
    Ok(())
}

#[cfg(not(windows))]
fn make_shortcut(link: &Path, target: &Path, workdir: &Path) -> Result<()> {
    // На Linux ярлык — файл .desktop.
    let content = format!(
        "[Desktop Entry]\nType=Application\nName=w-Launcher\nExec=\"{}\"\nPath={}\nTerminal=false\nCategories=Game;\n",
        target.display(),
        workdir.display()
    );
    std::fs::write(link, content)?;
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt;
        let _ = std::fs::set_permissions(link, std::fs::Permissions::from_mode(0o755));
    }
    Ok(())
}

fn shortcut_file_name() -> &'static str {
    if cfg!(windows) { "w-Launcher.lnk" } else { "w-Launcher.desktop" }
}

fn install(opts: Options, p: Arc<Mutex<Progress>>, ctx: egui::Context) -> Result<PathBuf> {
    if opts.url.trim().is_empty() {
        bail!("не указан адрес ZIP-архива с лаунчером");
    }
    set(&p, &ctx, |s| s.text = "Подключение…".into());
    let data = fetch(&opts.url, &p, &ctx)?;
    extract(data, &opts.dir, &p, &ctx)?;

    let exe = opts.dir.join(exe_name());
    if !exe.exists() {
        bail!("в архиве нет файла {}", exe_name());
    }

    if opts.desktop {
        set(&p, &ctx, |s| s.text = "Создание ярлыка на рабочем столе…".into());
        let desktop = UserDirs::new()
            .and_then(|d| d.desktop_dir().map(|p| p.to_path_buf()))
            .context("не найдена папка рабочего стола")?;
        make_shortcut(&desktop.join(shortcut_file_name()), &exe, &opts.dir)?;
    }
    if opts.start_menu {
        set(&p, &ctx, |s| s.text = "Добавление в меню «Пуск»…".into());
        let base = BaseDirs::new().context("не найдены системные папки")?;
        let menu = if cfg!(windows) {
            base.data_dir().join(r"Microsoft\Windows\Start Menu\Programs")
        } else {
            base.data_dir().join("applications")
        };
        std::fs::create_dir_all(&menu)?;
        make_shortcut(&menu.join(shortcut_file_name()), &exe, &opts.dir)?;
    }
    Ok(exe)
}

struct InstallerApp {
    url: String,
    dir: String,
    desktop: bool,
    start_menu: bool,
    run_after: bool,
    progress: Arc<Mutex<Progress>>,
    running: bool,
}

impl InstallerApp {
    fn new() -> Self {
        Self {
            url: default_zip_url(),
            dir: default_install_dir().to_string_lossy().into_owned(),
            desktop: true,
            start_menu: false,
            run_after: true,
            progress: Arc::new(Mutex::new(Progress::default())),
            running: false,
        }
    }

    fn start(&mut self, ctx: &egui::Context) {
        self.running = true;
        *self.progress.lock().unwrap() = Progress::default();
        let opts = Options {
            url: self.url.clone(),
            dir: PathBuf::from(self.dir.trim()),
            desktop: self.desktop,
            start_menu: self.start_menu,
            run_after: self.run_after,
        };
        let run_after = opts.run_after;
        let p = self.progress.clone();
        let ctx = ctx.clone();
        std::thread::spawn(move || {
            let result = install(opts, p.clone(), ctx.clone());
            set(&p, &ctx, |s| match result {
                Ok(exe) => {
                    s.done = true;
                    s.text = "Готово! w-Launcher установлен.".into();
                    s.fraction = Some(1.0);
                    if run_after {
                        let _ = Command::new(&exe)
                            .current_dir(exe.parent().unwrap_or(Path::new(".")))
                            .spawn();
                    }
                    s.launcher = Some(exe);
                }
                Err(e) => s.error = Some(format!("{e:#}")),
            });
        });
    }
}

impl eframe::App for InstallerApp {
    fn ui(&mut self, ui: &mut egui::Ui, _frame: &mut eframe::Frame) {
        let ctx = ui.ctx().clone();
        let prog = self.progress.lock().unwrap().clone();
        let finished = prog.done || prog.error.is_some();
        if finished {
            self.running = false;
        }

        egui::CentralPanel::default().show(ui, |ui| {
            ui.heading("Установка w-Launcher");
            ui.add_space(8.0);

            ui.add_enabled_ui(!self.running && !prog.done, |ui| {
                egui::Grid::new("opts").num_columns(2).spacing([12.0, 8.0]).show(ui, |ui| {
                    ui.label("ZIP-архив (ссылка или файл)");
                    ui.add(egui::TextEdit::singleline(&mut self.url).desired_width(360.0));
                    ui.end_row();
                    ui.label("Папка установки");
                    ui.add(egui::TextEdit::singleline(&mut self.dir).desired_width(360.0));
                    ui.end_row();
                });
                ui.add_space(6.0);
                ui.checkbox(&mut self.desktop, "Создать ярлык на рабочем столе");
                ui.checkbox(
                    &mut self.start_menu,
                    if cfg!(windows) { "Добавить в меню «Пуск»" } else { "Добавить в меню приложений" },
                );
                ui.checkbox(&mut self.run_after, "Запустить лаунчер после установки");
            });

            ui.add_space(10.0);
            if let Some(f) = prog.fraction {
                ui.add(egui::ProgressBar::new(f).show_percentage());
            } else if self.running {
                ui.add(egui::ProgressBar::new(0.0).animate(true));
            }
            if !prog.text.is_empty() {
                ui.label(&prog.text);
            }
            if let Some(e) = &prog.error {
                ui.colored_label(egui::Color32::from_rgb(0xe0, 0x6a, 0x5a), e);
            }

            ui.add_space(10.0);
            ui.horizontal(|ui| {
                if prog.done {
                    if ui.button("Закрыть").clicked() {
                        ctx.send_viewport_cmd(egui::ViewportCommand::Close);
                    }
                } else {
                    let can = !self.running && !self.dir.trim().is_empty();
                    let label = if prog.error.is_some() { "Повторить" } else { "Установить" };
                    if ui.add_enabled(can, egui::Button::new(label)).clicked() {
                        self.start(&ctx);
                    }
                    if ui.add_enabled(!self.running, egui::Button::new("Отмена")).clicked() {
                        ctx.send_viewport_cmd(egui::ViewportCommand::Close);
                    }
                }
            });
        });
    }
}

fn run(renderer: eframe::Renderer) -> eframe::Result {
    let options = eframe::NativeOptions {
        viewport: egui::ViewportBuilder::default()
            .with_inner_size([520.0, 330.0])
            .with_resizable(false)
            .with_title("Установка w-Launcher"),
        renderer,
        ..Default::default()
    };
    eframe::run_native(
        "w-Installer",
        options,
        Box::new(|_cc| Ok(Box::new(InstallerApp::new()))),
    )
}

fn main() {
    crash::install_panic_hook("Установщик w-Launcher: ошибка");
    // Сначала современная графика (wgpu); если не вышло, запасной вариант через OpenGL.
    if let Err(first) = run(eframe::Renderer::Wgpu)
        && let Err(second) = run(eframe::Renderer::Glow)
    {
        crash::report(
            "Установщик не запустился",
            &format!("Не удалось открыть окно.\n\nwgpu: {first}\nOpenGL: {second}"),
        );
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn safe_join_rejects_escape() {
        let base = Path::new("/opt/wl");
        assert!(safe_join(base, "w-launcher.exe").is_some());
        assert!(safe_join(base, "sub/dir/a.txt").is_some());
        assert!(safe_join(base, "../x").is_none());
        assert!(safe_join(base, "/etc/passwd").is_none());
    }

    fn make_zip(entries: &[(&str, &[u8])]) -> Vec<u8> {
        let mut buf = std::io::Cursor::new(Vec::new());
        {
            let mut w = zip::ZipWriter::new(&mut buf);
            for (name, data) in entries {
                w.start_file(*name, zip::write::SimpleFileOptions::default()).unwrap();
                w.write_all(data).unwrap();
            }
            w.finish().unwrap();
        }
        buf.into_inner()
    }

    #[test]
    fn fetch_reads_local_zip_file() {
        let ctx = egui::Context::default();
        let p = Arc::new(Mutex::new(Progress::default()));
        let file = std::env::temp_dir().join(format!("wi-local-{}.zip", std::process::id()));
        let zip = make_zip(&[(exe_name(), b"x")]);
        std::fs::write(&file, &zip).unwrap();
        let got = fetch(&format!("\"{}\"", file.display()), &p, &ctx).unwrap();
        assert_eq!(got, zip);
        assert!(fetch("/no/such/file.zip", &p, &ctx).is_err());
        let _ = std::fs::remove_file(&file);
    }

    #[test]
    fn extracts_archive_and_blocks_zip_slip() {
        let ctx = egui::Context::default();
        let p = Arc::new(Mutex::new(Progress::default()));
        let dir = std::env::temp_dir().join(format!("wi-test-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);

        let ok = make_zip(&[(exe_name(), b"binary"), ("data/readme.txt", b"hi")]);
        extract(ok, &dir, &p, &ctx).unwrap();
        assert_eq!(std::fs::read(dir.join(exe_name())).unwrap(), b"binary");
        assert_eq!(std::fs::read(dir.join("data/readme.txt")).unwrap(), b"hi");

        let evil = make_zip(&[("../evil.txt", b"x")]);
        assert!(extract(evil, &dir, &p, &ctx).is_err());
        assert!(!dir.parent().unwrap().join("evil.txt").exists());

        let _ = std::fs::remove_dir_all(&dir);
    }
}
