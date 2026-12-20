use eframe::egui::{self, Context};
use std::collections::{HashMap, HashSet, VecDeque};
use std::sync::mpsc::{Receiver, Sender, channel};

use crate::config::Store;
use crate::model::{Instance, Loader, now_secs};
use crate::modrinth::{Hit, Kind, UpdateInfo};
use crate::mojang::{self, Manifest};
use crate::tasks::{Msg, Reporter};
use crate::update::Check;
use crate::{auth, bedrock, launch, paths, update};

#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Tab {
    Play,
    Mods,
    Settings,
    Console,
    Bedrock,
}

#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Sort {
    Recent,
    Playtime,
    Name,
}

pub struct Busy {
    pub label: String,
    pub done: u64,
    pub total: u64,
}

#[derive(Default)]
pub struct AuthUi {
    /// (код, адрес страницы)
    pub code: Option<(String, String)>,
    pub running: bool,
    pub error: Option<String>,
}

pub struct ModsUi {
    pub query: String,
    pub kind: Kind,
    pub results: Vec<Hit>,
    pub searching: bool,
    pub offset: u32,
    pub can_more: bool,
    pub show_installed: bool,
    pub updates: Vec<UpdateInfo>,
    pub checking: bool,
    pub checked: bool,
    pub error: Option<String>,
    pub installed: Vec<(Kind, String)>,
    pub installed_dirty: bool,
}

impl Default for ModsUi {
    fn default() -> Self {
        Self {
            query: String::new(),
            kind: Kind::Mod,
            results: Vec::new(),
            searching: false,
            offset: 0,
            can_more: false,
            show_installed: false,
            updates: Vec::new(),
            checking: false,
            checked: false,
            error: None,
            installed: Vec::new(),
            installed_dirty: true,
        }
    }
}

pub struct NewInst {
    pub open: bool,
    pub name: String,
    pub version: String,
    pub loader: Loader,
}

pub struct LauncherApp {
    pub ctx: Context,
    pub tx: Sender<Msg>,
    pub rx: Receiver<Msg>,
    pub store: Store,
    pub selected: usize,
    pub tab: Tab,
    pub sort: Sort,
    pub manifest: Option<Manifest>,
    pub manifest_err: Option<String>,
    pub loader_cache: HashMap<String, Vec<String>>,
    pub loader_pending: HashSet<String>,
    pub busy: Option<Busy>,
    pub playing: HashSet<String>,
    pub log: VecDeque<String>,
    pub status: String,
    pub auth: AuthUi,
    pub mods: ModsUi,
    pub bedrock: Option<bool>,
    pub bedrock_checking: bool,
    /// Найденное обновление: (тег, ссылка на ZIP).
    pub update: Option<(String, String)>,
    pub update_checking: bool,
    /// Сколько проверок подряд не удалось (для повторов).
    pub update_failures: u32,
    /// Сообщение о ручной проверке (показывается в настройках).
    pub update_msg: Option<String>,
    /// Тег версии, до которой лаунчер только что обновился (нужен перезапуск).
    pub update_ready: Option<String>,
    /// Показывать окно «Вышло обновление» (после автоматической проверки).
    pub update_popup: bool,
    /// Разрешены ли фоновые задачи (в тестах выключено).
    pub background: bool,
    pub new_inst: NewInst,
    pub confirm_delete: bool,
    pub dirty: bool,
}

const LOG_LIMIT: usize = 5000;

impl LauncherApp {
    pub fn new(ctx: Context, start_tasks: bool) -> Self {
        let (tx, rx) = channel();
        let store = Store::load();
        let selected = store
            .settings
            .selected
            .min(store.instances.len().saturating_sub(1));
        let mut app = Self {
            ctx,
            tx,
            rx,
            store,
            selected,
            tab: Tab::Play,
            sort: Sort::Recent,
            manifest: None,
            manifest_err: None,
            loader_cache: HashMap::new(),
            loader_pending: HashSet::new(),
            busy: None,
            playing: HashSet::new(),
            log: VecDeque::new(),
            status: String::new(),
            auth: AuthUi::default(),
            mods: ModsUi::default(),
            bedrock: None,
            bedrock_checking: false,
            update: None,
            update_checking: false,
            update_failures: 0,
            update_msg: None,
            update_ready: None,
            update_popup: false,
            background: start_tasks,
            new_inst: NewInst {
                open: false,
                name: String::new(),
                version: String::new(),
                loader: Loader::Vanilla,
            },
            confirm_delete: false,
            dirty: false,
        };
        if start_tasks {
            update::cleanup_old();
            // При каждом запуске сразу проверяем обновления, не дожидаясь суток.
            app.store.settings.last_update_check = 0;
            app.spawn(|rep| {
                rep.send(Msg::Manifest(
                    mojang::fetch_manifest().map_err(|e| format!("{e:#}")),
                ));
            });
        }
        app
    }

