use std::panic::{catch_unwind, AssertUnwindSafe};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, MutexGuard, OnceLock};
use std::thread;
use std::time::{Duration, Instant};

use crate::native::NativeCore;
use crate::time::DotNetDateTime;

const MONOTONIC_FREQUENCY: i64 = 1_000_000_000;
const WAKE_SAMPLE_COUNT: usize = 16;
const REQUESTED_WAKE_MS: f64 = 5.0;
const WAIT_TIMEOUT_MS: u32 = 60;
const WAKE_PROBE_BUDGET: Duration = Duration::from_millis(250);
const TIMER_RELATIVE_DUE_TIME: i64 = -50_000;
const KIND_UNSPECIFIED: u8 = 0;

type Admission = unsafe extern "C" fn(u32, u8, f64, u8, i64, i64, i64, i32) -> i32;
type EvidenceDecision =
    unsafe extern "C" fn(u32, i64, u8, i64, u8, i32, i32, i32, f64, i32, u8, u8) -> i32;
type Percentile95 = unsafe extern "C" fn(*const f64, u32, *mut f64) -> i32;
type ReadCpuSetCounts = unsafe extern "C" fn(*mut i32, *mut i32, *mut i32) -> i32;
type CreateHighResolutionTimer = unsafe extern "C" fn(*mut isize) -> i32;
type SetWaitableTimer = unsafe extern "C" fn(isize, *const i64) -> i32;
type WaitWaitableTimer = unsafe extern "C" fn(isize, u32) -> i32;
type CloseWaitableTimer = unsafe extern "C" fn(isize) -> i32;

#[derive(Clone, Copy)]
struct SchedulerExports {
    admission: Admission,
    evidence: EvidenceDecision,
    percentile95: Percentile95,
    read_cpu_set_counts: ReadCpuSetCounts,
    create_high_resolution_timer: CreateHighResolutionTimer,
    set_waitable_timer: SetWaitableTimer,
    wait_waitable_timer: WaitWaitableTimer,
    close_waitable_timer: CloseWaitableTimer,
}

impl SchedulerExports {
    fn load(native: &NativeCore) -> Option<Self> {
        Some(Self {
            admission: native.export("ai_scheduler_admission").ok()?,
            evidence: native.export("ai_scheduler_evidence").ok()?,
            percentile95: native.export("ai_scheduler_percentile95").ok()?,
            read_cpu_set_counts: native.export("try_read_cpu_set_counts").ok()?,
            create_high_resolution_timer: native
                .export("try_create_high_resolution_waitable_timer")
                .ok()?,
            set_waitable_timer: native.export("try_set_waitable_timer").ok()?,
            wait_waitable_timer: native.export("wait_waitable_timer").ok()?,
            close_waitable_timer: native.export("close_waitable_timer").ok()?,
        })
    }
}

#[derive(Clone, Copy, Default)]
struct Evidence {
    captured_ticks: i64,
    cpu_set_count: i32,
    processor_groups: i32,
    efficiency_classes: i32,
    wake_jitter_p95_ms: f64,
    wake_samples: i32,
    high_resolution_timer_available: bool,
}

#[derive(Clone, Copy)]
struct ProbeResult {
    evidence: Evidence,
    complete: bool,
}

impl Default for ProbeResult {
    fn default() -> Self {
        Self {
            evidence: Evidence::default(),
            complete: false,
        }
    }
}

#[derive(Default)]
struct SchedulerState {
    admission_open: bool,
    generation: u64,
    last_probe_ticks: i64,
    consecutive_incomplete_probes: i32,
    last: Evidence,
}

struct Shared {
    _native: Arc<NativeCore>,
    exports: Option<SchedulerExports>,
    state: Mutex<SchedulerState>,
    running: AtomicBool,
}

/// Read-only scheduler evidence pro nové B/A2 priority trialy.
///
/// Služba nemění priority, affinity, timer resolution ani jiné nastavení Windows.
/// Běžící trial s vlastněnou nebo obnovenou referencí nadále používá svou
/// vlastní journal/rollback cestu a nesmí být touto branou zrušen.
pub struct AiSchedulerAutoEvidenceService {
    shared: Arc<Shared>,
}

