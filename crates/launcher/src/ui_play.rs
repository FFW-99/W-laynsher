use eframe::egui::{self, Align, Align2, Layout, ProgressBar, RichText, TextEdit, Ui, vec2};

use crate::app::{LauncherApp, Sort, Tab};
use crate::model::{
    Instance, Loader, format_ago, format_playtime, now_secs,
};
use crate::mojang;
use crate::tasks::Msg;
use crate::widgets::{card_frame, mc_button, mc_button_ex};
use crate::{paths, theme};

fn dim(text: &str) -> RichText {
    RichText::new(text).size(12.0).color(theme::TEXT_DIM)
}

impl LauncherApp {
    pub fn draw_sidebar(&mut self, root: &mut Ui) {
        egui::Panel::left("sidebar")
            .exact_size(250.0)
            .frame(egui::Frame::new().fill(theme::PANEL).inner_margin(12.0))
            .show(root, |ui| {
                ui.label(
                    RichText::new("w-Launcher")
                        .size(26.0)
                        .strong()
                        .color(theme::GREEN_LIGHT),
                );
                ui.label(dim("Java Edition"));
                ui.separator();

                ui.horizontal(|ui| {
                    ui.label(dim("Сортировка"));
                    let text = match self.sort {
                        Sort::Recent => "Недавние",
                        Sort::Playtime => "Самые играемые",
                        Sort::Name => "По имени",
                    };
                    egui::ComboBox::from_id_salt("sort")
                        .selected_text(text)
                        .show_ui(ui, |ui| {
                            ui.selectable_value(&mut self.sort, Sort::Recent, "Недавние");
                            ui.selectable_value(&mut self.sort, Sort::Playtime, "Самые играемые");
                            ui.selectable_value(&mut self.sort, Sort::Name, "По имени");
                        });
                });
                ui.label(dim("БИБЛИОТЕКА"));

                let order = self.order();
                let now = now_secs();
                let mut clicked = None;
                let list_h = (ui.available_height() - 190.0).max(80.0);
                egui::ScrollArea::vertical()
                    .max_height(list_h)
                    .auto_shrink([false, true])
                    .show(ui, |ui| {
                        for &i in &order {
                            let inst = &self.store.instances[i];
                            let last = inst
                                .last_played
                                .map(|t| format_ago(now, t))
                                .unwrap_or_else(|| "не запускали".into());
                            let playing = self.playing.contains(&inst.name);
                            let text = format!(
                                "{}{}\n{} · {} · {}\n{} · {}",
                                inst.name,
                                if playing { "   [в игре]" } else { "" },
                                inst.mc_version,
                                inst.loader.name(),
                                format_playtime(inst.playtime_secs),
                                "последний запуск",
                                last
                            );
                            if ui.selectable_label(i == self.selected, text).clicked() {
                                clicked = Some(i);
                            }
                        }
                    });
                if let Some(i) = clicked {
                    self.selected = i;
                    self.confirm_delete = false;
                    self.mods.installed_dirty = true;
                    self.mods.updates.clear();
                    self.mods.checked = false;
                    self.dirty = true;
                }

                ui.add_space(6.0);
                let w = ui.available_width();
                if mc_button(ui, "+ Новая сборка", vec2(w, 34.0), theme::GRAY_BTN, 15.0).clicked()
                {
                    let latest = self
                        .manifest
                        .as_ref()
                        .map(|m| m.latest.release.clone())
                        .unwrap_or_default();
                    self.new_inst.open = true;
                    self.new_inst.name = format!("Сборка {}", self.store.instances.len() + 1);
                    self.new_inst.version = latest;
                    self.new_inst.loader = Loader::Vanilla;
                }

                ui.with_layout(Layout::bottom_up(Align::Min), |ui| {
                    let w = ui.available_width();
                    if let Some(acc) = self.store.account.clone() {
                        if mc_button(ui, "Выйти", vec2(w, 30.0), theme::GRAY_BTN, 14.0).clicked() {
                            self.store.account = None;
                            self.store.save_account();
                        }
                        ui.label(
                            RichText::new(format!("Аккаунт: {}", acc.name))
                                .color(theme::GREEN_LIGHT),
                        );
                    } else {
                        if mc_button_ex(
                            ui,
                            "Войти через Microsoft",
                            vec2(w, 34.0),
                            theme::GRAY_BTN,
                            14.0,
                            !self.auth.running,
                        )
                        .clicked()
                        {
                            self.start_login();
                        }
                        ui.label(dim("Без входа: офлайн-режим по нику"));
                    }
                    ui.separator();
                });
            });
    }

