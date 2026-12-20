use eframe::egui::{self, RichText, TextEdit, Ui};
use std::collections::HashSet;

use crate::app::{Busy, LauncherApp};
use crate::model::Loader;
use crate::modrinth::{self, Hit, Kind};
use crate::tasks::Msg;
use crate::{paths, theme};

fn red() -> egui::Color32 {
    egui::Color32::from_rgb(0xe0, 0x6a, 0x5a)
}

fn fmt_downloads(n: u64) -> String {
    match n {
        0..=999 => n.to_string(),
        1_000..=999_999 => format!("{:.1} тыс.", n as f64 / 1_000.0),
        _ => format!("{:.1} млн", n as f64 / 1_000_000.0),
    }
}

impl LauncherApp {
    fn start_search(&mut self, offset: u32) {
        let Some(inst) = self.cur().cloned() else { return };
        self.mods.searching = true;
        self.mods.error = None;
        self.mods.offset = offset;
        let (q, kind) = (self.mods.query.clone(), self.mods.kind);
        self.spawn(move |rep| {
            let r = modrinth::search(&q, kind, &inst.mc_version, inst.loader, offset)
                .map_err(|e| format!("{e:#}"));
            rep.send(Msg::Search { offset, result: r });
        });
    }

    fn install_hit(&mut self, hit: Hit) {
        if self.busy.is_some() {
            return;
        }
        let Some(inst) = self.cur().cloned() else { return };
        let kind = Kind::from_api(&hit.project_type);
        self.busy = Some(Busy {
            label: format!("Установка «{}»…", hit.title),
            done: 0,
            total: 0,
        });
        self.spawn(move |rep| {
            if kind == Kind::Modpack {
                let r = modrinth::install_modpack(&hit.project_id, &rep).map_err(|e| format!("{e:#}"));
                rep.send(Msg::ModpackInstalled(r));
                return;
            }
            let dir = paths::instance_dir(&inst.name);
            let mut visited = HashSet::new();
            let r = modrinth::install_project(
                &hit.project_id,
                kind,
                &inst.mc_version,
                inst.loader,
                &dir,
                &mut visited,
                &rep,
            );
            rep.send(Msg::ModsChanged);
            rep.send(Msg::TaskDone(match r {
                Ok(files) => Ok(format!("Установлено: {}", files.join(", "))),
                Err(e) => Err(format!("{e:#}")),
            }));
        });
    }

    fn check_updates(&mut self) {
        let Some(inst) = self.cur().cloned() else { return };
        self.mods.checking = true;
        self.mods.error = None;
        let dir = paths::instance_dir(&inst.name).join("mods");
        self.spawn(move |rep| {
            let r = modrinth::check_updates(&dir, &inst.mc_version, inst.loader)
                .map_err(|e| format!("{e:#}"));
            rep.send(Msg::Updates(r));
        });
    }

    fn apply_updates(&mut self, indexes: Vec<usize>) {
        if self.busy.is_some() {
            return;
        }
        let Some(inst) = self.cur().cloned() else { return };
        let list: Vec<_> = indexes
            .iter()
            .filter_map(|&i| self.mods.updates.get(i).cloned())
            .collect();
        if list.is_empty() {
            return;
        }
        self.mods
            .updates
            .retain(|u| !list.iter().any(|l| l.old_path == u.old_path));
        self.busy = Some(Busy {
            label: "Обновление модов…".into(),
            done: 0,
            total: list.len() as u64,
        });
        let dir = paths::instance_dir(&inst.name).join("mods");
        self.spawn(move |rep| {
            let mut errors = Vec::new();
            for (i, u) in list.iter().enumerate() {
                rep.progress("Обновление модов", i as u64, list.len() as u64);
                if let Err(e) = modrinth::apply_update(u, &dir) {
                    errors.push(format!("{}: {e:#}", u.old_name));
                }
            }
            rep.send(Msg::ModsChanged);
            rep.send(Msg::TaskDone(if errors.is_empty() {
                Ok(format!("Обновлено модов: {}", list.len()))
            } else {
                Err(errors.join("; "))
            }));
        });
    }

    pub fn tab_mods(&mut self, ui: &mut Ui) {
        let Some(inst) = self.cur().cloned() else {
            ui.label("Сначала создайте сборку.");
            return;
        };

        ui.horizontal(|ui| {
            ui.label(
                RichText::new(format!(
                    "Сборка: {} · Minecraft {} · {}",
                    inst.name,
                    inst.mc_version,
                    inst.loader.name()
                ))
                .color(theme::TEXT_DIM),
            );
        });
        ui.horizontal(|ui| {
            if ui.selectable_label(!self.mods.show_installed, RichText::new("Поиск на Modrinth").size(16.0)).clicked() {
                self.mods.show_installed = false;
            }
            if ui.selectable_label(self.mods.show_installed, RichText::new("Установлено").size(16.0)).clicked() {
                self.mods.show_installed = true;
                self.mods.installed_dirty = true;
            }
        });
        ui.separator();

        if let Some(e) = self.mods.error.clone() {
            ui.colored_label(red(), format!("Ошибка: {e}"));
        }
        if self.mods.show_installed {
            self.mods_installed(ui, &inst.mc_version, inst.loader);
        } else {
            self.mods_search(ui, inst.loader);
        }
    }

