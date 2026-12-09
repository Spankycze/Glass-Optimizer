pub(super) unsafe fn third_party_text<'a>(ptr: *const u16, len: u32) -> Option<&'a [u16]> {
    if len > i32::MAX as u32 {
        return None;
    }
    if len == 0 {
        return Some(&[]);
    }
    if ptr.is_null() || !ptr.is_aligned() {
        return None;
    }
    Some(std::slice::from_raw_parts(ptr, len as usize))
}

pub(super) fn third_party_ascii(value: &[u16], expected: &[u8], ignore_case: bool) -> bool {
    value.len() == expected.len()
        && value.iter().zip(expected).all(|(&a, &b)| {
            a <= 0x7f
                && if ignore_case {
                    (a as u8).eq_ignore_ascii_case(&b)
                } else {
                    a as u8 == b
                }
        })
}

pub(super) fn third_party_blank(value: &[u16]) -> bool {
    value
        .iter()
        .all(|&c| char::from_u32(c as u32).is_some_and(crate::net_semantics::is_cs_whitespace))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_third_party_startup(
    app: *const u16,
    app_len: u32,
    name: *const u16,
    name_len: u32,
    executable: *const u16,
    executable_len: u32,
    source: *const u16,
    source_len: u32,
    run_path: *const u16,
    run_path_len: u32,
    enabled: u8,
    can_toggle: u8,
    current_user: u8,
    fully_qualified: u8,
) -> i32 {
    let (Some(app), Some(name), Some(executable), Some(source), Some(run_path)) = (
        third_party_text(app, app_len),
        third_party_text(name, name_len),
        third_party_text(executable, executable_len),
        third_party_text(source, source_len),
        third_party_text(run_path, run_path_len),
    ) else {
        return -1;
    };
    if enabled == 0
        || can_toggle == 0
        || current_user == 0
        || fully_qualified == 0
        || !third_party_ascii(source, b"Registry", true)
        || !third_party_ascii(
            run_path,
            br"Software\Microsoft\Windows\CurrentVersion\Run",
            true,
        )
        || third_party_blank(name)
        || third_party_blank(executable)
    {
        return 0;
    }
    // app is the canonical static key acquired by the existing C# index.
    const EXECUTABLES: &[(&[u8], &[u8])] = &[
        (b"discord", b"discord.exe"),
        (b"teams", b"ms-teams.exe"),
        (b"teams", b"Teams.exe"),
        (b"spotify", b"Spotify.exe"),
        (b"slack", b"slack.exe"),
        (b"zoom", b"Zoom.exe"),
        (b"zoom", b"ZoomWorkplace.exe"),
    ];
    let recognized = EXECUTABLES.iter().any(|(key, exe)| {
        third_party_ascii(app, key, false) && third_party_ascii(executable, exe, true)
    });
    if !recognized {
        return 0;
    }
    let unsafe_name = [
        b"updater".as_slice(),
        b"update service",
        b"anti-cheat",
        b"anticheat",
        b"security",
        b"defender",
        b"gearlink",
        b"armoury",
        b"firmware",
    ]
    .iter()
    .any(|label| {
        name.windows(label.len())
            .any(|part| third_party_ascii(part, label, true))
    });
    i32::from(!unsafe_name)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_third_party_touch(
    untrusted: u8,
    features_present: u8,
    app: *const u16,
    app_len: u32,
) -> i32 {
    let Some(app) = third_party_text(app, app_len) else {
        return -1;
    };
    // UserFeatureProfile.Keeps remains the managed profile boundary.
    i32::from(untrusted == 0 && features_present != 0 && !third_party_blank(app))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_third_party_keep_hold(
    kind: *const u16,
    kind_len: u32,
    enabled: u8,
    services_enabled: u8,
    tasks_enabled: u8,
    applied: i64,
    applied_kind: u8,
    now: i64,
) -> i32 {
    let Some(kind) = third_party_text(kind, kind_len) else {
        return -1;
    };
    // All three kind comparisons are case-sensitive. Only applied.Kind is
    // checked in the original; DateTime subtraction/equality ignore Kind.
    i32::from(
        enabled != 0
            && (!third_party_ascii(kind, b"service", false) || services_enabled != 0)
            && (!third_party_ascii(kind, b"task", false) || tasks_enabled != 0)
            && applied_kind == 1
            && applied > 0
            && applied <= now
            && (third_party_ascii(kind, b"startup", false)
                || now as i128 - (applied as i128) < 216_000_000_000),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_continuous(
    previous: i64,
    previous_kind: u8,
    now: i64,
) -> i32 {
    i32::from(
        previous_kind == 1 && previous <= now && now as i128 - previous as i128 <= 3_000_000_000,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_recovery_due(
    owned_count: i32,
    previous: i64,
    previous_kind: u8,
    now: i64,
) -> i32 {
    i32::from(
        owned_count > 0
            && (previous == 0
                || previous_kind != 1
                || previous > now
                || now as i128 - previous as i128 >= 100_000_000),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_accumulate(enabled: u8, trusted: u8) -> i32 {
    i32::from(enabled != 0 && trusted != 0)
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_observe_reference(
    enabled: u8,
    services: u8,
    trusted: u8,
) -> i32 {
    i32::from(enabled != 0 && services != 0 && trusted != 0)
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_throttle_disabled(
    enabled: u8,
    owned_count: i32,
    reference_count: i32,
    previous: i64,
    previous_kind: u8,
    now: i64,
) -> i32 {
    i32::from(
        enabled == 0
            && owned_count == 0
            && reference_count == 0
            && previous_kind == 1
            && now >= previous
            && now as i128 - (previous as i128) < 300_000_000,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_needs_startup(
    can_introduce: u8,
    owns_startup: u8,
    trusted: u8,
) -> i32 {
    i32::from(owns_startup != 0 || (can_introduce != 0 && trusted != 0))
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_skip_unowned(
    enabled: u8,
    can_introduce: u8,
    trusted: u8,
    owned_count: i32,
    reference_count: i32,
) -> i32 {
    i32::from(
        enabled != 0
            && owned_count == 0
            && reference_count == 0
            && (can_introduce == 0 || trusted == 0),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_third_party_restore_service(
    originally_running: u8,
    live_status: i32,
    live_mode: i32,
    recorded_mode_present: u8,
    recorded_mode: i32,
) -> i32 {
    i32::from(
        originally_running != 0
            && live_status == 1 // ServiceControllerStatus.Stopped
            && matches!(live_mode, 2 | 3)
            && (recorded_mode_present == 0 || recorded_mode == live_mode),
    )
}
