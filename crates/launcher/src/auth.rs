use anyhow::{Context, Result, bail};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::time::Duration;

use crate::model::now_secs;
use crate::net;
use crate::tasks::{Msg, Reporter};

const DEVICE_URL: &str = "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode";
const TOKEN_URL: &str = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";
const SCOPE: &str = "XboxLive.signin offline_access";

pub const NO_CLIENT_ID: &str = "Для входа нужен Client ID приложения Azure.\n\
1) portal.azure.com → Microsoft Entra ID → Регистрация приложений → Новая регистрация.\n\
2) Типы учётных записей: «Личные учётные записи Майкрософт».\n\
3) Аутентификация → «Разрешить общедоступные потоки клиента» = Да.\n\
4) Скопируйте «Идентификатор приложения (клиент)» в Настройки → Client ID.\n\
5) Mojang одобряет приложения вручную: форма aka.ms/mce-reviewappid (пока не одобрят, вход вернёт ошибку доступа).";

#[derive(Serialize, Deserialize, Clone, Debug)]
pub struct Account {
    pub name: String,
    /// UUID профиля без дефисов.
    pub uuid: String,
    pub access_token: String,
    pub expires_at: u64,
    pub refresh_token: String,
}

impl Account {
    pub fn needs_refresh(&self) -> bool {
        now_secs() + 120 >= self.expires_at
    }
}

#[derive(Deserialize)]
struct DeviceCode {
    device_code: String,
    user_code: String,
    verification_uri: String,
    expires_in: u64,
    interval: Option<u64>,
}

#[derive(Deserialize)]
struct MsToken {
    access_token: Option<String>,
    refresh_token: Option<String>,
    error: Option<String>,
    error_description: Option<String>,
}

fn post_form<T: serde::de::DeserializeOwned>(url: &str, form: &[(&str, &str)]) -> Result<T> {
    // Ошибки OAuth приходят с кодом 400 и JSON-телом, поэтому статус не проверяем.
    net::client()
        .post(url)
        .form(form)
        .send()
        .with_context(|| format!("запрос {url}"))?
        .json::<T>()
        .with_context(|| format!("разбор ответа {url}"))
}

fn post_json(url: &str, body: &Value) -> Result<Value> {
    let resp = net::client()
        .post(url)
        .header("Accept", "application/json")
        .json(body)
        .send()
        .with_context(|| format!("запрос {url}"))?;
    let status = resp.status();
    let text = resp.text().unwrap_or_default();
    if !status.is_success() {
        if let Ok(v) = serde_json::from_str::<Value>(&text)
            && let Some(x) = v.get("XErr").and_then(|x| x.as_u64())
        {
            bail!("{}", xsts_error(x));
        }
        if status.as_u16() == 403 && url.contains("minecraftservices") {
            bail!(
                "Mojang отклонил приложение (403). Приложение Azure должно быть одобрено \
                 через форму aka.ms/mce-reviewappid — после одобрения вход заработает."
            );
        }
        bail!("{url}: код {status}: {}", text.chars().take(300).collect::<String>());
    }
    serde_json::from_str(&text).with_context(|| format!("разбор ответа {url}"))
}

fn xsts_error(code: u64) -> String {
    match code {
        2148916233 => "У этой учётной записи Microsoft нет профиля Xbox. Создайте его на xbox.com.".into(),
        2148916235 => "Xbox Live недоступен в вашей стране.".into(),
        2148916236 | 2148916237 => "Для аккаунта нужна проверка возраста на xbox.com.".into(),
        2148916238 => "Детский аккаунт: добавьте его в семейную группу Microsoft.".into(),
        c => format!("Ошибка Xbox Live (XErr {c})."),
    }
}

