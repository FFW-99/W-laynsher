//! Сведения об авторе и лицензии (показываются в «Настройки → О программе»).

pub const AUTHOR: &str = "FFW";
pub const LICENSE_NAME: &str = "CC BY-NC-SA 4.0";
pub const LICENSE_URL: &str = "https://creativecommons.org/licenses/by-nc-sa/4.0/";
/// Полный текст лицензии вшит в программу.
pub const LICENSE_TEXT: &str = include_str!("../../../LICENSE");

pub fn repo_url() -> Option<String> {
    if crate::update::REPO.is_empty() {
        None
    } else {
        Some(format!("https://github.com/{}", crate::update::REPO))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn license_text_is_cc_by_nc_sa() {
        assert!(LICENSE_TEXT.starts_with(
            "Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International"
        ));
        assert!(LICENSE_TEXT.contains("NonCommercial means not primarily intended"));
        assert!(!AUTHOR.trim().is_empty());
    }

    #[test]
    fn cargo_metadata_matches_license_and_author() {
        for manifest in [
            include_str!("../Cargo.toml"),
            include_str!("../../installer/Cargo.toml"),
        ] {
            assert!(manifest.contains("license = \"CC-BY-NC-SA-4.0\""));
            assert!(manifest.contains(&format!("authors = [\"{AUTHOR}\"]")));
        }
    }
}
