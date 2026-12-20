// Windows: вшить в exe сведения о программе и манифест. Без них антивирусы относятся к файлу подозрительнее.
fn main() {
    if std::env::var("CARGO_CFG_TARGET_OS").as_deref() == Ok("windows") {
        let mut res = winresource::WindowsResource::new();
        res.set("ProductName", "w-Launcher")
            .set("FileDescription", "w-Launcher: лаунчер Minecraft")
            .set("CompanyName", "FFW")
            .set("LegalCopyright", "Copyright (c) 2026 FFW")
            .set("OriginalFilename", "w-launcher.exe")
            .set_manifest(MANIFEST);
        if let Err(e) = res.compile() {
            // Не ломаем сборку, если нет инструмента ресурсов: программа будет работать и без них.
            println!("cargo:warning=не удалось вшить сведения о программе: {e}");
        }
    }
}

const MANIFEST: &str = r#"<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0">
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v3">
    <security>
      <requestedPrivileges>
        <requestedExecutionLevel level="asInvoker" uiAccess="false"/>
      </requestedPrivileges>
    </security>
  </trustInfo>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1">
    <application>
      <supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"/>
    </application>
  </compatibility>
</assembly>
"#;
