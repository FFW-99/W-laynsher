//! Показ ошибки запуска. Без консоли (`windows_subsystem = "windows"`) программа при сбое
//! иначе молча закрывается, и понять причину невозможно.

use std::io::Write;

/// Сохраняет ошибку в `w-launcher-error.log` во временной папке и показывает окно с текстом.
pub fn report(title: &str, text: &str) {
    let path = std::env::temp_dir().join("w-launcher-error.log");
    if let Ok(mut f) = std::fs::OpenOptions::new().create(true).append(true).open(&path) {
        let secs = std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .map(|d| d.as_secs())
            .unwrap_or(0);
        let _ = writeln!(f, "[{secs}] {title}: {text}\n");
    }
    message_box(
        title,
        &format!("{text}\n\nПодробности записаны в файл:\n{}", path.display()),
    );
}

/// При панике (аварийное завершение) тоже показываем причину.
pub fn install_panic_hook(title: &'static str) {
    std::panic::set_hook(Box::new(move |info| report(title, &info.to_string())));
}

#[cfg(windows)]
fn message_box(title: &str, text: &str) {
    use std::os::windows::ffi::OsStrExt;
    fn wide(s: &str) -> Vec<u16> {
        std::ffi::OsStr::new(s).encode_wide().chain(Some(0)).collect()
    }
    unsafe extern "system" {
        fn MessageBoxW(hwnd: *mut core::ffi::c_void, text: *const u16, caption: *const u16, utype: u32) -> i32;
    }
    let (t, c) = (wide(text), wide(title));
    // 0x10 = MB_ICONERROR
    unsafe {
        MessageBoxW(core::ptr::null_mut(), t.as_ptr(), c.as_ptr(), 0x10);
    }
}

#[cfg(not(windows))]
fn message_box(title: &str, text: &str) {
    eprintln!("{title}: {text}");
}
