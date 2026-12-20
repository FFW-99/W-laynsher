// На Windows не показывать чёрное окно консоли в релизной сборке.
#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod about;
mod app;
mod auth;
mod bedrock;
mod config;
mod crash;
mod download;
mod java;
mod launch;
mod loaders;
mod model;
mod modrinth;
mod mojang;
mod net;
mod paths;
mod proc;
mod tasks;
mod theme;
mod ui_mods;
mod ui_misc;
mod ui_play;
mod update;
mod widgets;

fn run(renderer: eframe::Renderer) -> eframe::Result {
    let options = eframe::NativeOptions {
        viewport: eframe::egui::ViewportBuilder::default()
            .with_inner_size([1100.0, 680.0])
            .with_min_inner_size([900.0, 560.0])
            .with_title("w-Launcher"),
        renderer,
        ..Default::default()
    };

    eframe::run_native(
        "w-Launcher",
        options,
        Box::new(|cc| {
            theme::apply(&cc.egui_ctx);
            Ok(Box::new(app::LauncherApp::new(cc.egui_ctx.clone(), true)))
        }),
    )
}

fn main() {
    crash::install_panic_hook("w-Launcher: ошибка");
    // Сначала современная графика (wgpu); если не вышло, запасной вариант через OpenGL.
    if let Err(first) = run(eframe::Renderer::Wgpu)
        && let Err(second) = run(eframe::Renderer::Glow)
    {
        crash::report(
            "w-Launcher не запустился",
            &format!("Не удалось открыть окно.\n\nwgpu: {first}\nOpenGL: {second}"),
        );
    }
}
