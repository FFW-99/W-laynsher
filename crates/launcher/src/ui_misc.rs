use eframe::egui::{self, Align2, RichText, TextEdit, Ui, vec2};

use crate::app::LauncherApp;
use crate::widgets::{card_frame, mc_button};
use crate::{auth, bedrock, paths, theme};

impl LauncherApp {
    pub fn tab_settings(&mut self, ui: &mut Ui) {
        let mut changed = false;

        card_frame().show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.label(RichText::new("Запуск").size(20.0).strong());
            ui.add_space(4.0);
            egui::Grid::new("set_launch").num_columns(2).spacing([24.0, 10.0]).show(ui, |ui| {
                ui.label(RichText::new("Память по умолчанию").color(theme::TEXT_DIM));
                changed |= ui
                    .add(
                        egui::Slider::new(&mut self.store.settings.memory_mb, 1024..=32768)
                            .step_by(256.0)
                            .suffix(" МБ"),
                    )
                    .changed();
                ui.end_row();

                ui.label(RichText::new("Путь к Java").color(theme::TEXT_DIM));
                changed |= ui
                    .add(
                        TextEdit::singleline(&mut self.store.settings.java_path)
                            .hint_text("пусто = Java от Mojang скачается сама")
                            .desired_width(380.0),
                    )
                    .changed();
                ui.end_row();

                ui.label(RichText::new("Доп. аргументы JVM").color(theme::TEXT_DIM));
                changed |= ui
                    .add(
                        TextEdit::singleline(&mut self.store.settings.jvm_args)
                            .hint_text("например: -XX:+UseG1GC")
                            .desired_width(380.0),
                    )
                    .changed();
                ui.end_row();

                ui.label(RichText::new("Список версий").color(theme::TEXT_DIM));
                ui.horizontal(|ui| {
                    changed |= ui
                        .checkbox(&mut self.store.settings.show_snapshots, "снапшоты")
                        .changed();
                    changed |= ui
                        .checkbox(&mut self.store.settings.show_old, "старые (beta/alpha)")
                        .changed();
                });
                ui.end_row();
            });
        });

        ui.add_space(8.0);
        card_frame().show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.label(RichText::new("Аккаунт Microsoft").size(20.0).strong());
            ui.add_space(4.0);
            ui.horizontal(|ui| {
                ui.label(RichText::new("Client ID приложения Azure").color(theme::TEXT_DIM));
                changed |= ui
                    .add(
                        TextEdit::singleline(&mut self.store.settings.client_id)
                            .hint_text("xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx")
                            .desired_width(340.0),
                    )
                    .changed();
            });
            ui.collapsing("Как получить Client ID", |ui| {
                ui.label(auth::NO_CLIENT_ID);
            });
            ui.label(
                RichText::new("Токен входа хранится в файле account.json в папке данных лаунчера.")
                    .size(12.0)
                    .color(theme::TEXT_DIM),
            );
        });

        ui.add_space(8.0);
        let mut check_now = false;
        card_frame().show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.label(RichText::new("Обновления лаунчера").size(20.0).strong());
            ui.add_space(4.0);
            changed |= ui
                .checkbox(
                    &mut self.store.settings.auto_update,
                    "Проверять обновления автоматически раз в 24 часа",
                )
                .changed();
            changed |= ui
                .add_enabled(
                    self.store.settings.auto_update,
                    egui::Checkbox::new(
                        &mut self.store.settings.auto_install,
                        "Устанавливать найденное обновление сразу",
                    ),
                )
                .changed();
            ui.add_space(4.0);
            ui.horizontal(|ui| {
                if ui
                    .add_enabled(
                        !self.update_checking && self.busy.is_none(),
                        egui::Button::new("Проверить обновления сейчас"),
                    )
                    .clicked()
                {
                    check_now = true;
                }
                if self.update_checking {
                    ui.spinner();
                }
            });
            if let Some(m) = &self.update_msg {
                ui.label(m);
            }
            let last = self.store.settings.last_update_check;
            ui.label(
                RichText::new(if last == 0 {
                    "Последняя проверка: ещё не проводилась".to_string()
                } else {
                    format!("Последняя проверка: {}", crate::model::format_ago(crate::model::now_secs(), last))
                })
                .size(12.0)
                .color(theme::TEXT_DIM),
            );
        });
        if check_now {
            self.start_update_check(true);
        }

        ui.add_space(8.0);
        card_frame().show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.label(RichText::new("О программе").size(20.0).strong());
            ui.label(format!("w-Launcher {}", env!("CARGO_PKG_VERSION")));
            ui.label(format!("Автор: {}", crate::about::AUTHOR));
            ui.horizontal(|ui| {
                ui.label("Лицензия:");
                ui.hyperlink_to(crate::about::LICENSE_NAME, crate::about::LICENSE_URL);
                if let Some(url) = crate::about::repo_url() {
                    ui.label("·");
                    ui.hyperlink_to("Исходный код", url);
                }
            });
            ui.label(
                RichText::new(
                    "Некоммерческое использование. Изменённые версии распространяются под той же лицензией, \
                     с указанием автора.",
                )
                .size(12.0)
                .color(theme::TEXT_DIM),
            );
            ui.collapsing("Текст лицензии", |ui| {
                egui::ScrollArea::vertical().max_height(240.0).show(ui, |ui| {
                    ui.label(RichText::new(crate::about::LICENSE_TEXT).monospace().size(11.0));
                });
            });
            ui.label(
                RichText::new(format!("Папка данных: {}", paths::root().display()))
                    .size(12.0)
                    .color(theme::TEXT_DIM),
            );
            if ui.button("Открыть папку данных").clicked() {
                paths::open_folder(&paths::root());
            }
        });

        if changed {
            self.dirty = true;
        }
    }

    pub fn tab_console(&mut self, ui: &mut Ui) {
        ui.horizontal(|ui| {
            if ui.button("Очистить").clicked() {
                self.log.clear();
            }
            if ui.button("Скопировать всё").clicked() {
                let text = self.log.iter().cloned().collect::<Vec<_>>().join("\n");
                ui.ctx().copy_text(text);
            }
            ui.label(
                RichText::new(format!("строк: {}", self.log.len()))
                    .size(12.0)
                    .color(theme::TEXT_DIM),
            );
        });
        egui::Frame::new()
            .fill(theme::PANEL_DARK)
            .inner_margin(8.0)
            .show(ui, |ui| {
                egui::ScrollArea::vertical()
                    .stick_to_bottom(true)
                    .auto_shrink([false, false])
                    .max_height((ui.available_height() - 8.0).max(120.0))
                    .show(ui, |ui| {
                        ui.set_width(ui.available_width());
                        for line in &self.log {
                            let color = if line.contains("ERROR")
                                || line.contains("ОШИБКА")
                                || line.contains("Exception")
                            {
                                egui::Color32::from_rgb(0xe0, 0x6a, 0x5a)
                            } else if line.contains("WARN") || line.contains("ВНИМАНИЕ") {
                                egui::Color32::from_rgb(0xe0, 0xc0, 0x5a)
                            } else {
                                egui::Color32::from_gray(200)
                            };
                            ui.label(RichText::new(line).monospace().size(12.0).color(color));
                        }
                    });
            });
    }

    pub fn tab_bedrock(&mut self, ui: &mut Ui) {
        card_frame().show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.label(RichText::new("Minecraft Bedrock Edition (ПК)").size(22.0).strong());
            ui.add_space(6.0);
            ui.label(
                "Bedrock нельзя скачать напрямую с серверов Mojang, как Java: игру устанавливает \
                 Microsoft Store. Лаунчер находит установленную Bedrock и запускает её одной кнопкой.",
            );
            ui.add_space(10.0);

            if !bedrock::supported() {
                ui.colored_label(theme::TEXT_DIM, "Bedrock Edition для ПК доступна только в Windows.");
                return;
            }
            match self.bedrock {
                None => {
                    ui.horizontal(|ui| {
                        ui.spinner();
                        ui.label("Проверяю, установлена ли Bedrock…");
                    });
                }
                Some(true) => {
                    if mc_button(ui, "ЗАПУСТИТЬ BEDROCK", vec2(280.0, 50.0), theme::GREEN, 20.0)
                        .clicked()
                    {
                        match bedrock::launch() {
                            Ok(()) => self.status = "Bedrock запускается…".into(),
                            Err(e) => self.status = format!("Ошибка: {e}"),
                        }
                    }
                }
                Some(false) => {
                    ui.label("Bedrock Edition не найдена на этом компьютере.");
                    ui.horizontal(|ui| {
                        if ui.button("Открыть в Microsoft Store").clicked() {
                            bedrock::open_store();
                        }
                        if ui.button("Проверить снова").clicked() {
                            self.bedrock = None;
                            self.bedrock_checking = false;
                        }
                    });
                }
            }
        });
    }

    pub fn window_auth(&mut self, ctx: &egui::Context) {
        if self.auth.code.is_none() && self.auth.error.is_none() {
            return;
        }
        let mut cancel = false;
        let mut close_error = false;
        let code = self.auth.code.clone();
        let error = self.auth.error.clone();
        egui::Window::new("Вход через Microsoft")
            .collapsible(false)
            .resizable(false)
            .anchor(Align2::CENTER_CENTER, [0.0, 0.0])
            .show(ctx, |ui| {
                if let Some(e) = &error {
                    ui.colored_label(egui::Color32::from_rgb(0xe0, 0x6a, 0x5a), e);
                    ui.add_space(6.0);
                    if ui.button("Закрыть").clicked() {
                        close_error = true;
                    }
                } else if let Some((user_code, url)) = &code {
                    ui.label("1. Откройте страницу входа Microsoft:");
                    if ui.link(url).clicked() {
                        ctx.open_url(egui::OpenUrl::new_tab(url));
                    }
                    ui.label("2. Введите этот код:");
                    ui.label(RichText::new(user_code).size(34.0).strong().monospace());
                    ui.label(
                        RichText::new("Окно закроется само, когда вход будет подтверждён.")
                            .size(12.0)
                            .color(theme::TEXT_DIM),
                    );
                    ui.add_space(6.0);
                    ui.horizontal(|ui| {
                        if ui.button("Открыть страницу").clicked() {
                            ctx.open_url(egui::OpenUrl::new_tab(url));
                        }
                        if ui.button("Скопировать код").clicked() {
                            ctx.copy_text(user_code.clone());
                        }
                        if ui.button("Отмена").clicked() {
                            cancel = true;
                        }
                    });
                }
            });
        if cancel {
            self.auth.running = false;
            self.auth.code = None;
        }
        if close_error {
            self.auth.error = None;
        }
    }
}