    pub fn rep(&self) -> Reporter {
        Reporter {
            tx: self.tx.clone(),
            ctx: self.ctx.clone(),
        }
    }

    pub fn spawn<F: FnOnce(Reporter) + Send + 'static>(&self, f: F) {
        let rep = self.rep();
        std::thread::spawn(move || f(rep));
    }

    pub fn cur(&self) -> Option<&Instance> {
        self.store.instances.get(self.selected)
    }

    pub fn push_log(&mut self, line: String) {
        if self.log.len() >= LOG_LIMIT {
            self.log.pop_front();
        }
        self.log.push_back(line);
    }

    /// Индексы сборок в порядке, выбранном пользователем.
    pub fn order(&self) -> Vec<usize> {
        let ins = &self.store.instances;
        let mut v: Vec<usize> = (0..ins.len()).collect();
        match self.sort {
            Sort::Recent => v.sort_by_key(|&i| std::cmp::Reverse(ins[i].last_played.unwrap_or(0))),
            Sort::Playtime => v.sort_by_key(|&i| std::cmp::Reverse(ins[i].playtime_secs)),
            Sort::Name => v.sort_by_key(|&i| ins[i].name.to_lowercase()),
        }
        v
    }

    /// Версии игры для выпадающих списков с учётом фильтров из настроек.
    pub fn visible_versions(&self, keep: &str) -> Vec<String> {
        let Some(m) = &self.manifest else {
            return vec![keep.to_string()];
        };
        let s = &self.store.settings;
        let mut out: Vec<String> = m
            .versions
            .iter()
            .filter(|v| match v.kind.as_str() {
                "release" => true,
                "snapshot" => s.show_snapshots,
                _ => s.show_old,
            })
            .map(|v| v.id.clone())
            .collect();
        if !keep.is_empty() && !out.iter().any(|v| v == keep) {
            out.insert(0, keep.to_string());
        }
        out
    }

    pub fn loader_key(loader: Loader, mc: &str) -> String {
        format!("{}|{mc}", loader.name())
    }

    /// Запрашивает список версий загрузчика для выбранной сборки (один раз на пару).
    pub fn ensure_loader_versions(&mut self) {
        let Some(inst) = self.cur() else { return };
        if inst.loader == Loader::Vanilla {
            return;
        }
        let (loader, mc) = (inst.loader, inst.mc_version.clone());
        let key = Self::loader_key(loader, &mc);
        if self.loader_cache.contains_key(&key) || self.loader_pending.contains(&key) {
            return;
        }
        self.loader_pending.insert(key.clone());
        self.spawn(move |rep| {
            let list = crate::loaders::list_versions(loader, &mc).map_err(|e| format!("{e:#}"));
            rep.send(Msg::LoaderVersions { key, list });
        });
    }

    pub fn start_launch(&mut self) {
        if self.busy.is_some() {
            return;
        }
        let Some(inst) = self.cur().cloned() else { return };
        if self.playing.contains(&inst.name) {
            return;
        }
        let Some(manifest) = self.manifest.clone() else {
            self.status = "Список версий ещё загружается, подождите секунду.".into();
            return;
        };
        self.busy = Some(Busy {
            label: "Подготовка…".into(),
            done: 0,
            total: 0,
        });
        self.status.clear();
        let req = launch::LaunchReq {
            inst,
            settings: self.store.settings.clone(),
            account: self.store.account.clone(),
            nickname: self.store.settings.nickname.clone(),
            manifest,
        };
        self.spawn(move |rep| launch::run(req, rep));
    }

    pub fn start_login(&mut self) {
        if self.auth.running {
            return;
        }
        self.auth = AuthUi {
            running: true,
            ..Default::default()
        };
        let cid = self.store.settings.client_id.clone();
        self.spawn(move |rep| {
            let r = auth::login_device(&cid, &rep).map_err(|e| format!("{e:#}"));
            rep.send(Msg::AuthDone(r));
        });
    }

    pub fn start_update_check(&mut self, manual: bool) {
        if self.update_checking {
            return;
        }
        self.update_checking = true;
        if manual {
            self.update_msg = Some("Проверяю…".into());
        }
        self.spawn(move |rep| {
            let result = update::check().map_err(|e| format!("{e:#}"));
            rep.send(Msg::UpdateChecked { result, manual });
        });
    }

    pub fn start_update_apply(&mut self, tag: String, url: String) {
        if self.busy.is_some() {
            return;
        }
        self.update = None;
        self.busy = Some(Busy {
            label: format!("Обновление лаунчера до {tag}…"),
            done: 0,
            total: 0,
        });
        self.spawn(move |rep| {
            let r = update::apply(&url).map(|_| tag).map_err(|e| format!("{e:#}"));
            rep.send(Msg::UpdateApplied(r));
        });
    }

    /// Раз в 24 часа проверяет обновления; пока лаунчер открыт, сам «просыпается» в нужный момент.
    fn schedule_update_check(&mut self) {
        let s = &self.store.settings;
        if !self.background || !s.auto_update || self.update_checking {
            return;
        }
        let wait = update::seconds_until_due(now_secs(), s.last_update_check);
        if wait == 0 {
            self.start_update_check(false);
        } else {
            self.ctx
                .request_repaint_after(std::time::Duration::from_secs(wait.min(3600)));
        }
    }

    pub fn restart(&self) {
        if let Ok(mut exe) = std::env::current_exe() {
            // После обновления запущенный файл переименован в `.old`, а новый лежит под прежним именем.
            if exe.extension().and_then(|e| e.to_str()) == Some("old") {
                exe = exe.with_extension("");
            }
            let _ = std::process::Command::new(exe).spawn();
        }
        self.ctx.send_viewport_cmd(egui::ViewportCommand::Close);
    }

    pub fn check_bedrock(&mut self) {
        if self.bedrock.is_some() || self.bedrock_checking || !bedrock::supported() {
            return;
        }
        self.bedrock_checking = true;
        self.spawn(|rep| rep.send(Msg::BedrockInstalled(bedrock::installed())));
    }

    pub fn refresh_installed(&mut self) {
        self.mods.installed_dirty = false;
        self.mods.installed.clear();
        let Some(inst) = self.cur() else { return };
        let dir = paths::instance_dir(&inst.name);
        for kind in [Kind::Mod, Kind::ResourcePack, Kind::Shader] {
            if let Ok(rd) = std::fs::read_dir(dir.join(kind.folder())) {
                let mut names: Vec<String> = rd
                    .filter_map(|e| e.ok())
                    .filter(|e| e.path().is_file())
                    .filter_map(|e| e.file_name().into_string().ok())
                    .collect();
                names.sort_by_key(|n| n.to_lowercase());
                self.mods.installed.extend(names.into_iter().map(|n| (kind, n)));
            }
        }
    }

    pub fn pump(&mut self) {
        while let Ok(m) = self.rx.try_recv() {
            match m {
                Msg::Manifest(Ok(m)) => {
                    if self.store.instances.is_empty() {
                        let latest = m.latest.release.clone();
                        self.store
                            .instances
                            .push(Instance::new("Основная", latest, Loader::Vanilla));
                        self.selected = 0;
                        self.dirty = true;
                    }
                    self.manifest = Some(m);
                    self.manifest_err = None;
                }
                Msg::Manifest(Err(e)) => {
                    self.push_log(format!("Не удалось получить список версий: {e}"));
                    self.manifest_err = Some(e);
                }
                Msg::Progress { label, done, total } => {
                    self.busy = Some(Busy { label, done, total });
                }
                Msg::Status(s) => {
                    if let Some(b) = &mut self.busy {
                        b.label = s.clone();
                    }
                    self.status = s;
                }
                Msg::Log(l) => self.push_log(l),
                Msg::TaskDone(Ok(s)) => {
                    self.busy = None;
                    self.status = s;
                }
                Msg::TaskDone(Err(e)) => {
                    self.busy = None;
                    self.push_log(format!("ОШИБКА: {e}"));
                    self.status = format!("Ошибка: {e}");
                }
                Msg::GameStarted(name) => {
                    self.busy = None;
                    self.playing.insert(name.clone());
                    if let Some(i) = self.store.instances.iter_mut().find(|i| i.name == name) {
                        i.launches += 1;
                        i.last_played = Some(now_secs());
                    }
                    self.status = "Игра запущена.".into();
                    self.dirty = true;
                }
                Msg::GameExited { instance, secs, code } => {
                    self.playing.remove(&instance);
                    if let Some(i) = self.store.instances.iter_mut().find(|i| i.name == instance) {
                        i.playtime_secs += secs;
                    }
                    self.status = match code {
                        Some(0) => "Игра закрыта.".into(),
                        Some(c) => format!("Игра завершилась с кодом {c}. Подробности во вкладке «Консоль»."),
                        None => "Игра была завершена.".into(),
                    };
                    self.dirty = true;
                }
                Msg::Resolved { instance, id } => {
                    if let Some(i) = self.store.instances.iter_mut().find(|i| i.name == instance) {
                        i.resolved_id = Some(id);
                        self.dirty = true;
                    }
                }
                Msg::AuthCode { user_code, url } => {
                    self.auth.code = Some((user_code, url));
                }
                Msg::AuthDone(r) => {
                    if !self.auth.running {
                        continue; // пользователь отменил вход
                    }
                    self.auth.running = false;
                    self.auth.code = None;
                    match r {
                        Ok(acc) => {
                            self.status = format!("Вход выполнен: {}", acc.name);
                            self.store.account = Some(acc);
                            self.store.save_account();
                        }
                        Err(e) => {
                            self.push_log(format!("Ошибка входа: {e}"));
                            self.auth.error = Some(e);
                        }
                    }
                }
                Msg::AccountUpdated(acc) => {
                    self.store.account = Some(acc);
                    self.store.save_account();
                }
                Msg::LoaderVersions { key, list } => {
                    self.loader_pending.remove(&key);
                    match list {
                        Ok(v) => {
                            self.loader_cache.insert(key, v);
                        }
                        Err(e) => {
                            self.push_log(format!("Версии загрузчика ({key}): {e}"));
                            self.loader_cache.insert(key, Vec::new());
                        }
                    }
                }
                Msg::Search { offset, result } => {
                    self.mods.searching = false;
                    match result {
                        Ok(hits) => {
                            self.mods.can_more = hits.len() >= 20;
                            self.mods.error = None;
                            if offset == 0 {
                                self.mods.results = hits;
                            } else {
                                self.mods.results.extend(hits);
                            }
                        }
                        Err(e) => self.mods.error = Some(e),
                    }
                }
                Msg::Updates(r) => {
                    self.mods.checking = false;
                    self.mods.checked = true;
                    match r {
                        Ok(u) => self.mods.updates = u,
                        Err(e) => self.mods.error = Some(e),
                    }
                }
                Msg::ModsChanged => {
                    self.mods.installed_dirty = true;
                }
                Msg::ModpackInstalled(Ok(inst)) => {
                    self.busy = None;
                    self.status = format!("Сборка «{}» установлена.", inst.name);
                    self.store.instances.push(inst);
                    self.selected = self.store.instances.len() - 1;
                    self.mods.installed_dirty = true;
                    self.tab = Tab::Play;
                    self.dirty = true;
                }
                Msg::ModpackInstalled(Err(e)) => {
                    self.busy = None;
                    self.push_log(format!("ОШИБКА: {e}"));
                    self.status = format!("Ошибка: {e}");
                }
                Msg::UpdateChecked { result, manual } => {
                    self.update_checking = false;
                    let now = now_secs();
                    match result {
                        Ok(check) => {
                            self.update_failures = 0;
                            self.store.settings.last_update_check = now;
                            self.dirty = true;
                            match check {
                                Check::NoRepo => {
                                    if manual {
                                        self.update_msg = Some(
                                            "Эта сборка сделана без адреса репозитория GitHub, обновления недоступны."
                                                .into(),
                                        );
                                    }
                                }
                                Check::UpToDate => {
                                    if manual {
                                        self.update_msg = Some(format!(
                                            "Установлена последняя версия ({}).",
                                            env!("CARGO_PKG_VERSION")
                                        ));
                                    }
                                }
                                Check::Available { tag, url } => {
                                    self.update_msg = Some(format!("Доступна версия {tag}."));
                                    if self.store.settings.auto_install && self.busy.is_none() {
                                        self.start_update_apply(tag, url);
                                    } else {
                                        let new_tag = self.update.as_ref().is_none_or(|u| u.0 != tag);
                                        if new_tag {
                                            self.update_popup = true;
                                        }
                                        self.update = Some((tag, url));
                                    }
                                }
                            }
                        }
                        Err(e) => {
                            // Повтор не ждёт сутки: первый сразу, дальше с растущей паузой.
                            self.update_failures += 1;
                            let delay = update::retry_delay_secs(self.update_failures);
                            self.store.settings.last_update_check =
                                now.saturating_sub(update::INTERVAL_SECS) + delay;
                            self.dirty = true;
                            self.push_log(format!("Проверка обновлений не удалась: {e}"));
                            if manual {
                                let retry = if !self.store.settings.auto_update {
                                    String::new()
                                } else if delay == 0 {
                                    " Повторяю сразу.".to_string()
                                } else {
                                    format!(" Повторю через {}.", update::format_wait(delay))
                                };
                                self.update_msg = Some(format!("Не удалось проверить: {e}.{retry}"));
                            }
                        }
                    }
                }
                Msg::UpdateApplied(Ok(tag)) => {
                    self.busy = None;
                    self.status = format!("Лаунчер обновлён до {tag}.");
                    self.update_msg = Some(format!("Обновлено до {tag}. Перезапустите лаунчер."));
                    self.update_ready = Some(tag);
                }
                Msg::UpdateApplied(Err(e)) => {
                    self.busy = None;
                    self.push_log(format!("ОШИБКА обновления: {e}"));
                    self.status = format!("Ошибка: не удалось обновить лаунчер: {e}");
                }
                Msg::BedrockInstalled(b) => {
                    self.bedrock = Some(b);
                    self.bedrock_checking = false;
                }
            }
        }
    }
}

