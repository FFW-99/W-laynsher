use anyhow::{Result, bail};
use std::collections::VecDeque;
use std::fs;
use std::path::PathBuf;
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};

use crate::net;
use crate::tasks::Reporter;

#[derive(Clone, Debug)]
pub struct DlItem {
    pub url: String,
    pub dest: PathBuf,
    pub sha1: Option<String>,
    /// 0 = размер неизвестен.
    pub size: u64,
    /// Проверять ли SHA1 уже существующего файла (для ресурсов игры хватает размера).
    pub verify_existing: bool,
}

pub fn needs_download(it: &DlItem) -> bool {
    let Ok(md) = fs::metadata(&it.dest) else {
        return true;
    };
    if it.size > 0 && md.len() != it.size {
        return true;
    }
    if it.verify_existing
        && let Some(h) = &it.sha1
        && !h.is_empty()
    {
        return net::sha1_file(&it.dest)
            .map(|got| !got.eq_ignore_ascii_case(h))
            .unwrap_or(true);
    }
    false
}

/// Параллельная загрузка (до 16 потоков) с проверкой SHA1 и отчётом о прогрессе.
pub fn download_all(items: Vec<DlItem>, label: &str, rep: &Reporter) -> Result<()> {
    let pending: Vec<DlItem> = items.into_iter().filter(needs_download).collect();
    if let Some(bad) = pending.iter().find(|i| i.url.is_empty()) {
        bail!(
            "нет ссылки для файла {} (его должен был создать установщик загрузчика)",
            bad.dest.display()
        );
    }
    if pending.is_empty() {
        return Ok(());
    }

    let total = pending.len() as u64;
    let workers = pending.len().min(16);
    let queue = Mutex::new(VecDeque::from(pending));
    let done = AtomicU64::new(0);
    let failed = AtomicBool::new(false);
    let first_err: Mutex<Option<anyhow::Error>> = Mutex::new(None);
    rep.progress(label, 0, total);

    std::thread::scope(|s| {
        for _ in 0..workers {
            s.spawn(|| {
                loop {
                    if failed.load(Ordering::Relaxed) {
                        break;
                    }
                    let Some(item) = queue.lock().unwrap().pop_front() else {
                        break;
                    };
                    match net::download_to(&item.url, &item.dest, item.sha1.as_deref()) {
                        Ok(()) => {
                            let d = done.fetch_add(1, Ordering::Relaxed) + 1;
                            if d.is_multiple_of(8) || d == total {
                                rep.progress(label, d, total);
                            }
                        }
                        Err(e) => {
                            failed.store(true, Ordering::Relaxed);
                            first_err.lock().unwrap().get_or_insert(e);
                            break;
                        }
                    }
                }
            });
        }
    });

    match first_err.into_inner().unwrap() {
        Some(e) => Err(e),
        None => Ok(()),
    }
}