impl AiSchedulerAutoEvidenceService {
    pub fn new(native: Arc<NativeCore>) -> Self {
        let exports = SchedulerExports::load(&native);
        Self {
            shared: Arc::new(Shared {
                _native: native,
                exports,
                state: Mutex::new(SchedulerState::default()),
                running: AtomicBool::new(false),
            }),
        }
    }

    pub fn queue_if_due(&self, enabled: bool, cpu_load_percent: f64, game_active: bool) {
        let Some(exports) = self.shared.exports else {
            let mut state = self.lock_state();
            self.set_admission(&mut state, false);
            return;
        };
        // SAFETY: Export má pouze číselné argumenty a ukazatele neobsahuje.
        let eligible = unsafe {
            (exports.admission)(
                0,
                u8::from(enabled),
                cpu_load_percent,
                u8::from(game_active),
                0,
                0,
                0,
                0,
            )
        } == 1;
        let now_ticks = monotonic_ticks();

        let (generation, should_probe) = {
            let mut state = self.lock_state();
            self.set_admission(&mut state, eligible);
            if !eligible {
                return;
            }
            // SAFETY: Export má pouze číselné argumenty a ukazatele neobsahuje.
            let should_probe = unsafe {
                (exports.admission)(
                    2,
                    u8::from(enabled),
                    cpu_load_percent,
                    u8::from(game_active),
                    state.last_probe_ticks,
                    now_ticks,
                    MONOTONIC_FREQUENCY,
                    state.consecutive_incomplete_probes,
                )
            } == 1;
            (state.generation, should_probe)
        };
        if !should_probe {
            return;
        }

        if self
            .shared
            .running
            .compare_exchange(false, true, Ordering::AcqRel, Ordering::Acquire)
            .is_err()
        {
            return;
        }
        let queued_ticks = monotonic_ticks();
        self.lock_state().last_probe_ticks = queued_ticks;

        let shared = Arc::clone(&self.shared);
        let spawn_result = thread::Builder::new()
            .name("SpankySchedulerEvidenceProbe".to_string())
            .spawn(move || run_probe(shared, generation, queued_ticks));
        if spawn_result.is_err() {
            self.shared.running.store(false, Ordering::Release);
            let mut state = self.lock_state();
            if self.is_current_generation(&state, generation) {
                state.last = Evidence::default();
                state.consecutive_incomplete_probes =
                    (state.consecutive_incomplete_probes + 1).min(3);
            }
        }
    }

    pub fn allows_new_priority_trial(&self) -> bool {
        let evidence = self.lock_state().last;
        let Some(exports) = self.shared.exports else {
            return true;
        };
        let now_ticks = DotNetDateTime::utc_now().ticks();
        // SAFETY: Export má pouze číselné argumenty; owned reference je false,
        // protože tato metoda hodnotí výhradně nový trial, ne existující rollback.
        let defer = unsafe {
            (exports.evidence)(
                2,
                evidence.captured_ticks,
                KIND_UNSPECIFIED,
                now_ticks,
                1,
                evidence.cpu_set_count,
                evidence.processor_groups,
                evidence.efficiency_classes,
                evidence.wake_jitter_p95_ms,
                evidence.wake_samples,
                u8::from(evidence.high_resolution_timer_available),
                0,
            )
        };
        defer != 1
    }

    fn lock_state(&self) -> MutexGuard<'_, SchedulerState> {
        self.shared
            .state
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner())
    }

    fn set_admission(&self, state: &mut SchedulerState, open: bool) {
        if state.admission_open != open {
            state.admission_open = open;
            state.generation = state.generation.wrapping_add(1);
            state.last = Evidence::default();
        }
    }

    fn is_current_generation(&self, state: &SchedulerState, generation: u64) -> bool {
        state.admission_open && state.generation == generation
    }
}

struct RunningReset {
    shared: Arc<Shared>,
}

impl Drop for RunningReset {
    fn drop(&mut self) {
        self.shared.running.store(false, Ordering::Release);
    }
}

