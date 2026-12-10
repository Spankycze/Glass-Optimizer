use super::*;
use super::part1::*;

pub(super) unsafe fn quiet_epoch_now(
    out_ticks: *mut i64,
    out_kind: *mut u8,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    *out_ticks = now_ticks;
    *out_kind = now_kind;
    1
}

/// 0 = null, 1 = nowUtc, 2 = previousStartUtc, -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_next_quiet_epoch_start(
    prev_present: u8,
    prev_ticks: i64,
    prev_kind: u8,
    ticks: *const i64,
    kinds: *const u8,
    loads: *const f64,
    count: u32,
    comparable: u8,
    now_ticks: i64,
    now_kind: u8,
    out_ticks: *mut i64,
    out_kind: *mut u8,
) -> i32 {
    if out_ticks.is_null() || out_kind.is_null() {
        return -1;
    }
    if !quiet_epoch_inputs_valid(ticks, kinds, loads, count) {
        return -1;
    }
    if comparable == 0 || count == 0 || now_kind != KIND_UTC {
        return 0;
    }
    let earliest = *ticks;
    if !quiet_epoch_preconditions_valid(
        prev_present,
        prev_ticks,
        prev_kind,
        earliest,
        *kinds,
        count,
        now_ticks,
    ) {
        return quiet_epoch_now(out_ticks, out_kind, now_ticks, now_kind);
    }
    let n = count as usize;
    let series_ticks = std::slice::from_raw_parts(ticks, n);
    let series_kinds = std::slice::from_raw_parts(kinds, n);
    let series_loads = std::slice::from_raw_parts(loads, n);
    if !quiet_epoch_series_valid(series_ticks, series_kinds, series_loads, now_ticks) {
        return quiet_epoch_now(out_ticks, out_kind, now_ticks, now_kind);
    }
    if now_ticks - series_ticks[n - 1] > MAX_SAMPLE_GAP {
        return quiet_epoch_now(out_ticks, out_kind, now_ticks, now_kind);
    }
    *out_ticks = prev_ticks;
    *out_kind = prev_kind;
    2
}

pub(super) fn quiet_append_outputs_valid(out: &QuietAppendOutputs) -> bool {
    let ptrs: [*const (); 4] = [
        out.action as *const (),
        out.present as *const (),
        out.ticks as *const (),
        out.kind as *const (),
    ];
    let aligned = [
        out.action.is_aligned(),
        out.present.is_aligned(),
        out.ticks.is_aligned(),
        out.kind.is_aligned(),
    ];
    ptrs.iter().all(|slot| !slot.is_null()) && aligned.iter().all(|slot| *slot)
}

pub(super) fn quiet_append_inputs_valid(req: &QuietAppendRequest) -> bool {
    if req.count > 4 {
        return false;
    }
    if req.count == 0 {
        return true;
    }
    let ptrs: [*const (); 3] = [
        req.ticks as *const (),
        req.kinds as *const (),
        req.loads as *const (),
    ];
    let aligned = [
        req.ticks.is_aligned(),
        req.kinds.is_aligned(),
        req.loads.is_aligned(),
    ];
    ptrs.iter().all(|slot| !slot.is_null()) && aligned.iter().all(|slot| *slot)
}

pub(super) unsafe fn quiet_append_reset(out: &QuietAppendOutputs) {
    out.action.write(-1);
    out.present.write(0);
    out.ticks.write(0);
    out.kind.write(0);
}

pub(super) unsafe fn quiet_append_decision(req: &QuietAppendRequest) -> i32 {
    let action = crate::ai_decision::spanky_ai_quiet_append_decision(
        req.ticks,
        req.kinds,
        req.loads,
        req.count,
        req.comparable,
        req.now_ticks,
        req.now_kind,
        req.new_load,
    );
    if (0..=3).contains(&action) {
        action
    } else {
        -1
    }
}

pub(super) fn quiet_append_window(action: i32, count: u32) -> (u32, u32) {
    if action == 3 {
        return (0, 1);
    }
    if count == 4 {
        return (1, 4);
    }
    (0, count + 1)
}

pub(super) unsafe fn quiet_append_epoch(
    req: &QuietAppendRequest,
    action: i32,
    out_ticks: *mut i64,
    out_kind: *mut u8,
) -> i32 {
    if action == 1 {
        return spanky_ai_next_quiet_epoch_start(
            req.prev_present,
            req.prev_ticks,
            req.prev_kind,
            req.ticks,
            req.kinds,
            req.loads,
            req.count,
            req.comparable,
            req.now_ticks,
            req.now_kind,
            out_ticks,
            out_kind,
        );
    }
    let mut next_ticks = [0i64; 4];
    let mut next_kinds = [0u8; 4];
    let mut next_loads = [0.0f64; 4];
    let (start, next_count) = quiet_append_window(action, req.count);
    if action == 2 {
        for i in start..req.count {
            let target = (i - start) as usize;
            next_ticks[target] = *req.ticks.add(i as usize);
            next_kinds[target] = *req.kinds.add(i as usize);
            next_loads[target] = *req.loads.add(i as usize);
        }
    }
    let last = (next_count - 1) as usize;
    next_ticks[last] = req.now_ticks;
    next_kinds[last] = req.now_kind;
    next_loads[last] = req.new_load;
    spanky_ai_next_quiet_epoch_start(
        req.prev_present,
        req.prev_ticks,
        req.prev_kind,
        next_ticks.as_ptr(),
        next_kinds.as_ptr(),
        next_loads.as_ptr(),
        next_count,
        req.comparable,
        req.now_ticks,
        req.now_kind,
        out_ticks,
        out_kind,
    )
}

/// Combines the four-slot quiet append and epoch decisions; callers must provide readable arrays and writable, aligned outputs.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_quiet_sample_and_next_epoch(
    prev_present: u8,
    prev_ticks: i64,
    prev_kind: u8,
    ticks: *const i64,
    kinds: *const u8,
    loads: *const f64,
    count: u32,
    comparable: u8,
    now_ticks: i64,
    now_kind: u8,
    new_load: f64,
    out_action: *mut i32,
    out_epoch_present: *mut u8,
    out_epoch_ticks: *mut i64,
    out_epoch_kind: *mut u8,
) -> i32 {
    let out = QuietAppendOutputs {
        action: out_action,
        present: out_epoch_present,
        ticks: out_epoch_ticks,
        kind: out_epoch_kind,
    };
    let req = QuietAppendRequest {
        prev_present,
        prev_ticks,
        prev_kind,
        ticks,
        kinds,
        loads,
        count,
        comparable,
        now_ticks,
        now_kind,
        new_load,
    };
    if !quiet_append_outputs_valid(&out) || !quiet_append_inputs_valid(&req) {
        return -1;
    }
    quiet_append_reset(&out);
    let action = quiet_append_decision(&req);
    if action < 0 {
        return -1;
    }
    out.action.write(action);
    if action == 0 {
        return 0;
    }
    let epoch = quiet_append_epoch(&req, action, out.ticks, out.kind);
    if epoch < 0 {
        return -1;
    }
    out.present.write(u8::from(epoch != 0));
    0
}
