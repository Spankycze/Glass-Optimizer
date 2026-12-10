use super::*;

fn terminated(text: &str) -> Vec<u16> {
    let mut units: Vec<u16> = text.encode_utf16().collect();
    units.push(0);
    units
}

fn resolve(
    status: (u8, i64, u8),
    game_active: u8,
    workload: &str,
    foreground: &str,
    real_idle: u8,
    load_percent: f64,
    now_ticks: i64,
) -> (i32, i32) {
    let (status_present, updated_ticks, updated_kind) = status;
    let workload_units = terminated(workload);
    let foreground_units = terminated(foreground);
    let mut out = -1i32;
    let rc = unsafe {
        spanky_ai_workload_resolve(
            status_present,
            updated_ticks,
            updated_kind,
            game_active,
            workload_units.as_ptr(),
            real_idle,
            42,
            7,
            foreground_units.as_ptr(),
            50.0,
            now_ticks - 10,
            KIND_UTC,
            real_idle,
            load_percent,
            now_ticks,
            KIND_UTC,
            &mut out,
        )
    };
    (rc, out)
}

#[test]
fn workload_resolve_uses_game_and_parsed_enum_before_foreground() {
    let now = 639_000_000_000_000_000;
    assert_eq!(
        resolve((1, now - 10, KIND_UTC), 1, "Unknown", "game.exe", 0, 40.0, now),
        (0, 4)
    );
    assert_eq!(
        resolve((1, now - 10, KIND_UTC), 0, "Game", "game.exe", 0, 40.0, now),
        (0, 4)
    );
    assert_eq!(
        resolve((1, now - 10, KIND_UTC), 0, "Interactive", "game.exe", 0, 40.0, now),
        (0, 3)
    );
    assert_eq!(
        resolve((1, now - 10, KIND_UTC), 0, "Unknown", "game.exe", 0, 40.0, now),
        (0, 3)
    );
}

#[test]
fn workload_resolve_falls_back_to_idle_or_unknown() {
    let now = 639_000_000_000_000_000;
    assert_eq!(
        resolve((1, now - 10, KIND_UTC), 0, "", "game.exe", 1, 1.0, now),
        (0, 1)
    );
    assert_eq!(
        resolve((1, now - 10, KIND_UTC), 0, "", "game.exe", 0, 1.0, now),
        (0, 3)
    );
    assert_eq!(
        resolve((0, now - 10, KIND_UTC), 0, "", "game.exe", 1, 1.0, now),
        (0, 1)
    );
    assert_eq!(
        resolve((1, now - 30 * TPS, KIND_UTC), 1, "", "game.exe", 0, 40.0, now),
        (0, 0)
    );
    assert_eq!(
        resolve((1, now - 10, 0), 1, "", "game.exe", 0, 40.0, now),
        (0, 0)
    );
}

#[test]
fn workload_resolve_needs_a_credible_foreground_candidate() {
    let now = 639_000_000_000_000_000;
    assert_eq!(
        resolve((1, now - 10, KIND_UTC), 0, "Unknown", "   ", 0, 40.0, now),
        (0, 0)
    );
    assert_eq!(
        resolve((1, now - 10, KIND_UTC), 0, "Unknown", "", 0, 40.0, now),
        (0, 0)
    );
    assert_eq!(
        resolve((1, now - 10, KIND_UTC), 0, "Unknown", "   ", 1, 40.0, now),
        (0, 0)
    );
    let null = unsafe {
        spanky_ai_workload_resolve(
            1,
            now - 10,
            KIND_UTC,
            0,
            std::ptr::null(),
            0,
            42,
            7,
            std::ptr::null(),
            50.0,
            now - 10,
            KIND_UTC,
            0,
            40.0,
            now,
            KIND_UTC,
            std::ptr::null_mut(),
        )
    };
    assert_eq!(null, -1);
}
