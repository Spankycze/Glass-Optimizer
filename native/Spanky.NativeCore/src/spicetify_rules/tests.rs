use super::part1::*;

use super::*;

fn to_utf16z(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

#[test]
fn github_commit_validation_matches_strict_40_hex() {
    let valid_lower = to_utf16z("0123456789abcdef0123456789abcdef01234567");
    let valid_upper = to_utf16z("0123456789ABCDEF0123456789ABCDEF01234567");
    let short = to_utf16z("0123456789abcdef");
    let long = to_utf16z("0123456789abcdef0123456789abcdef012345678");
    let non_hex = to_utf16z("0123456789abcdef0123456789abcdef0123456g");
    let empty = to_utf16z("");

    assert_eq!(
        spanky_spicetify_is_valid_github_commit(valid_lower.as_ptr()),
        1
    );
    assert_eq!(
        spanky_spicetify_is_valid_github_commit(valid_upper.as_ptr()),
        1
    );
    assert_eq!(spanky_spicetify_is_valid_github_commit(short.as_ptr()), 0);
    assert_eq!(spanky_spicetify_is_valid_github_commit(long.as_ptr()), 0);
    assert_eq!(spanky_spicetify_is_valid_github_commit(non_hex.as_ptr()), 0);
    assert_eq!(spanky_spicetify_is_valid_github_commit(empty.as_ptr()), 0);
    assert_eq!(spanky_spicetify_is_valid_github_commit(std::ptr::null()), 0);
}

#[test]
fn marketplace_installer_validation_enforces_bounds_and_no_nul() {
    let too_small = [b'a'; 63];
    let exact_min = [b'a'; 64];
    let exact_max = vec![b'a'; 524_288];
    let too_large = vec![b'a'; 524_289];
    let mut with_nul = [b'a'; 128];
    with_nul[64] = 0;

    assert_eq!(
        spanky_spicetify_is_valid_marketplace_installer(too_small.as_ptr(), too_small.len()),
        0
    );
    assert_eq!(
        spanky_spicetify_is_valid_marketplace_installer(exact_min.as_ptr(), exact_min.len()),
        1
    );
    assert_eq!(
        spanky_spicetify_is_valid_marketplace_installer(exact_max.as_ptr(), exact_max.len()),
        1
    );
    assert_eq!(
        spanky_spicetify_is_valid_marketplace_installer(too_large.as_ptr(), too_large.len()),
        0
    );
    assert_eq!(
        spanky_spicetify_is_valid_marketplace_installer(with_nul.as_ptr(), with_nul.len()),
        0
    );
    assert_eq!(
        spanky_spicetify_is_valid_marketplace_installer(std::ptr::null(), 0),
        0
    );
    assert_eq!(
        spanky_spicetify_is_valid_marketplace_installer(std::ptr::null(), 100),
        -1
    );
}

#[test]
fn marketplace_classification_covers_all_statuses_and_pipe_tokens() {
    let ok_apps = to_utf16z("lyrics-plus | Marketplace | stats");
    let other_apps = to_utf16z("lyrics-plus|stats");
    let blank_apps = to_utf16z("   ");

    assert_eq!(
        spanky_spicetify_classify_marketplace(0, 1, 1, 1, ok_apps.as_ptr()),
        MARKETPLACE_ERR_CLI_MISSING
    );
    assert_eq!(
        spanky_spicetify_classify_marketplace(1, 0, 1, 1, ok_apps.as_ptr()),
        MARKETPLACE_ERR_DIR_MISSING
    );
    assert_eq!(
        spanky_spicetify_classify_marketplace(1, 1, 0, 1, ok_apps.as_ptr()),
        MARKETPLACE_ERR_MANIFEST_MISSING
    );
    assert_eq!(
        spanky_spicetify_classify_marketplace(1, 1, 1, 0, ok_apps.as_ptr()),
        MARKETPLACE_ERR_INDEX_MISSING
    );
    assert_eq!(
        spanky_spicetify_classify_marketplace(1, 1, 1, 1, std::ptr::null()),
        MARKETPLACE_ERR_CUSTOM_APPS_MISSING
    );
    assert_eq!(
        spanky_spicetify_classify_marketplace(1, 1, 1, 1, blank_apps.as_ptr()),
        MARKETPLACE_ERR_CUSTOM_APPS_MISSING
    );
    assert_eq!(
        spanky_spicetify_classify_marketplace(1, 1, 1, 1, other_apps.as_ptr()),
        MARKETPLACE_ERR_CUSTOM_APPS_NO_MARKETPLACE
    );
    assert_eq!(
        spanky_spicetify_classify_marketplace(1, 1, 1, 1, ok_apps.as_ptr()),
        MARKETPLACE_READY
    );
    assert_eq!(
        spanky_spicetify_classify_marketplace(2, 1, 1, 1, ok_apps.as_ptr()),
        -1
    );
}

#[test]
fn color_schemes_parser_deduplicates_case_insensitively_and_strips_bom() {
    let ini = "\u{feff}; comment\r\n[  Dark  ]\r\ntext = FFFFFF\r\n[dark]\n[Light]\r[]\n[   ]\n[Ocean Blue]\n[not-closed\n";
    let parsed = parse_color_schemes(ini.as_bytes()).expect("valid utf8");
    assert_eq!(parsed, "Dark\nLight\nOcean Blue");

    let mut buf = vec![0u8; 4];
    let need = spanky_spicetify_parse_color_schemes_utf8(
        ini.as_bytes().as_ptr(),
        ini.len(),
        buf.as_mut_ptr(),
        buf.len(),
    );
    assert!(need < -1);
    let mut exact = vec![0u8; (-need) as usize];
    let written = spanky_spicetify_parse_color_schemes_utf8(
        ini.as_bytes().as_ptr(),
        ini.len(),
        exact.as_mut_ptr(),
        exact.len(),
    );
    assert_eq!(written as usize, parsed.len());
    assert_eq!(&exact[..written as usize], parsed.as_bytes());
    assert_eq!(exact[written as usize], 0);
}

#[test]
fn color_schemes_parser_rejects_invalid_utf8_and_handles_empty() {
    let invalid = [b'[', 0xFF, b']'];
    assert_eq!(
        spanky_spicetify_parse_color_schemes_utf8(
            invalid.as_ptr(),
            invalid.len(),
            std::ptr::null_mut(),
            0
        ),
        -1
    );

    let mut buf = vec![0u8; 16];
    let written = spanky_spicetify_parse_color_schemes_utf8(
        std::ptr::null(),
        0,
        buf.as_mut_ptr(),
        buf.len(),
    );
    assert_eq!(written, 0);
    assert_eq!(buf[0], 0);
}

#[test]
fn theme_args_and_wrapper_escape_quotes_properly() {
    let theme = to_utf16z("Sleek \"Pro\"");
    let scheme = to_utf16z("Nord");
    let blank = to_utf16z("   ");

    let mut buf = vec![0u8; 256];
    let n1 = spanky_spicetify_build_theme_config_args_utf8(
        theme.as_ptr(),
        scheme.as_ptr(),
        buf.as_mut_ptr(),
        buf.len(),
    );
    assert!(n1 > 0);
    assert_eq!(
        std::str::from_utf8(&buf[..n1 as usize]).ok(),
        Some("config current_theme \"Sleek \\\"Pro\\\"\" color_scheme \"Nord\"")
    );

    let n2 = spanky_spicetify_build_theme_config_args_utf8(
        theme.as_ptr(),
        blank.as_ptr(),
        buf.as_mut_ptr(),
        buf.len(),
    );
    assert!(n2 > 0);
    assert_eq!(
        std::str::from_utf8(&buf[..n2 as usize]).ok(),
        Some("config current_theme \"Sleek \\\"Pro\\\"\"")
    );

    let dir = to_utf16z(r"C:\Users\O'Connor\spicetify");
    let src = to_utf16z(r"C:\Temp\O'Connor\marketplace-install.ps1");
    let n3 = spanky_spicetify_build_marketplace_wrapper_utf8(
        dir.as_ptr(),
        src.as_ptr(),
        buf.as_mut_ptr(),
        buf.len(),
    );
    assert!(n3 > 0);
    assert_eq!(
        std::str::from_utf8(&buf[..n3 as usize]).ok(),
        Some("$ErrorActionPreference='Stop'; $env:Path='C:\\Users\\O''Connor\\spicetify;'+$env:Path; & 'C:\\Temp\\O''Connor\\marketplace-install.ps1'")
    );
}
