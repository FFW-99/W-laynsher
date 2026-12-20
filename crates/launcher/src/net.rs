use anyhow::{Context, Result, bail};
use reqwest::blocking::Client;
use serde::de::DeserializeOwned;
use sha1::{Digest, Sha1};
use std::fs;
use std::io::{Read, Write};
use std::path::Path;
use std::sync::OnceLock;
use std::time::Duration;

pub const USER_AGENT: &str = concat!("w-Launcher/", env!("CARGO_PKG_VERSION"));

pub fn client() -> &'static Client {
    static C: OnceLock<Client> = OnceLock::new();
    C.get_or_init(|| {
        Client::builder()
            .user_agent(USER_AGENT)
            .connect_timeout(Duration::from_secs(15))
            .timeout(Duration::from_secs(900))
            .build()
            .expect("не удалось создать HTTP-клиент")
    })
}

pub fn get_json<T: DeserializeOwned>(url: &str) -> Result<T> {
    let resp = client()
        .get(url)
        .send()
        .with_context(|| format!("запрос {url}"))?
        .error_for_status()
        .with_context(|| format!("ответ сервера {url}"))?;
    resp.json::<T>()
        .with_context(|| format!("разбор JSON от {url}"))
}

pub fn get_text(url: &str) -> Result<String> {
    client()
        .get(url)
        .send()
        .with_context(|| format!("запрос {url}"))?
        .error_for_status()
        .with_context(|| format!("ответ сервера {url}"))?
        .text()
        .with_context(|| format!("чтение ответа {url}"))
}

pub fn hex(bytes: impl AsRef<[u8]>) -> String {
    bytes.as_ref().iter().map(|b| format!("{b:02x}")).collect()
}

pub fn sha1_file(path: &Path) -> Result<String> {
    let mut f = fs::File::open(path).with_context(|| format!("открытие {}", path.display()))?;
    let mut h = Sha1::new();
    let mut buf = [0u8; 65536];
    loop {
        let n = f.read(&mut buf)?;
        if n == 0 {
            break;
        }
        h.update(&buf[..n]);
    }
    Ok(hex(h.finalize()))
}

fn try_download(url: &str, tmp: &Path, sha1: Option<&str>) -> Result<()> {
    let mut resp = client().get(url).send()?.error_for_status()?;
    let mut f = fs::File::create(tmp)?;
    let mut h = Sha1::new();
    let mut buf = [0u8; 65536];
    loop {
        let n = resp.read(&mut buf)?;
        if n == 0 {
            break;
        }
        f.write_all(&buf[..n])?;
        h.update(&buf[..n]);
    }
    f.flush()?;
    drop(f);
    if let Some(expected) = sha1
        && !expected.is_empty()
    {
        let got = hex(h.finalize());
        if !got.eq_ignore_ascii_case(expected) {
            bail!("не совпала контрольная сумма {url}: получено {got}, ожидалось {expected}");
        }
    }
    Ok(())
}

/// Скачивает файл во временный `.part`, проверяет SHA1 и только потом кладёт на место.
/// Три попытки с паузой.
pub fn download_to(url: &str, dest: &Path, sha1: Option<&str>) -> Result<()> {
    if let Some(p) = dest.parent() {
        fs::create_dir_all(p)?;
    }
    let mut tmp_name = dest.file_name().unwrap_or_default().to_os_string();
    tmp_name.push(".part");
    let tmp = dest.with_file_name(tmp_name);

    let mut last: Option<anyhow::Error> = None;
    for attempt in 0..3u64 {
        match try_download(url, &tmp, sha1) {
            Ok(()) => {
                if dest.exists() {
                    let _ = fs::remove_file(dest);
                }
                fs::rename(&tmp, dest)
                    .with_context(|| format!("сохранение {}", dest.display()))?;
                return Ok(());
            }
            Err(e) => {
                last = Some(e);
                std::thread::sleep(Duration::from_millis(600 * (attempt + 1)));
            }
        }
    }
    let _ = fs::remove_file(&tmp);
    Err(last
        .unwrap_or_else(|| anyhow::anyhow!("неизвестная ошибка загрузки"))
        .context(format!("не удалось скачать {url}")))
}