    pub fn draw_bottom_bar(&mut self, root: &mut Ui) {
        egui::Panel::bottom("bottom_bar")
            .exact_size(92.0)
            .frame(egui::Frame::new().fill(theme::PANEL).inner_margin(12.0))
            .show(root, |ui| {
                let total_w = ui.available_width();
                let left_w = 200.0;
                let btn_w = 230.0;
                let mid_w = (total_w - left_w - btn_w - 32.0).max(120.0);
                ui.horizontal_centered(|ui| {
                    ui.vertical(|ui| {
                        ui.set_width(left_w);
                        if let Some(acc) = &self.store.account {
                            ui.label(dim("Игрок"));
                            ui.label(RichText::new(&acc.name).size(18.0).strong());
                        } else {
                            ui.label(dim("Ник (офлайн)"));
                            let r = ui.add(
                                TextEdit::singleline(&mut self.store.settings.nickname)
                                    .desired_width(left_w),
                            );
                            if r.changed() {
                                self.dirty = true;
                            }
                        }
                    });

                    ui.allocate_ui(vec2(mid_w, 58.0), |ui| {
                        ui.set_width(mid_w);
                        ui.vertical(|ui| {
                            if let Some(b) = &self.busy {
                                ui.label(RichText::new(&b.label).color(theme::TEXT_DIM));
                                let bar = if b.total > 0 {
                                    ProgressBar::new(b.done as f32 / b.total as f32)
                                        .text(format!("{} / {}", b.done, b.total))
                                } else {
                                    ProgressBar::new(0.0).animate(true)
                                };
                                ui.add(bar.desired_width(mid_w));
                            } else if !self.status.is_empty() {
                                let color = if self.status.starts_with("Ошибка") {
                                    egui::Color32::from_rgb(0xe0, 0x6a, 0x5a)
                                } else {
                                    theme::GREEN_LIGHT
                                };
                                ui.label(RichText::new(&self.status).color(color));
                            } else if let Some(e) = &self.manifest_err {
                                ui.label(
                                    RichText::new(format!("Нет связи с Mojang: {e}"))
                                        .color(egui::Color32::from_rgb(0xe0, 0x6a, 0x5a)),
                                );
                            }
                        });
                    });

                    let playing = self
                        .cur()
                        .is_some_and(|i| self.playing.contains(&i.name));
                    let (label, base, enabled) = if self.busy.is_some() {
                        ("ЗАГРУЗКА…", theme::GRAY_BTN, false)
                    } else if playing {
                        ("В ИГРЕ", theme::GRAY_BTN, false)
                    } else {
                        ("ИГРАТЬ", theme::GREEN, self.cur().is_some())
                    };
                    if mc_button_ex(ui, label, vec2(btn_w, 58.0), base, 26.0, enabled).clicked() {
                        self.start_launch();
                    }
                });
            });
    }

    pub fn draw_central(&mut self, root: &mut Ui) {
        egui::CentralPanel::default().show(root, |ui| {
            if let Some((tag, url)) = self.update.clone() {
                egui::Frame::new()
                    .fill(egui::Color32::from_rgb(0x2b, 0x4a, 0x24))
                    .inner_margin(8.0)
                    .show(ui, |ui| {
                        ui.horizontal(|ui| {
                            ui.label(format!("Доступна новая версия лаунчера: {tag}"));
                            if ui
                                .add_enabled(self.busy.is_none(), egui::Button::new("Обновить"))
                                .clicked()
                            {
                                self.start_update_apply(tag, url);
                            }
                        });
                    });
                ui.add_space(6.0);
            }
            if let Some(tag) = self.update_ready.clone() {
                egui::Frame::new()
                    .fill(egui::Color32::from_rgb(0x2b, 0x4a, 0x24))
                    .inner_margin(8.0)
                    .show(ui, |ui| {
                        ui.horizontal(|ui| {
                            ui.label(format!("Лаунчер обновлён до {tag}."));
                            if ui.button("Перезапустить сейчас").clicked() {
                                self.restart();
                            }
                        });
                    });
                ui.add_space(6.0);
            }

            ui.horizontal(|ui| {
                for (tab, label) in [
                    (Tab::Play, "Игра"),
                    (Tab::Mods, "Моды"),
                    (Tab::Settings, "Настройки"),
                    (Tab::Console, "Консоль"),
                    (Tab::Bedrock, "Bedrock"),
                ] {
                    if ui
                        .selectable_label(self.tab == tab, RichText::new(label).size(17.0))
                        .clicked()
                    {
                        self.tab = tab;
                    }
                }
            });
            ui.separator();

            egui::ScrollArea::vertical()
                .auto_shrink([false, false])
                .show(ui, |ui| match self.tab {
                    Tab::Play => self.tab_play(ui),
                    Tab::Mods => self.tab_mods(ui),
                    Tab::Settings => self.tab_settings(ui),
                    Tab::Console => self.tab_console(ui),
                    Tab::Bedrock => self.tab_bedrock(ui),
                });
        });
    }