/// Цепочка Xbox Live → XSTS → токен Minecraft. Возвращает (токен, срок в секундах).
fn minecraft_token(ms_access: &str) -> Result<(String, u64)> {
    let xbl = post_json(
        "https://user.auth.xboxlive.com/user/authenticate",
        &json!({
            "Properties": {
                "AuthMethod": "RPS",
                "SiteName": "user.auth.xboxlive.com",
                "RpsTicket": format!("d={ms_access}")
            },
            "RelyingParty": "http://auth.xboxlive.com",
            "TokenType": "JWT"
        }),
    )?;
    let xbl_token = xbl["Token"].as_str().context("Xbox Live не вернул токен")?;
    let uhs = xbl["DisplayClaims"]["xui"][0]["uhs"]
        .as_str()
        .context("Xbox Live не вернул uhs")?;

    let xsts = post_json(
        "https://xsts.auth.xboxlive.com/xsts/authorize",
        &json!({
            "Properties": {"SandboxId": "RETAIL", "UserTokens": [xbl_token]},
            "RelyingParty": "rp://api.minecraftservices.com/",
            "TokenType": "JWT"
        }),
    )?;
    let xsts_token = xsts["Token"].as_str().context("XSTS не вернул токен")?;

    let mc = post_json(
        "https://api.minecraftservices.com/authentication/login_with_xbox",
        &json!({"identityToken": format!("XBL3.0 x={uhs};{xsts_token}")}),
    )?;
    let token = mc["access_token"]
        .as_str()
        .context("Minecraft не вернул токен")?
        .to_string();
    let ttl = mc["expires_in"].as_u64().unwrap_or(86_400);
    Ok((token, ttl))
}

fn fetch_profile(mc_token: &str) -> Result<(String, String)> {
    let resp = net::client()
        .get("https://api.minecraftservices.com/minecraft/profile")
        .bearer_auth(mc_token)
        .send()
        .context("запрос профиля Minecraft")?;
    if resp.status().as_u16() == 404 {
        bail!("На этом аккаунте Microsoft нет купленной Minecraft Java Edition.");
    }
    let v: Value = resp
        .error_for_status()
        .context("ответ профиля Minecraft")?
        .json()?;
    let id = v["id"].as_str().context("в профиле нет id")?.to_string();
    let name = v["name"].as_str().context("в профиле нет имени")?.to_string();
    Ok((id, name))
}

fn finish(ms_access: &str, refresh: String) -> Result<Account> {
    let (token, ttl) = minecraft_token(ms_access)?;
    let (uuid, name) = fetch_profile(&token)?;
    Ok(Account {
        name,
        uuid,
        access_token: token,
        expires_at: now_secs() + ttl,
        refresh_token: refresh,
    })
}

/// Вход по коду устройства: пользователь вводит код на странице Microsoft.
pub fn login_device(client_id: &str, rep: &Reporter) -> Result<Account> {
    let cid = client_id.trim();
    if cid.is_empty() {
        bail!("{NO_CLIENT_ID}");
    }
    let dc: DeviceCode = post_form(DEVICE_URL, &[("client_id", cid), ("scope", SCOPE)])?;
    rep.send(Msg::AuthCode {
        user_code: dc.user_code.clone(),
        url: dc.verification_uri.clone(),
    });

    let deadline = now_secs() + dc.expires_in;
    let mut interval = dc.interval.unwrap_or(5).max(1);
    loop {
        if now_secs() > deadline {
            bail!("время ожидания входа истекло, попробуйте ещё раз");
        }
        std::thread::sleep(Duration::from_secs(interval));
        let r: MsToken = post_form(
            TOKEN_URL,
            &[
                ("grant_type", "urn:ietf:params:oauth:grant-type:device_code"),
                ("client_id", cid),
                ("device_code", &dc.device_code),
            ],
        )?;
        match r.error.as_deref() {
            Some("authorization_pending") => continue,
            Some("slow_down") => {
                interval += 5;
                continue;
            }
            Some(e) => bail!("{e}: {}", r.error_description.unwrap_or_default()),
            None => {}
        }
        let access = r.access_token.context("Microsoft не вернул access_token")?;
        let refresh = r.refresh_token.context("Microsoft не вернул refresh_token")?;
        return finish(&access, refresh);
    }
}

/// Обновление токена без участия пользователя.
pub fn refresh(client_id: &str, acc: &Account) -> Result<Account> {
    let cid = client_id.trim();
    if cid.is_empty() {
        bail!("{NO_CLIENT_ID}");
    }
    let r: MsToken = post_form(
        TOKEN_URL,
        &[
            ("grant_type", "refresh_token"),
            ("client_id", cid),
            ("refresh_token", &acc.refresh_token),
            ("scope", SCOPE),
        ],
    )?;
    if let Some(e) = r.error {
        bail!(
            "не удалось обновить вход ({e}). Выйдите и войдите в аккаунт заново."
        );
    }
    let access = r.access_token.context("Microsoft не вернул access_token")?;
    let refresh = r.refresh_token.unwrap_or_else(|| acc.refresh_token.clone());
    finish(&access, refresh)
}