    fn mods_search(&mut self, ui: &mut Ui, loader: Loader) {
        let mut do_search = false;
        ui.horizontal(|ui| {
            let r = ui.add(
                TextEdit::singleline(&mut self.mods.query)
                    .hint_text("Название мода, шейдера, сборки…")
                    .desired_width(320.0),
            );
            if r.lost_focus() && ui.input(|i| i.key_pressed(egui::Key::Enter)) {
                do_search = true;
            }
            egui::ComboBox::from_id_salt("mods_kind")
                .selected_text(self.mods.kind.label())
                .show_ui(ui, |ui| {
                    for k in Kind::ALL {
                        ui.selectable_value(&mut self.mods.kind, k, k.label());
                    }
                });
            if ui
                .add_enabled(!self.mods.searching, egui::Button::new("Найти"))
                .clicked()
            {
                do_search = true;
            }
            if self.mods.searching {
                ui.spinner();
            }
        });

        if self.mods.kind == Kind::Mod && loader == Loader::Vanilla {
            ui.colored_label(
                theme::TEXT_DIM,
                "Для модов выберите загрузчик (Fabric, Forge, NeoForge или Quilt) на вкладке «Игра».",
            );
        }
        if do_search && !self.mods.searching {
            self.start_search(0);
        }

        let mut install: Option<Hit> = None;
        let mut more = false;
        let can_install = self.busy.is_none();
        let allow_mod = loader != Loader::Vanilla;
        for hit in &self.mods.results {
            let kind = Kind::from_api(&hit.project_type);
            crate::widgets::card_frame().show(ui, |ui| {
                ui.set_width(ui.available_width());
                ui.horizontal(|ui| {
                    ui.vertical(|ui| {
                        ui.label(RichText::new(&hit.title).size(18.0).strong());
                        ui.label(
                            RichText::new(format!(
                                "{} · скачиваний: {}",
                                hit.author,
                                fmt_downloads(hit.downloads)
                            ))
                            .size(12.0)
                            .color(theme::TEXT_DIM),
                        );
                        ui.label(&hit.description);
                    });
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        let enabled = can_install && (kind != Kind::Mod || allow_mod);
                        let text = if kind == Kind::Modpack { "Установить сборку" } else { "Установить" };
                        if ui.add_enabled(enabled, egui::Button::new(text)).clicked() {
                            install = Some(hit.clone());
                        }
                    });
                });
            });
            ui.add_space(4.0);
        }
        if self.mods.can_more && !self.mods.searching && ui.button("Показать ещё").clicked() {
            more = true;
        }
        if let Some(h) = install {
            self.install_hit(h);
        }
        if more {
            let next = self.mods.offset + 20;
            self.start_search(next);
        }
    }

    fn mods_installed(&mut self, ui: &mut Ui, _mc: &str, loader: Loader) {
        let Some(inst) = self.cur().cloned() else { return };
        let dir = paths::instance_dir(&inst.name);

        ui.horizontal(|ui| {
            if ui.button("Открыть папку сборки").clicked() {
                paths::open_folder(&dir);
            }
            let can = loader != Loader::Vanilla && !self.mods.checking && self.busy.is_none();
            if ui
                .add_enabled(can, egui::Button::new("Проверить обновления модов"))
                .clicked()
            {
                self.check_updates();
            }
            if self.mods.checking {
                ui.spinner();
            }
        });

        if !self.mods.updates.is_empty() {
            ui.add_space(6.0);
            ui.label(RichText::new("Доступны обновления").size(18.0).strong());
            let mut apply: Vec<usize> = Vec::new();
            for (i, u) in self.mods.updates.iter().enumerate() {
                ui.horizontal(|ui| {
                    ui.label(format!(
                        "{} → {}",
                        u.old_name,
                        u.new_version.primary_file().map(|f| f.filename.as_str()).unwrap_or("?")
                    ));
                    if ui.add_enabled(self.busy.is_none(), egui::Button::new("Обновить")).clicked() {
                        apply.push(i);
                    }
                });
            }
            if ui
                .add_enabled(self.busy.is_none(), egui::Button::new("Обновить все"))
                .clicked()
            {
                apply = (0..self.mods.updates.len()).collect();
            }
            if !apply.is_empty() {
                self.apply_updates(apply);
            }
        } else if self.mods.checked && !self.mods.checking {
            ui.label(RichText::new("Все моды актуальны.").color(theme::GREEN_LIGHT));
        }

        ui.add_space(8.0);
        if self.mods.installed.is_empty() {
            ui.label("В этой сборке пока ничего не установлено.");
            return;
        }
        let mut remove: Option<(Kind, String)> = None;
        let mut last_kind: Option<Kind> = None;
        for (kind, name) in &self.mods.installed {
            if last_kind != Some(*kind) {
                ui.add_space(4.0);
                ui.label(RichText::new(kind.label()).size(16.0).strong());
                last_kind = Some(*kind);
            }
            ui.horizontal(|ui| {
                ui.label(name);
                if ui.small_button("Удалить").clicked() {
                    remove = Some((*kind, name.clone()));
                }
            });
        }
        if let Some((kind, name)) = remove {
            let _ = std::fs::remove_file(dir.join(kind.folder()).join(&name));
            self.mods.installed_dirty = true;
        }
    }
}