fn run_probe(shared: Arc<Shared>, generation: u64, queued_ticks: i64) {
    let _reset = RunningReset {
        shared: Arc::clone(&shared),
    };
    let result = match catch_unwind(AssertUnwindSafe(|| {
        probe(&shared, generation, queued_ticks)
    })) {
        Ok(inner) => inner.unwrap_or_default(),
        // Navenek se panika chová jako nedokončená sonda, ale musí zůstat
        // v deníku i se svým důvodem: bez něj není zjistit, jestli selhalo
        // měření, nebo se rozpadla samotná logika.
        Err(payload) => {
            crate::logging::panic_report(
                "ai-system",
                "AI scheduler evidence probe panicked",
                &payload,
            );
            ProbeResult::default()
        }
    };

    let mut state = shared
        .state
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner());
    if state.admission_open && state.generation == generation {
        if result.complete {
            state.last = result.evidence;
            state.consecutive_incomplete_probes = 0;
        } else {
            state.last = Evidence::default();
            state.consecutive_incomplete_probes = (state.consecutive_incomplete_probes + 1).min(3);
        }
    }
}

fn probe(shared: &Shared, generation: u64, queued_ticks: i64) -> Result<ProbeResult, ()> {
    let Some(exports) = shared.exports else {
        return Ok(ProbeResult::default());
    };
    let started_ticks = monotonic_ticks();
    // SAFETY: Export má pouze číselné argumenty a ukazatele neobsahuje.
    let queued_fresh = unsafe {
        (exports.admission)(
            1,
            0,
            0.0,
            0,
            queued_ticks,
            started_ticks,
            MONOTONIC_FREQUENCY,
            0,
        )
    } == 1;
    if !queued_fresh || !generation_current(shared, generation) {
        return Ok(ProbeResult::default());
    }

    let (cpu_set_count, processor_groups, efficiency_classes) = read_cpu_set_counts(exports)?;
    if !generation_current(shared, generation) {
        return Ok(ProbeResult::default());
    }
    let wake = measure_wake_evidence(shared, exports, generation)?;
    if !generation_current(shared, generation) {
        return Ok(ProbeResult::default());
    }
    let evidence = Evidence {
        captured_ticks: DotNetDateTime::utc_now().ticks(),
        cpu_set_count,
        processor_groups,
        efficiency_classes,
        wake_jitter_p95_ms: wake.jitter_p95_ms,
        wake_samples: wake.samples,
        high_resolution_timer_available: wake.high_resolution_timer_available,
    };
    // SAFETY: Export má pouze číselné argumenty a ukazatele neobsahuje.
    let complete = unsafe {
        (exports.evidence)(
            0,
            evidence.captured_ticks,
            KIND_UNSPECIFIED,
            0,
            KIND_UNSPECIFIED,
            evidence.cpu_set_count,
            evidence.processor_groups,
            evidence.efficiency_classes,
            evidence.wake_jitter_p95_ms,
            evidence.wake_samples,
            u8::from(evidence.high_resolution_timer_available),
            0,
        )
    } == 1;
    Ok(ProbeResult { evidence, complete })
}

fn generation_current(shared: &Shared, generation: u64) -> bool {
    let state = shared
        .state
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner());
    state.admission_open && state.generation == generation
}

fn read_cpu_set_counts(exports: SchedulerExports) -> Result<(i32, i32, i32), ()> {
    let mut count = 0_i32;
    let mut groups = 0_i32;
    let mut efficiencies = 0_i32;
    // SAFETY: Tři výstupní ukazatele směřují na platné místní i32 proměnné.
    let result =
        unsafe { (exports.read_cpu_set_counts)(&mut count, &mut groups, &mut efficiencies) };
    if result != 1 || count <= 0 || groups <= 0 || efficiencies <= 0 {
        return Err(());
    }
    Ok((count, groups, efficiencies))
}

#[derive(Clone, Copy)]
struct WakeEvidence {
    jitter_p95_ms: f64,
    samples: i32,
    high_resolution_timer_available: bool,
}

