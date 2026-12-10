use super::*;
use super::part1::*;

#[no_mangle]
pub extern "C" fn spanky_spicetify_is_valid_marketplace_installer(
    script: *const u8,
    script_len: usize,
) -> i32 {
    catch_unwind(|| {
        if script_len == 0 {
            return 0;
        }
        if script.is_null() {
            return -1;
        }
        if !(MIN_INSTALLER_BYTES..=MAX_INSTALLER_BYTES).contains(&script_len) {
            return 0;
        }
        // SAFETY: `script` is non-null and caller guarantees `script_len` readable bytes.
        let bytes = unsafe { std::slice::from_raw_parts(script, script_len) };
        i32::from(is_valid_marketplace_installer_bytes(bytes))
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_spicetify_classify_marketplace(
    spicetify_installed: u8,
    dir_exists: u8,
    manifest_exists: u8,
    index_exists: u8,
    custom_apps_raw: *const u16,
) -> i32 {
    catch_unwind(|| {
        let Some(installed) = flag(spicetify_installed) else {
            return -1;
        };
        let Some(dir) = flag(dir_exists) else {
            return -1;
        };
        let Some(manifest) = flag(manifest_exists) else {
            return -1;
        };
        let Some(index) = flag(index_exists) else {
            return -1;
        };
        // SAFETY: caller provides null or a NUL-terminated UTF-16 string.
        let Some(custom_apps) =
            (unsafe { bounded_utf16_or_empty(custom_apps_raw, MAX_CONFIG_VALUE_UNITS) })
        else {
            return -1;
        };
        classify_marketplace(installed, dir, manifest, index, &custom_apps)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_spicetify_parse_color_schemes_utf8(
    ini_utf8: *const u8,
    ini_len: usize,
    out_buf: *mut u8,
    out_cap: usize,
) -> isize {
    catch_unwind(|| {
        if ini_len > MAX_COLOR_INI_BYTES {
            return -1;
        }
        let bytes = if ini_len == 0 {
            &[]
        } else {
            if ini_utf8.is_null() {
                return -1;
            }
            // SAFETY: `ini_utf8` is non-null and valid for `ini_len` readable bytes.
            unsafe { std::slice::from_raw_parts(ini_utf8, ini_len) }
        };
        let Some(parsed) = parse_color_schemes(bytes) else {
            return -1;
        };
        // SAFETY: `write_utf8_buffer` validates `out_buf` and `out_cap` before writing.
        unsafe { write_utf8_buffer(&parsed, out_buf, out_cap) }
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_spicetify_build_theme_config_args_utf8(
    theme: *const u16,
    scheme: *const u16,
    out_buf: *mut u8,
    out_cap: usize,
) -> isize {
    catch_unwind(|| {
        if theme.is_null() {
            return -1;
        }
        // SAFETY: caller provides valid NUL-terminated UTF-16 strings (or null for `scheme`).
        let Some(theme_units) = (unsafe { read_bounded_utf16_units(theme, MAX_ARG_UNITS) }) else {
            return -1;
        };
        let Some(scheme_str) = (unsafe { bounded_utf16_or_empty(scheme, MAX_ARG_UNITS) }) else {
            return -1;
        };
        let theme_str = String::from_utf16_lossy(&theme_units);
        let args = build_theme_config_args(&theme_str, &scheme_str);
        // SAFETY: `write_utf8_buffer` validates `out_buf` and `out_cap` before writing.
        unsafe { write_utf8_buffer(&args, out_buf, out_cap) }
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_spicetify_build_marketplace_wrapper_utf8(
    exe_dir: *const u16,
    source_path: *const u16,
    out_buf: *mut u8,
    out_cap: usize,
) -> isize {
    catch_unwind(|| {
        if source_path.is_null() {
            return -1;
        }
        // SAFETY: caller provides valid NUL-terminated UTF-16 strings (or null for `exe_dir`).
        let Some(dir_str) = (unsafe { bounded_utf16_or_empty(exe_dir, MAX_PATH_UNITS) }) else {
            return -1;
        };
        let Some(source_units) = (unsafe { read_bounded_utf16_units(source_path, MAX_PATH_UNITS) })
        else {
            return -1;
        };
        let source_str = String::from_utf16_lossy(&source_units);
        let wrapper = build_marketplace_wrapper(&dir_str, &source_str);
        // SAFETY: `write_utf8_buffer` validates `out_buf` and `out_cap` before writing.
        unsafe { write_utf8_buffer(&wrapper, out_buf, out_cap) }
    })
    .unwrap_or(-1)
}
