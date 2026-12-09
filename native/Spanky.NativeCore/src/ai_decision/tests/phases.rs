use super::super::phases::{spanky_ai_allows_measured_trial, spanky_ai_engine2_evaluate};
use super::super::*;
use super::{PhaseInputs, PhaseOutputs, NOW, SECOND};

#[test]
fn a_quiet_background_context_opens_a_measured_window() {
    let (code, out) = PhaseInputs::quiet().run();
    assert_eq!(code, 0);
    assert_eq!(
        out,
        PhaseOutputs {
            phase: 2,
            confidence: 80,
            interval: 60,
            reason: R_MEASURED_WINDOW,
        }
    );
}

#[test]
fn a_stale_or_impossible_context_falls_back_to_the_minute_cadence() {
    for inputs in [
        PhaseInputs {
            context_present: 0,
            ..PhaseInputs::quiet()
        },
        PhaseInputs {
            context_ticks: NOW - 16 * SECOND,
            ..PhaseInputs::quiet()
        },
        PhaseInputs {
            context_ticks: NOW + SECOND,
            ..PhaseInputs::quiet()
        },
        PhaseInputs {
            context_kind: 2,
            ..PhaseInputs::quiet()
        },
        PhaseInputs {
            now_kind: 2,
            ..PhaseInputs::quiet()
        },
    ] {
        let (code, out) = inputs.run();
        assert_eq!(code, 0);
        assert_eq!(
            out,
            PhaseOutputs {
                phase: 0,
                confidence: 0,
                interval: 60,
                reason: R_STALE_CONTEXT,
            }
        );
    }
}

#[test]
fn out_of_range_metadata_falls_back_to_the_slowest_cadence() {
    for inputs in [
        PhaseInputs {
            confidence: 101,
            ..PhaseInputs::quiet()
        },
        PhaseInputs {
            maintenance_interval_seconds: 44,
            ..PhaseInputs::quiet()
        },
        PhaseInputs {
            maintenance_interval_seconds: 241,
            ..PhaseInputs::quiet()
        },
    ] {
        let (code, out) = inputs.run();
        assert_eq!(code, 0);
        assert_eq!(
            out,
            PhaseOutputs {
                phase: 0,
                confidence: 0,
                interval: 240,
                reason: R_INVALID_METADATA,
            }
        );
    }
}

#[test]
fn impossible_telemetry_falls_back_to_the_slowest_cadence() {
    for inputs in [
        PhaseInputs {
            load_percent: f64::NAN,
            ..PhaseInputs::quiet()
        },
        PhaseInputs {
            load_percent: 101.0,
            ..PhaseInputs::quiet()
        },
        PhaseInputs {
            self_pressure: f64::INFINITY,
            ..PhaseInputs::quiet()
        },
        PhaseInputs {
            self_pressure: 10.5,
            ..PhaseInputs::quiet()
        },
    ] {
        let (code, out) = inputs.run();
        assert_eq!(code, 0);
        assert_eq!(
            out,
            PhaseOutputs {
                phase: 0,
                confidence: 0,
                interval: 240,
                reason: R_INVALID_TELEMETRY,
            }
        );
    }
}

#[test]
fn each_protection_guard_reports_its_own_reason() {
    let (_, pressure) = PhaseInputs {
        self_pressure: 1.2,
        ..PhaseInputs::quiet()
    }
    .run();
    assert_eq!(
        pressure,
        PhaseOutputs {
            phase: 1,
            confidence: 80,
            interval: 60,
            reason: R_SYSTEM_PRESSURE,
        }
    );

    let (_, user) = PhaseInputs {
        real_idle: 0,
        ..PhaseInputs::quiet()
    }
    .run();
    assert_eq!((user.phase, user.reason), (1, R_USER_PROTECTED));

    let (_, game) = PhaseInputs {
        game_active: 1,
        ..PhaseInputs::quiet()
    }
    .run();
    assert_eq!((game.phase, game.reason), (1, R_FOREGROUND_PROTECTED));

    let (_, game_workload) = PhaseInputs {
        workload: WL_GAME,
        ..PhaseInputs::quiet()
    }
    .run();
    assert_eq!(
        (game_workload.phase, game_workload.reason),
        (1, R_FOREGROUND_PROTECTED)
    );

    let (_, experiment) = PhaseInputs {
        experiment_active: 1,
        ..PhaseInputs::quiet()
    }
    .run();
    assert_eq!(
        (experiment.phase, experiment.reason),
        (1, R_EXPERIMENT_ACTIVE)
    );
}

#[test]
fn a_closed_switch_or_thin_confidence_only_passes_through() {
    for inputs in [
        PhaseInputs {
            allow_background_mutation: 0,
            ..PhaseInputs::quiet()
        },
        PhaseInputs {
            confidence: 71,
            ..PhaseInputs::quiet()
        },
        PhaseInputs {
            workload: WL_UNKNOWN,
            ..PhaseInputs::quiet()
        },
    ] {
        let (code, out) = inputs.run();
        assert_eq!(code, 0);
        assert_eq!(out.phase, 1);
        assert_eq!(out.reason, R_PASSTHROUGH);
    }

    let (code, out) = PhaseInputs {
        confidence: 71,
        ..PhaseInputs::quiet()
    }
    .run();
    assert_eq!(code, 0);
    assert_eq!(out.confidence, 71);
}

#[test]
fn a_measured_window_needs_the_whole_conjunction() {
    assert_eq!(
        spanky_ai_allows_measured_trial(2, 1, 80, 1, 0, WL_BACKGROUND),
        1
    );
    assert_eq!(
        spanky_ai_allows_measured_trial(1, 1, 80, 1, 0, WL_BACKGROUND),
        0
    );
    assert_eq!(
        spanky_ai_allows_measured_trial(2, 0, 80, 1, 0, WL_BACKGROUND),
        0
    );
    assert_eq!(
        spanky_ai_allows_measured_trial(2, 1, 71, 1, 0, WL_BACKGROUND),
        0
    );
    assert_eq!(
        spanky_ai_allows_measured_trial(2, 1, 80, 0, 0, WL_BACKGROUND),
        0
    );
    assert_eq!(
        spanky_ai_allows_measured_trial(2, 1, 80, 1, 1, WL_BACKGROUND),
        0
    );
    assert_eq!(spanky_ai_allows_measured_trial(2, 1, 80, 1, 0, WL_GAME), 0);
    assert_eq!(
        spanky_ai_allows_measured_trial(3, 1, 80, 1, 0, WL_BACKGROUND),
        -1
    );
    assert_eq!(spanky_ai_allows_measured_trial(2, 1, 80, 1, 0, 5), -1);
}

#[test]
fn a_missing_phase_output_buffer_fails_closed() {
    let mut phase = -1;
    let mut confidence = -1;
    let mut interval = -1;
    let reason = 255;
    let code = unsafe {
        spanky_ai_engine2_evaluate(
            1,
            NOW - SECOND,
            KIND_UTC,
            WL_BACKGROUND,
            1,
            0,
            10.0,
            0.2,
            60,
            80,
            1,
            NOW,
            KIND_UTC,
            0,
            &mut phase,
            &mut confidence,
            &mut interval,
            std::ptr::null_mut(),
        )
    };
    assert_eq!(code, -1);
    assert_eq!(reason, 255);
}
