use eframe::egui::{
    self, Align2, Color32, CornerRadius, FontId, Rect, Response, Sense, Stroke, StrokeKind, Ui,
    Vec2, pos2, vec2,
};

fn lighten(c: Color32, a: u8) -> Color32 {
    Color32::from_rgb(
        c.r().saturating_add(a),
        c.g().saturating_add(a),
        c.b().saturating_add(a),
    )
}

fn darken(c: Color32, a: u8) -> Color32 {
    Color32::from_rgb(
        c.r().saturating_sub(a),
        c.g().saturating_sub(a),
        c.b().saturating_sub(a),
    )
}

/// Кнопка с «объёмной» рамкой, как в лаунчере Minecraft.
pub fn mc_button(ui: &mut Ui, text: &str, size: Vec2, base: Color32, font_size: f32) -> Response {
    mc_button_ex(ui, text, size, base, font_size, true)
}

/// То же, но кнопку можно сделать неактивной.
pub fn mc_button_ex(
    ui: &mut Ui,
    text: &str,
    size: Vec2,
    base: Color32,
    font_size: f32,
    enabled: bool,
) -> Response {
    let sense = if enabled { Sense::click() } else { Sense::hover() };
    let (rect, response) = ui.allocate_exact_size(size, sense);
    if ui.is_rect_visible(rect) {
        let mut fill = if enabled { base } else { Color32::from_rgb(0x4a, 0x4a, 0x4b) };
        if enabled {
            if response.is_pointer_button_down_on() {
                fill = darken(base, 18);
            } else if response.hovered() {
                fill = lighten(base, 18);
            }
        }

        let p = ui.painter();
        let t = 3.0;
        let light = lighten(fill, 40);
        let dark = darken(fill, 50);

        p.rect_filled(rect, CornerRadius::ZERO, fill);
        p.rect_filled(
            Rect::from_min_size(rect.min, vec2(rect.width(), t)),
            CornerRadius::ZERO,
            light,
        );
        p.rect_filled(
            Rect::from_min_size(rect.min, vec2(t, rect.height())),
            CornerRadius::ZERO,
            light,
        );
        p.rect_filled(
            Rect::from_min_max(pos2(rect.min.x, rect.max.y - t), rect.max),
            CornerRadius::ZERO,
            dark,
        );
        p.rect_filled(
            Rect::from_min_max(pos2(rect.max.x - t, rect.min.y), rect.max),
            CornerRadius::ZERO,
            dark,
        );
        p.rect_stroke(
            rect,
            CornerRadius::ZERO,
            Stroke::new(1.0, Color32::BLACK),
            StrokeKind::Inside,
        );
        let text_color = if enabled { Color32::WHITE } else { Color32::from_gray(150) };
        p.text(
            rect.center(),
            Align2::CENTER_CENTER,
            text,
            FontId::proportional(font_size),
            text_color,
        );
    }
    response
}

/// Тёмная рамка-карточка с блочным контуром.
pub fn card_frame() -> egui::Frame {
    egui::Frame::new()
        .fill(crate::theme::PANEL)
        .stroke(Stroke::new(2.0, Color32::BLACK))
        .inner_margin(16.0)
}
