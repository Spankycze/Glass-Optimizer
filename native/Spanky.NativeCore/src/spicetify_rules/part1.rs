use super::*;

pub(super) fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

pub(super) fn is_ascii_hex_unit(unit: u16) -> bool {
    matches!(unit, 0x30..=0x39 | 0x41..=0x46 | 0x61..=0x66)
}

pub(super) fn is_valid_github_commit_units(units: &[u16]) -> bool {
    units.len() == 40 && units.iter().all(|&u| is_ascii_hex_unit(u))
}

pub(super) fn is_valid_marketplace_installer_bytes(script: &[u8]) -> bool {
    (MIN_INSTALLER_BYTES..=MAX_INSTALLER_BYTES).contains(&script.len()) && !script.contains(&0)
}

pub(super) fn has_pipe_token(raw: &str, expected: &str) -> bool {
    raw.split('|')
        .map(str::trim)
        .filter(|part| !part.is_empty())
        .any(|part| part.eq_ignore_ascii_case(expected))
}

pub(super) fn classify_marketplace(
    spicetify_installed: bool,
    dir_exists: bool,
    manifest_exists: bool,
    index_exists: bool,
    custom_apps_raw: &str,
) -> i32 {
    if !spicetify_installed {
        return MARKETPLACE_ERR_CLI_MISSING;
    }
    if !dir_exists {
        return MARKETPLACE_ERR_DIR_MISSING;
    }
    if !manifest_exists {
        return MARKETPLACE_ERR_MANIFEST_MISSING;
    }
    if !index_exists {
        return MARKETPLACE_ERR_INDEX_MISSING;
    }
    if custom_apps_raw.trim().is_empty() {
        return MARKETPLACE_ERR_CUSTOM_APPS_MISSING;
    }
    if !has_pipe_token(custom_apps_raw, "marketplace") {
        return MARKETPLACE_ERR_CUSTOM_APPS_NO_MARKETPLACE;
    }
    MARKETPLACE_READY
}

/// Splits text on `\r\n`, `\n`, or `\r` to match .NET `File.ReadLines` / `StreamReader.ReadLine`.
pub(super) fn split_dotnet_lines(text: &str) -> Vec<&str> {
    let mut lines = Vec::new();
    let bytes = text.as_bytes();
    let mut start = 0usize;
    let mut i = 0usize;
    while i < bytes.len() {
        match bytes[i] {
            b'\r' => {
                lines.push(&text[start..i]);
                if i + 1 < bytes.len() && bytes[i + 1] == b'\n' {
                    i += 2;
                } else {
                    i += 1;
                }
                start = i;
            }
            b'\n' => {
                lines.push(&text[start..i]);
                i += 1;
                start = i;
            }
            _ => i += 1,
        }
    }
    if start < text.len() {
        lines.push(&text[start..]);
    }
    lines
}

pub(super) fn parse_color_schemes(ini_bytes: &[u8]) -> Option<String> {
    if ini_bytes.len() > MAX_COLOR_INI_BYTES {
        return None;
    }
    let text = std::str::from_utf8(ini_bytes).ok()?;
    let text = text.strip_prefix('\u{feff}').unwrap_or(text);
    let mut seen: HashSet<String> = HashSet::new();
    let mut out = String::new();

    for line in split_dotnet_lines(text) {
        let trimmed = line.trim();
        if trimmed.len() > 2 && trimmed.starts_with('[') && trimmed.ends_with(']') {
            let inner = trimmed[1..trimmed.len() - 1].trim();
            if inner.is_empty() {
                continue;
            }
            let key = inner.to_uppercase();
            if seen.insert(key) {
                if !out.is_empty() {
                    out.push('\n');
                }
                out.push_str(inner);
            }
        }
    }

    Some(out)
}

pub(super) fn quote_cli_arg(value: &str) -> String {
    let mut out = String::with_capacity(value.len() + 2);
    out.push('"');
    for ch in value.chars() {
        if ch == '"' {
            out.push_str("\\\"");
        } else {
            out.push(ch);
        }
    }
    out.push('"');
    out
}

pub(super) fn build_theme_config_args(theme: &str, scheme: &str) -> String {
    let mut args = String::with_capacity(32 + theme.len() + scheme.len());
    args.push_str("config current_theme ");
    args.push_str(&quote_cli_arg(theme));
    if !scheme.trim().is_empty() {
        args.push_str(" color_scheme ");
        args.push_str(&quote_cli_arg(scheme));
    }
    args
}

pub(super) fn escape_ps_single_quoted(value: &str) -> String {
    value.replace('\'', "''")
}

pub(super) fn build_marketplace_wrapper(exe_dir: &str, source_path: &str) -> String {
    let escaped_dir = escape_ps_single_quoted(exe_dir);
    let escaped_source = escape_ps_single_quoted(source_path);
    format!(
        "$ErrorActionPreference='Stop'; $env:Path='{escaped_dir};'+$env:Path; & '{escaped_source}'"
    )
}

#[no_mangle]
pub extern "C" fn spanky_spicetify_is_valid_github_commit(sha: *const u16) -> i32 {
    catch_unwind(|| {
        if sha.is_null() {
            return 0;
        }
        // SAFETY: caller provides a NUL-terminated UTF-16 string or null.
        match unsafe { read_bounded_utf16_units(sha, MAX_SHA_UNITS) } {
            Some(units) => i32::from(is_valid_github_commit_units(&units)),
            None => -1,
        }
    })
    .unwrap_or(-1)
}
