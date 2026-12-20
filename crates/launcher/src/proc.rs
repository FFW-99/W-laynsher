use anyhow::{Context, Result};
use std::io::{BufRead, BufReader, Read};
use std::process::{Command, ExitStatus, Stdio};

use crate::tasks::Reporter;

fn pump<R: Read>(r: Option<R>, rep: &Reporter) {
    let Some(r) = r else { return };
    let mut reader = BufReader::new(r);
    let mut buf = Vec::new();
    loop {
        buf.clear();
        match reader.read_until(b'\n', &mut buf) {
            Ok(0) | Err(_) => break,
            Ok(_) => {
                let line = String::from_utf8_lossy(&buf);
                rep.log(line.trim_end_matches(['\r', '\n']).to_string());
            }
        }
    }
}

/// Запускает процесс, построчно отправляет его вывод в консоль лаунчера и ждёт завершения.
/// `on_spawn` вызывается сразу после успешного старта.
pub fn run_logged(
    cmd: &mut Command,
    rep: &Reporter,
    on_spawn: impl FnOnce(),
) -> Result<ExitStatus> {
    cmd.stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .stdin(Stdio::null());
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        cmd.creation_flags(0x0800_0000); // CREATE_NO_WINDOW
    }
    let mut child = cmd.spawn().context("не удалось запустить процесс")?;
    on_spawn();

    let out = child.stdout.take();
    let err = child.stderr.take();
    let (r1, r2) = (rep.clone(), rep.clone());
    let t1 = std::thread::spawn(move || pump(out, &r1));
    let t2 = std::thread::spawn(move || pump(err, &r2));
    let status = child.wait().context("ожидание процесса")?;
    let _ = t1.join();
    let _ = t2.join();
    Ok(status)
}
