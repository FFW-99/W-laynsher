use eframe::egui::Context;
use std::sync::mpsc::Sender;
use std::time::Duration;

use crate::auth::Account;
use crate::model::Instance;
use crate::modrinth::{Hit, UpdateInfo};
use crate::mojang::Manifest;
use crate::update::Check;

/// Сообщения из фоновых потоков в интерфейс.
pub enum Msg {
    Manifest(Result<Manifest, String>),
    Progress { label: String, done: u64, total: u64 },
    Status(String),
    Log(String),
    TaskDone(Result<String, String>),
    GameStarted(String),
    GameExited { instance: String, secs: u64, code: Option<i32> },
    Resolved { instance: String, id: String },
    AuthCode { user_code: String, url: String },
    AuthDone(Result<Account, String>),
    AccountUpdated(Account),
    LoaderVersions { key: String, list: Result<Vec<String>, String> },
    Search { offset: u32, result: Result<Vec<Hit>, String> },
    Updates(Result<Vec<UpdateInfo>, String>),
    ModsChanged,
    ModpackInstalled(Result<Instance, String>),
    UpdateChecked { result: Result<Check, String>, manual: bool },
    UpdateApplied(Result<String, String>),
    BedrockInstalled(bool),
}

#[derive(Clone)]
pub struct Reporter {
    pub tx: Sender<Msg>,
    pub ctx: Context,
}

impl Reporter {
    pub fn send(&self, m: Msg) {
        let _ = self.tx.send(m);
        self.ctx.request_repaint();
    }

    pub fn progress(&self, label: &str, done: u64, total: u64) {
        self.send(Msg::Progress {
            label: label.to_string(),
            done,
            total,
        });
    }

    pub fn status(&self, s: impl Into<String>) {
        self.send(Msg::Status(s.into()));
    }

    /// Строки лога идут пачками: перерисовка не чаще 10 раз в секунду.
    pub fn log(&self, s: impl Into<String>) {
        let _ = self.tx.send(Msg::Log(s.into()));
        self.ctx.request_repaint_after(Duration::from_millis(100));
    }
}
