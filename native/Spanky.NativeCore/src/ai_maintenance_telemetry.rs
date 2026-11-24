use std::panic::catch_unwind;

const MAXIMUM_CPU_ROUNDING_DIFFERENCE_PP: f64 = 0.11;

struct TelemetryAgreementInput {
    present: u8,
    cpu_valid: u8,
    status_fresh: u8,
    now_kind: u8,
    status_game_active: u8,
    status_real_idle: u8,
    game_active: u8,
    real_idle: u8,
    updated_kind: u8,
    status_load_percent: f64,
    cpu_percent: f64,
}

fn flag(value: u8) -> Option<u8> {
    (value <= 1).then_some(value)
}

fn telemetry_agreement(input: TelemetryAgreementInput) -> Option<i32> {
    let present = flag(input.present)?;
    let cpu_valid = flag(input.cpu_valid)?;
    let status_fresh = flag(input.status_fresh)?;
    let status_game_active = flag(input.status_game_active)?;
    let status_real_idle = flag(input.status_real_idle)?;
    let game_active = flag(input.game_active)?;
    let real_idle = flag(input.real_idle)?;
    if input.now_kind > 2 || input.updated_kind > 2 {
        return None;
    }
    Some(i32::from(
        present != 0
            && cpu_valid != 0
            && status_fresh != 0
            && input.now_kind == 1
            && input.updated_kind == 1
            && input.status_load_percent.is_finite()
            && input.cpu_percent.is_finite()
            && (input.status_load_percent - input.cpu_percent).abs()
                <= MAXIMUM_CPU_ROUNDING_DIFFERENCE_PP
            && status_game_active == game_active
            && status_real_idle == real_idle,
    ))
}

#[no_mangle]
pub extern "C" fn spanky_ai_maintenance_telemetry_agreement(
    present: u8,
    cpu_valid: u8,
    status_fresh: u8,
    now_kind: u8,
    status_game_active: u8,
    status_real_idle: u8,
    game_active: u8,
    real_idle: u8,
    updated_kind: u8,
    status_load_percent: f64,
    cpu_percent: f64,
) -> i32 {
    catch_unwind(|| {
        telemetry_agreement(TelemetryAgreementInput {
            present,
            cpu_valid,
            status_fresh,
            now_kind,
            status_game_active,
            status_real_idle,
            game_active,
            real_idle,
            updated_kind,
            status_load_percent,
            cpu_percent,
        })
        .unwrap_or(-1)
    })
    .unwrap_or(-1)
}
