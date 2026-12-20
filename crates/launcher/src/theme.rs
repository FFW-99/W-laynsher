use eframe::egui::{self, Color32, CornerRadius, Stroke, Visuals};

// Палитра в духе официального лаунчера Minecraft.
pub const BG: Color32 = Color32::from_rgb(0x1e, 0x1e, 0x1f);
pub const PANEL: Color32 = Color32::from_rgb(0x31, 0x32, 0x33);
pub const PANEL_DARK: Color32 = Color32::from_rgb(0x12, 0x12, 0x12);
pub const GRAY_BTN: Color32 = Color32::from_rgb(0x58, 0x58, 0x5a);
pub const GREEN: Color32 = Color32::from_rgb(0x3c, 0x85, 0x27);
pub const GREEN_LIGHT: Color32 = Color32::from_rgb(0x6d, 0xc2, 0x4a);
pub const TEXT_DIM: Color32 = Color32::from_rgb(0xa0, 0xa0, 0xa0);

pub fn apply(ctx: &egui::Context) {
    let mut v = Visuals::dark();
    v.panel_fill = BG;
    v.window_fill = PANEL;
    v.extreme_bg_color = PANEL_DARK;
    v.selection.bg_fill = GREEN;
    v.selection.stroke = Stroke::new(1.0, Color32::WHITE);

    // Всё блочное, без скруглений.
    v.window_corner_radius = CornerRadius::ZERO;
    v.menu_corner_radius = CornerRadius::ZERO;
    for w in [
        &mut v.widgets.noninteractive,
        &mut v.widgets.inactive,
        &mut v.widgets.hovered,
        &mut v.widgets.active,
        &mut v.widgets.open,
    ] {
        w.corner_radius = CornerRadius::ZERO;
    }
    v.widgets.inactive.bg_fill = GRAY_BTN;
    v.widgets.inactive.weak_bg_fill = PANEL;
    v.widgets.hovered.weak_bg_fill = Color32::from_rgb(0x44, 0x45, 0x46);

    ctx.set_visuals(v);

    ctx.global_style_mut(|style| {
        style.spacing.item_spacing = egui::vec2(8.0, 8.0);
        style.spacing.button_padding = egui::vec2(10.0, 6.0);
    });
}