    fn tab_play(&mut self, ui: &mut Ui) {
        if self.store.instances.is_empty() {
            if let Some(e) = self.manifest_err.clone() {
                ui.colored_label(
                    egui::Color32::from_rgb(0xe0, 0x6a, 0x5a),
                    format!("Не удалось загрузить список версий: {e}"),
                );
                if ui.button("Повторить").clicked() {
                    self.manifest_err = None;
                    self.spawn(|rep| {
                        rep.send(Msg::Manifest(
                            mojang::fetch_manifest().map_err(|e| format!("{e:#}")),
                        ));
                    });
                }
            } else {
                ui.label("Загружаю список версий…");
            }
            return;
        }

        let idx = self.selected.min(self.store.instances.len() - 1);
        let inst: Instance = self.store.instances[idx].clone();
        let now = now_secs();
        let playing = self.playing.contains(&inst.name);

        card_frame().show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.label(RichText::new(&inst.name).size(30.0).strong());
            ui.add_space(6.0);
            egui::Grid::new("stats")
                .num_columns(2)
                .spacing([24.0, 8.0])
                .show(ui, |ui| {
                    stat(ui, "Версия", &inst.mc_version);
                    stat(ui, "Загрузчик", inst.loader.name());
                    stat(ui, "Наиграно", &format_playtime(inst.playtime_secs));
                    stat(ui, "Запусков", &inst.launches.to_string());
                    stat(
                        ui,
                        "Последний запуск",
                        &inst
                            .last_played
                            .map(|t| format_ago(now, t))
                            .unwrap_or_else(|| "ещё не запускали".into()),
                    );
                });
            ui.add_space(8.0);
            ui.horizontal(|ui| {
                if ui.button("Открыть папку").clicked() {
                    paths::open_folder(&paths::instance_dir(&inst.name));
                }
                if ui
                    .add_enabled(!playing, egui::Button::new("Удалить сборку"))
                    .clicked()
                {
                    self.confirm_delete = true;
                }
            });
        });

        ui.add_space(8.0);

        let versions = self.visible_versions(&inst.mc_version);
        let key = Self::loader_key(inst.loader, &inst.mc_version);
        let lvers: Vec<String> = self.loader_cache.get(&key).cloned().unwrap_or_default();
        let loading_lv = self.loader_pending.contains(&key);
        let global_mem = self.store.settings.memory_mb;
        let mut changed = false;
        {
            let inst = &mut self.store.instances[idx];
            card_frame().show(ui, |ui| {
                ui.set_width(ui.available_width());
                ui.label(RichText::new("Параметры сборки").size(20.0).strong());
                ui.add_space(4.0);
                egui::Grid::new("params")
                    .num_columns(2)
                    .spacing([24.0, 10.0])
                    .show(ui, |ui| {
                        ui.label(RichText::new("Версия игры").color(theme::TEXT_DIM));
                        egui::ComboBox::from_id_salt("ver")
                            .selected_text(inst.mc_version.clone())
                            .width(220.0)
                            .show_ui(ui, |ui| {
                                egui::ScrollArea::vertical().max_height(320.0).show(ui, |ui| {
                                    for v in &versions {
                                        if ui
                                            .selectable_value(&mut inst.mc_version, v.clone(), v)
                                            .changed()
                                        {
                                            inst.loader_version = None;
                                            inst.reset_loader_cache();
                                            changed = true;
                                        }
                                    }
                                });
                            });
                        ui.end_row();

                        ui.label(RichText::new("Загрузчик модов").color(theme::TEXT_DIM));
                        egui::ComboBox::from_id_salt("loader")
                            .selected_text(inst.loader.name())
                            .width(220.0)
                            .show_ui(ui, |ui| {
                                for l in Loader::ALL {
                                    if ui.selectable_value(&mut inst.loader, l, l.name()).changed()
                                    {
                                        inst.loader_version = None;
                                        inst.reset_loader_cache();
                                        changed = true;
                                    }
                                }
                            });
                        ui.end_row();

                        if inst.loader != Loader::Vanilla {
                            ui.label(RichText::new("Версия загрузчика").color(theme::TEXT_DIM));
                            let sel = inst
                                .loader_version
                                .clone()
                                .unwrap_or_else(|| "Последняя (авто)".into());
                            ui.horizontal(|ui| {
                                egui::ComboBox::from_id_salt("lver")
                                    .selected_text(sel)
                                    .width(220.0)
                                    .show_ui(ui, |ui| {
                                        if ui
                                            .selectable_label(
                                                inst.loader_version.is_none(),
                                                "Последняя (авто)",
                                            )
                                            .clicked()
                                        {
                                            inst.loader_version = None;
                                            inst.reset_loader_cache();
                                            changed = true;
                                        }
                                        egui::ScrollArea::vertical().max_height(280.0).show(
                                            ui,
                                            |ui| {
                                                for v in &lvers {
                                                    let cur = inst.loader_version.as_deref()
                                                        == Some(v.as_str());
                                                    if ui.selectable_label(cur, v).clicked() {
                                                        inst.loader_version = Some(v.clone());
                                                        inst.reset_loader_cache();
                                                        changed = true;
                                                    }
                                                }
                                            },
                                        );
                                    });
                                if loading_lv {
                                    ui.spinner();
                                } else if lvers.is_empty() {
                                    ui.label(dim("для этой версии игры не найдено"));
                                }
                            });
                            ui.end_row();
                        }

                        ui.label(RichText::new("Память").color(theme::TEXT_DIM));
                        ui.horizontal(|ui| {
                            let mut custom = inst.memory_mb.is_some();
                            if ui.checkbox(&mut custom, "своя").changed() {
                                inst.memory_mb = if custom { Some(global_mem) } else { None };
                                changed = true;
                            }
                            if let Some(m) = &mut inst.memory_mb
                                && ui
                                    .add(
                                        egui::Slider::new(m, 1024..=32768)
                                            .step_by(256.0)
                                            .suffix(" МБ"),
                                    )
                                    .changed()
                            {
                                changed = true;
                            }
                            if inst.memory_mb.is_none() {
                                ui.label(dim(&format!("общая настройка: {global_mem} МБ")));
                            }
                        });
                        ui.end_row();
                    });
            });
        }
        if changed {
            self.dirty = true;
            self.mods.results.clear();
        }
    }

    pub fn draw_windows(&mut self, ctx: &egui::Context) {
        self.window_new_instance(ctx);
        self.window_delete(ctx);
        self.window_auth(ctx);
        self.window_update(ctx);
    }

    /// Окно «Вышло обновление» при запуске.
    fn window_update(&mut self, ctx: &egui::Context) {
        if !self.update_popup {
            return;
        }
        let Some((tag, url)) = self.update.clone() else {
            self.update_popup = false;
            return;
        };
        let mut later = false;
        let mut apply = false;
        egui::Window::new("Вышло обновление")
            .collapsible(false)
            .resizable(false)
            .anchor(Align2::CENTER_CENTER, [0.0, 0.0])
            .show(ctx, |ui| {
                ui.label(format!(
                    "Вышла новая версия лаунчера: {tag} (у вас {}).",
                    env!("CARGO_PKG_VERSION")
                ));
                ui.add_space(8.0);
                ui.horizontal(|ui| {
                    if ui.add_enabled(self.busy.is_none(), egui::Button::new("Обновить")).clicked() {
                        apply = true;
                    }
                    if ui.button("Позже").clicked() {
                        later = true;
                    }
                });
            });
        if apply {
            self.update_popup = false;
            self.start_update_apply(tag, url);
        } else if later {
            self.update_popup = false;
        }
    }

    fn window_new_instance(&mut self, ctx: &egui::Context) {
        if !self.new_inst.open {
            return;
        }
        let versions = self.visible_versions(&self.new_inst.version.clone());
        let have_manifest = self.manifest.is_some();
        let wanted = paths::sanitize(&self.new_inst.name);
        let name_ok = !self.new_inst.name.trim().is_empty()
            && !self
                .store
                .instances
                .iter()
                .any(|i| paths::sanitize(&i.name).eq_ignore_ascii_case(&wanted));
        let mut open = true;
        let mut create = false;
        let mut cancel = false;
        egui::Window::new("Новая сборка")
            .open(&mut open)
            .collapsible(false)
            .resizable(false)
            .anchor(Align2::CENTER_CENTER, [0.0, 0.0])
            .show(ctx, |ui| {
                egui::Grid::new("new_inst").num_columns(2).spacing([16.0, 10.0]).show(ui, |ui| {
                    ui.label("Название");
                    ui.add(TextEdit::singleline(&mut self.new_inst.name).desired_width(220.0));
                    ui.end_row();

                    ui.label("Версия игры");
                    egui::ComboBox::from_id_salt("new_ver")
                        .selected_text(self.new_inst.version.clone())
                        .width(220.0)
                        .show_ui(ui, |ui| {
                            egui::ScrollArea::vertical().max_height(300.0).show(ui, |ui| {
                                for v in &versions {
                                    ui.selectable_value(&mut self.new_inst.version, v.clone(), v);
                                }
                            });
                        });
                    ui.end_row();

                    ui.label("Загрузчик");
                    egui::ComboBox::from_id_salt("new_loader")
                        .selected_text(self.new_inst.loader.name())
                        .width(220.0)
                        .show_ui(ui, |ui| {
                            for l in Loader::ALL {
                                ui.selectable_value(&mut self.new_inst.loader, l, l.name());
                            }
                        });
                    ui.end_row();
                });
                if !have_manifest {
                    ui.label(dim("Список версий ещё загружается…"));
                }
                if !name_ok {
                    ui.label(dim("Название пустое или уже занято."));
                }
                ui.add_space(6.0);
                ui.horizontal(|ui| {
                    if ui
                        .add_enabled(
                            name_ok && !self.new_inst.version.is_empty(),
                            egui::Button::new("Создать"),
                        )
                        .clicked()
                    {
                        create = true;
                    }
                    if ui.button("Отмена").clicked() {
                        cancel = true;
                    }
                });
            });
        if create {
            let n = &self.new_inst;
            self.store
                .instances
                .push(Instance::new(n.name.trim(), n.version.clone(), n.loader));
            self.selected = self.store.instances.len() - 1;
            self.tab = Tab::Play;
            self.mods.installed_dirty = true;
            self.dirty = true;
            self.new_inst.open = false;
        } else if cancel || !open {
            self.new_inst.open = false;
        }
    }

    fn window_delete(&mut self, ctx: &egui::Context) {
        if !self.confirm_delete {
            return;
        }
        let Some(inst) = self.cur().cloned() else {
            self.confirm_delete = false;
            return;
        };
        let mut open = true;
        let mut yes = false;
        let mut no = false;
        egui::Window::new("Удалить сборку?")
            .open(&mut open)
            .collapsible(false)
            .resizable(false)
            .anchor(Align2::CENTER_CENTER, [0.0, 0.0])
            .show(ctx, |ui| {
                ui.label(format!("Сборка «{}» будет удалена вместе с миром, модами и настройками.", inst.name));
                ui.add_space(6.0);
                ui.horizontal(|ui| {
                    if ui.button("Удалить").clicked() {
                        yes = true;
                    }
                    if ui.button("Отмена").clicked() {
                        no = true;
                    }
                });
            });
        if yes {
            let _ = std::fs::remove_dir_all(paths::instance_dir(&inst.name));
            self.store.instances.retain(|i| i.name != inst.name);
            self.selected = self.selected.min(self.store.instances.len().saturating_sub(1));
            self.mods.installed_dirty = true;
            self.dirty = true;
            self.confirm_delete = false;
        } else if no || !open {
            self.confirm_delete = false;
        }
    }
}

fn stat(ui: &mut Ui, name: &str, value: &str) {
    ui.label(RichText::new(name).color(theme::TEXT_DIM));
    ui.label(RichText::new(value).size(16.0));
    ui.end_row();
}