fn measure_wake_evidence(
    shared: &Shared,
    exports: SchedulerExports,
    generation: u64,
) -> Result<WakeEvidence, ()> {
    let mut handle = 0_isize;
    // SAFETY: Výstupní ukazatel směřuje na platný místní isize slot.
    let created = unsafe { (exports.create_high_resolution_timer)(&mut handle) };
    if created != 1 || handle == 0 {
        return Err(());
    }
    let timer = OwnedWaitableTimer {
        handle,
        close: exports.close_waitable_timer,
    };
    let started = Instant::now();
    let deadline = started + WAKE_PROBE_BUDGET;
    let mut jitter = Vec::with_capacity(WAKE_SAMPLE_COUNT);

    for _ in 0..WAKE_SAMPLE_COUNT {
        if !generation_current(shared, generation) {
            return Err(());
        }
        let elapsed = started.elapsed();
        // SAFETY: Export přijímá elapsed milisekundy jako číselnou hodnotu.
        let within_budget =
            unsafe { (exports.admission)(3, 0, elapsed.as_secs_f64() * 1000.0, 0, 0, 0, 0, 0) };
        if within_budget != 1 {
            return Err(());
        }
        let remaining = deadline.saturating_duration_since(Instant::now());
        let remaining_ms = remaining.as_millis();
        if remaining_ms == 0 {
            return Err(());
        }

        let before = Instant::now();
        let due_time = TIMER_RELATIVE_DUE_TIME;
        // SAFETY: Timer patří RAII objektu a due_time ukazuje na platný i64
        // po celou délku synchronní volání.
        let set = unsafe { (exports.set_waitable_timer)(timer.handle, &due_time) };
        if set != 1 {
            return Err(());
        }
        let timeout_ms = remaining_ms.min(u128::from(WAIT_TIMEOUT_MS)) as u32;
        // SAFETY: Handle je platný high-resolution timer vlastněný RAII objektem.
        let waited = unsafe { (exports.wait_waitable_timer)(timer.handle, timeout_ms) };
        if waited != 1 {
            return Err(());
        }
        if !generation_current(shared, generation) {
            return Err(());
        }
        let elapsed_ms = before.elapsed().as_secs_f64() * 1000.0;
        if !elapsed_ms.is_finite() || elapsed_ms >= f64::from(WAIT_TIMEOUT_MS) {
            return Err(());
        }
        jitter.push((elapsed_ms - REQUESTED_WAKE_MS).max(0.0));
    }

    let elapsed_ms = started.elapsed().as_secs_f64() * 1000.0;
    // SAFETY: Export přijímá dvě číselné hodnoty a žádné ukazatele.
    let complete =
        unsafe { (exports.admission)(4, 0, elapsed_ms, 0, 0, 0, 0, WAKE_SAMPLE_COUNT as i32) };
    if complete != 1 {
        return Err(());
    }
    jitter.sort_unstable_by(f64::total_cmp);
    let mut percentile = 0.0_f64;
    // SAFETY: Ukazatel pokrývá `jitter.len()` platných f64 prvků a percentile
    // je samostatný, zarovnaný výstupní slot bez aliasace.
    let result =
        unsafe { (exports.percentile95)(jitter.as_ptr(), jitter.len() as u32, &mut percentile) };
    if result != 1 || !percentile.is_finite() || percentile < 0.0 {
        return Err(());
    }
    Ok(WakeEvidence {
        jitter_p95_ms: percentile,
        samples: WAKE_SAMPLE_COUNT as i32,
        high_resolution_timer_available: true,
    })
}

struct OwnedWaitableTimer {
    handle: isize,
    close: CloseWaitableTimer,
}

impl Drop for OwnedWaitableTimer {
    fn drop(&mut self) {
        // SAFETY: Handle byl úspěšně vytvořen NativeCore exportem, patří pouze
        // tomuto objektu a export je idempotentně uzavírá přes CloseHandle.
        unsafe { (self.close)(self.handle) };
    }
}

fn monotonic_origin() -> Instant {
    static ORIGIN: OnceLock<Instant> = OnceLock::new();
    *ORIGIN.get_or_init(Instant::now)
}

fn monotonic_ticks() -> i64 {
    let nanos = monotonic_origin().elapsed().as_nanos();
    i64::try_from(nanos).unwrap_or(i64::MAX).max(1)
}