impl LauncherApp {
    /// Один кадр интерфейса (вынесен отдельно, чтобы его можно было прогнать в тестах без окна).
    pub fn draw(&mut self, ui: &mut egui::Ui) {
        self.pump();
        self.ensure_loader_versions();
        self.schedule_update_check();
        if self.tab == Tab::Bedrock {
            self.check_bedrock();
        }
        if self.tab == Tab::Mods && self.mods.installed_dirty {
            self.refresh_installed();
        }

        self.draw_sidebar(ui);
        self.draw_bottom_bar(ui);
        self.draw_central(ui);
        let ctx = ui.ctx().clone();
        self.draw_windows(&ctx);

        if self.dirty {
            self.store.settings.selected = self.selected;
            self.store.save_all();
            self.dirty = false;
        }
    }
}

impl eframe::App for LauncherApp {
    fn ui(&mut self, ui: &mut egui::Ui, _frame: &mut eframe::Frame) {
        self.draw(ui);
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::modrinth::Hit;

    fn frame(app: &mut LauncherApp, ctx: &Context) {
        let input = egui::RawInput {
            screen_rect: Some(egui::Rect::from_min_size(
                egui::pos2(0.0, 0.0),
                egui::vec2(1100.0, 680.0),
            )),
            ..Default::default()
        };
        let mut out = ctx.run_ui(input, |ui| app.draw(ui));
        out.textures_delta.clear();
    }

    #[test]
    fn update_check_results_are_handled() {
        let _home = paths::test_home();
        let ctx = Context::default();
        let mut app = LauncherApp::new(ctx, false);
        let before = app.store.settings.last_update_check;
        assert_eq!(before, 0);

        // Найдена новая версия: появляется баннер, время проверки запоминается.
        app.update_checking = true;
        let _ = app.tx.send(Msg::UpdateChecked {
            result: Ok(Check::Available { tag: "v9.0.0".into(), url: "https://example.invalid/a.zip".into() }),
            manual: false,
        });
        app.pump();
        assert!(!app.update_checking);
        assert_eq!(app.update.as_ref().map(|u| u.0.as_str()), Some("v9.0.0"));
        assert!(app.update_popup, "при найденном обновлении показывается окно");
        let t = app.store.settings.last_update_check;
        assert!(t > 0);
        assert!(update::seconds_until_due(now_secs(), t) > 23 * 3600, "следующая проверка через ~сутки");

        // Ручная проверка, версия последняя: пользователь видит сообщение.
        app.update = None;
        let _ = app.tx.send(Msg::UpdateChecked { result: Ok(Check::UpToDate), manual: true });
        app.pump();
        assert!(app.update.is_none());
        assert!(app.update_msg.as_deref().unwrap_or("").contains("последняя версия"));

        // Автоматическая проверка, версия последняя: молча, без сообщений.
        app.update_msg = None;
        let _ = app.tx.send(Msg::UpdateChecked { result: Ok(Check::UpToDate), manual: false });
        app.pump();
        assert!(app.update_msg.is_none());

        // Ошибка сети: первый повтор сразу, второй через минуту; ручная проверка показывает причину.
        let _ = app.tx.send(Msg::UpdateChecked { result: Err("нет сети".into()), manual: true });
        app.pump();
        assert_eq!(update::seconds_until_due(now_secs(), app.store.settings.last_update_check), 0, "первый повтор сразу");
        assert!(app.update_msg.as_deref().unwrap_or("").contains("нет сети"));
        assert!(app.update_msg.as_deref().unwrap_or("").contains("Повторяю сразу"));
        let _ = app.tx.send(Msg::UpdateChecked { result: Err("нет сети".into()), manual: false });
        app.pump();
        let wait = update::seconds_until_due(now_secs(), app.store.settings.last_update_check);
        assert!((59..=60).contains(&wait), "второй повтор через минуту, получилось {wait} с");
        // Успех сбрасывает счётчик ошибок.
        let _ = app.tx.send(Msg::UpdateChecked { result: Ok(Check::UpToDate), manual: false });
        app.pump();
        assert_eq!(app.update_failures, 0);
        assert!(update::seconds_until_due(now_secs(), app.store.settings.last_update_check) > 23 * 3600);

        // Успешное обновление: предлагается перезапуск.
        let _ = app.tx.send(Msg::UpdateApplied(Ok("v9.0.0".into())));
        app.pump();
        assert_eq!(app.update_ready.as_deref(), Some("v9.0.0"));
        assert!(app.busy.is_none());
    }

    /// Прогон всех вкладок и окон на тестовых данных: проверяет, что отрисовка не падает.
    #[test]
    fn all_tabs_and_windows_render() {
        let _home = paths::test_home();

        let ctx = Context::default();
        crate::theme::apply(&ctx);
        let mut app = LauncherApp::new(ctx.clone(), false);
        app.store.instances = vec![
            Instance::new("Основная", "1.21.4", Loader::Vanilla),
            Instance::new("Моды", "1.20.1", Loader::Fabric),
        ];
        app.store.instances[1].playtime_secs = 3600 * 12 + 600;
        app.store.instances[1].last_played = Some(now_secs());
        app.mods.results = vec![Hit {
            project_id: "abc".into(),
            title: "Sodium".into(),
            description: "Оптимизация рендера".into(),
            downloads: 12_345_678,
            author: "jellysquid3".into(),
            project_type: "mod".into(),
        }];
        app.mods.installed = vec![(Kind::Mod, "sodium.jar".into())];
        app.mods.installed_dirty = false;
        app.log.push_back("[main/INFO]: Hello".into());
        app.log.push_back("[main/ERROR]: boom".into());

        for tab in [Tab::Play, Tab::Mods, Tab::Settings, Tab::Console, Tab::Bedrock] {
            app.tab = tab;
            app.selected = 0;
            frame(&mut app, &ctx);
            app.selected = 1;
            frame(&mut app, &ctx);
        }

        app.tab = Tab::Mods;
        app.mods.show_installed = true;
        app.mods.installed_dirty = false;
        frame(&mut app, &ctx);

        app.tab = Tab::Play;
        app.new_inst.open = true;
        app.new_inst.name = "Новая".into();
        frame(&mut app, &ctx);
        app.new_inst.open = false;
        app.confirm_delete = true;
        frame(&mut app, &ctx);
        app.confirm_delete = false;
        app.auth.code = Some(("ABCD1234".into(), "https://microsoft.com/link".into()));
        frame(&mut app, &ctx);
        app.auth.code = None;
        app.auth.error = Some("ошибка".into());
        frame(&mut app, &ctx);
        app.busy = Some(Busy { label: "Загрузка".into(), done: 5, total: 10 });
        frame(&mut app, &ctx);
        app.update = Some(("v9.9.9".into(), "https://example.invalid/x.zip".into()));
        frame(&mut app, &ctx);
        app.store.instances.clear();
        frame(&mut app, &ctx);

    }
}
