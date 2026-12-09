use super::*;

pub(crate) fn format_cpu_tray_value(raw: Option<&str>) -> &str {
    let raw = raw.unwrap_or_default().trim();
    let value = strip_prefix_ignore_ascii_case(raw, "CPU ")
        .map(|value| value.trim())
        .unwrap_or(raw);
    if value.is_empty() || value == "—°C" {
        "—"
    } else {
        value
    }
}

pub(crate) fn parse_fan_rpm_values(fan_text: &str) -> Option<Vec<&str>> {
    let body = strip_prefix_ignore_ascii_case(fan_text, "Fan ")?;
    let body = strip_suffix_ignore_ascii_case(body, " RPM")?;
    let values: Vec<&str> = body
        .split('/')
        .map(str::trim)
        .filter(|value| !value.is_empty())
        .collect();
    if values.is_empty() || values.len() > 4 {
        return None;
    }
    for value in &values {
        if value.is_empty()
            || !value.bytes().all(|byte| byte.is_ascii_digit())
            || value
                .parse::<i32>()
                .ok()
                .is_none_or(|rpm| !(101..=99999).contains(&rpm))
        {
            return None;
        }
    }
    Some(values)
}

pub(crate) fn strip_prefix_ignore_ascii_case<'a>(value: &'a str, prefix: &str) -> Option<&'a str> {
    let head = value.get(..prefix.len())?;
    if head.eq_ignore_ascii_case(prefix) {
        Some(&value[prefix.len()..])
    } else {
        None
    }
}

pub(crate) fn strip_suffix_ignore_ascii_case<'a>(value: &'a str, suffix: &str) -> Option<&'a str> {
    if value.len() < suffix.len() {
        return None;
    }
    let split = value.len() - suffix.len();
    if value[split..].eq_ignore_ascii_case(suffix) {
        Some(&value[..split])
    } else {
        None
    }
}

/// Přenos C# `TryPromoteSelfIcon`. Výhradně volat po explicitním bezpečnostním rozhodnutí.
pub(crate) fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

pub(crate) fn wide_path(path: &Path) -> Vec<u16> {
    path.as_os_str()
        .encode_wide()
        .chain(std::iter::once(0))
        .collect()
}

pub(crate) fn log_last_os_error(message: &str) {
    let error = io::Error::last_os_error();
    log_error(message, &error);
}

pub(crate) fn log_error(message: &str, error: &dyn std::error::Error) {
    crate::logging::error("lianli", message, Some(error));
}

pub(crate) unsafe fn run_message_loop() -> io::Result<()> {
    // SAFETY: Loop běží na HWND owner vlákně a boxed core zůstává živý.
    unsafe {
        loop {
            let mut message = Msg::default();
            let status = GetMessageW(&mut message, 0, 0, 0);
            if status == 0 {
                return Ok(());
            }
            if status == -1 {
                return Err(io::Error::last_os_error());
            }
            let _ = TranslateMessage(&message);
            DispatchMessageW(&message);
        }
    }
}

pub(crate) unsafe fn dispose_tray_core(core: *mut TrayCore) {
    if core.is_null() {
        return;
    }
    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        // SAFETY: Ukazatel pochází z živého Box<TrayCore> a teardown běží jednou.
        (*core).dispose();
    }));
    if let Err(payload) = result {
        crate::logging::panic_report("lianli", "Fan tray cleanup panicked", &payload);
    }
    // SAFETY: WM_QUIT musí dostat owner vlákno; opakované zaslání je neškodné.
    unsafe {
        PostQuitMessage(0);
    }
}

pub(crate) unsafe extern "system" fn window_proc(
    hwnd: isize,
    message: u32,
    w_param: usize,
    l_param: isize,
) -> isize {
    if message == WM_TRAY_SHUTDOWN {
        let cleanup = catch_unwind(AssertUnwindSafe(|| unsafe {
            // SAFETY: userdata je živý core pointer, nebo NULL před/po teardownu.
            let core = GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *mut TrayCore;
            if !core.is_null() {
                (*core).hide_hover_popup();
            }
        }));
        if cleanup.is_err() {
            let _ = catch_unwind(AssertUnwindSafe(|| {
                crate::logging::error("lianli", "Fan tray hover shutdown failed", None);
            }));
        }
        // SAFETY: WM_QUIT se posílá z vlákna vlastnícího message loop.
        unsafe {
            PostQuitMessage(0);
        }
        return 0;
    }

    if WNDPROC_ACTIVE.with(|active| active.replace(true)) {
        defer_nested_tray_message(hwnd, message, w_param, l_param);
        // SAFETY: Nested callback nesmí vytvořit druhou mutable referenci na core.
        return unsafe { DefWindowProcW(hwnd, message, w_param, l_param) };
    }
    let _active_guard = WndProcActiveGuard;
    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        // SAFETY: userdata je živý core pointer, nebo NULL před/po teardownu.
        let core = GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *mut TrayCore;
        if core.is_null() {
            return DefWindowProcW(hwnd, message, w_param, l_param);
        }
        (*core).handle_window_message(message, w_param, l_param)
    }));

    process_deferred_tray_messages(hwnd);
    match result {
        Ok(result) => result,
        Err(payload) => {
            crate::logging::panic_report("lianli", "Fan tray window procedure panicked", &payload);
            0
        }
    }
}

pub(crate) unsafe extern "system" fn popup_window_proc(
    hwnd: isize,
    message: u32,
    w_param: usize,
    l_param: isize,
) -> isize {
    if WNDPROC_ACTIVE.with(|active| active.replace(true)) {
        // SAFETY: Nested callback nesmí vytvořit druhou mutable referenci na core.
        return unsafe { DefWindowProcW(hwnd, message, w_param, l_param) };
    }
    let _active_guard = WndProcActiveGuard;
    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        // SAFETY: userdata je živý core pointer, nebo NULL před/po teardownu.
        let core = GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *mut TrayCore;
        if core.is_null() {
            return DefWindowProcW(hwnd, message, w_param, l_param);
        }
        (*core).handle_popup_message(hwnd, message, w_param, l_param)
    }));
    match result {
        Ok(result) => result,
        Err(_) => {
            let recovery = catch_unwind(AssertUnwindSafe(|| unsafe {
                // SAFETY: userdata stále odkazuje na živý core během callbacku.
                let core = GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *mut TrayCore;
                if !core.is_null() {
                    (*core).record_hover_failure("Fan tray hover HWND callback failed", None);
                }
            }));
            if recovery.is_err() {
                let _ = catch_unwind(AssertUnwindSafe(|| {
                    crate::logging::error("lianli", "Fan tray hover recovery failed", None);
                }));
            }
            0
        }
    }
}
