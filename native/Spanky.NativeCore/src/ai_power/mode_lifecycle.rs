#[no_mangle]
pub extern "C" fn spanky_ai_power_mode_values(mode: i32) -> i32 {
    match mode {
        // Klid: EPP 26 (ne 30) a boost 4 (ne 3). Režim se přepíná až po ticku,
        // takže první sekundu po návratu uživatele stále platí klidová hodnota;
        // agresivnější režim zesíleného výkonu přitom v pravém klidu nic
        // ne stojí, protože boost se žádá jen při zátěži.
        1 => 26 | (4 << 8),
        3 => 12 | (4 << 8),
        _ => 20 | (4 << 8),
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_ownership_original(
    managed: u8,
    applied: i32,
    original: i32,
    current: i32,
    autonomous_epp: u8,
) -> i32 {
    if managed != 0 && (current == applied || autonomous_epp == 0) {
        original
    } else {
        current
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_observed_mode_commit(
    changed: u8,
    confirmed: u8,
    same_plan: u8,
) -> i32 {
    i32::from(changed == 0 || (confirmed != 0 && same_plan != 0))
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_mutation_due(
    epp_known: u8,
    current_epp: i32,
    desired_epp: i32,
    epp_enabled: u8,
    boost_known: u8,
    current_boost: i32,
    desired_boost: i32,
    boost_suppressed: u8,
) -> i32 {
    i32::from(
        (epp_known != 0 && epp_enabled != 0 && current_epp != desired_epp)
            || (boost_known != 0 && boost_suppressed == 0 && current_boost != desired_boost),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_refresh_due(
    previous: i64,
    now: i64,
    frequency: i64,
    interval_ticks: i64,
) -> i32 {
    i32::from(
        now > 0
            && frequency > 0
            && interval_ticks > 0
            && (previous == 0
                || (previous > 0
                    && now >= previous
                    && (now as f64 - previous as f64) / frequency as f64
                        > interval_ticks as f64 / 10_000_000.0)),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_wall_clock_due(
    now: i64,
    previous: i64,
    interval_ticks: i64,
    force: u8,
) -> i32 {
    i32::from(
        force != 0
            || previous == 0
            || now < previous
            || now as i128 - previous as i128 >= interval_ticks as i128,
    )
}

// Third-party idle policy. UTF-16 is borrowed, never copied/allocated. Lengths
// preserve embedded NULs and unpaired surrogates. ASCII policy literals use
// .NET OrdinalIgnoreCase's ASCII semantics (no Unicode lookalike folding).
