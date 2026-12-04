use std::io;

use windows::Win32::Foundation::HMODULE;

use crate::adaptive_power_types::{ForegroundIdentity, PowerGuid, PowerModeInput, PowerModeState};

use super::{missing, read_utf8_snapshot, symbol, verdict, NativeCore};

type StatusWriteDue = unsafe extern "C" fn(u8, i64, i64) -> i32;
type StatusReuse = unsafe extern "C" fn(u8, u8, *const u16, u32, *const u16, u32) -> i32;
type ChooseMode = unsafe extern "C" fn(*const PowerModeInput, *mut PowerModeState) -> i32;
type ModeValues = unsafe extern "C" fn(i32) -> i32;
type OwnershipOriginal = unsafe extern "C" fn(u8, i32, i32, i32, u8) -> i32;
type ObservedModeCommit = unsafe extern "C" fn(u8, u8, u8) -> i32;
type MutationDue = unsafe extern "C" fn(u8, i32, i32, u8, u8, i32, i32, u8) -> i32;
type RefreshDue = unsafe extern "C" fn(i64, i64, i64, i64) -> i32;
type WallClockDue = unsafe extern "C" fn(i64, i64, i64, u8) -> i32;
type GetActiveScheme = unsafe extern "C" fn(*mut PowerGuid) -> i32;
type GetActiveSchemeName = unsafe extern "C" fn(*mut u8, usize) -> isize;
type SetActiveScheme = unsafe extern "C" fn(*const PowerGuid) -> i32;
type SchemeSnapshot = unsafe extern "C" fn(*mut u8, usize) -> isize;
type ReadAcValue =
    unsafe extern "C" fn(*const PowerGuid, *const PowerGuid, *const PowerGuid, *mut u32) -> i32;
type WriteAcValue =
    unsafe extern "C" fn(*const PowerGuid, *const PowerGuid, *const PowerGuid, u32) -> i32;
type ReadForeground = unsafe extern "C" fn(*mut isize, *mut u32) -> i32;
type AdaptiveIdle = unsafe extern "C" fn(f64, u8) -> i32;
type ScanInterval = unsafe extern "C" fn(i32, u8, u8, f64, u8) -> i32;
type CpuWindowSeconds = unsafe extern "C" fn(i64, i64, i64) -> f64;
type CpuWindowComparable = unsafe extern "C" fn(i64, i64, i64) -> i32;
type SameForeground = unsafe extern "C" fn(isize, i32, isize, i32) -> i32;
type CanReuse = unsafe extern "C" fn(i64, i64, i64, i32, i32, u8, isize, isize) -> i32;
type ComparableCounter = unsafe extern "C" fn(u8, u8, i64, i64, f64, i32) -> i32;
type ForegroundCoverage = unsafe extern "C" fn(i32, i32, u8) -> i32;
type TryPercent = unsafe extern "C" fn(i32, u8, f64, f64, i32, *mut f64) -> i32;
type StabilizerCreate = unsafe extern "C" fn() -> isize;
type StabilizerDestroy = unsafe extern "C" fn(isize);
type StabilizerUpdateDistinct = unsafe extern "C" fn(
    isize,
    i32,
    i64,
    *mut crate::adaptive_power_types::WorkloadStabilizerSnapshot,
) -> i32;
type StabilizerReset = unsafe extern "C" fn(isize) -> i32;
type ClassifyWorkload = unsafe extern "C" fn(u8, u8, *const u16, *const u16, f64, f64) -> i32;
type CpuLoadSelect = unsafe extern "C" fn(f64, f64, u8, *mut f64, *mut u8) -> i32;
type CpuLoadSmooth = unsafe extern "C" fn(f64, f64, u8, u8, u8) -> f64;
type CpuLoadValid = unsafe extern "C" fn(f64) -> i32;
type KnownGame = unsafe extern "C" fn(*const u16, u32) -> i32;
type LastInputTick = unsafe extern "C" fn(*mut u32) -> i32;
type InputIdleConfirmed = unsafe extern "C" fn(u32, u32, f64) -> i32;
type SystemPowerStatus = unsafe extern "C" fn(*mut u8) -> i32;
type CpuArchitecture = unsafe extern "C" fn(*const u16, *const u16, *mut u8, usize) -> isize;

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(crate) enum AiCpuLoadSource {
    Unknown,
    Hardware,
    NativeProcesses,
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
#[repr(i32)]
pub enum AiWorkloadClass {
    Unknown = 0,
    Idle = 1,
    Background = 2,
    Interactive = 3,
    Game = 4,
}

impl AiWorkloadClass {
    pub(crate) const fn ordinal(self) -> i32 {
        self as i32
    }

    pub(crate) fn from_ordinal(value: i32) -> Option<Self> {
        match value {
            0 => Some(Self::Unknown),
            1 => Some(Self::Idle),
            2 => Some(Self::Background),
            3 => Some(Self::Interactive),
            4 => Some(Self::Game),
            _ => None,
        }
    }

    pub(crate) const fn name(self) -> &'static str {
        match self {
            Self::Unknown => "Unknown",
            Self::Idle => "Idle",
            Self::Background => "Background",
            Self::Interactive => "Interactive",
            Self::Game => "Game",
        }
    }
}

pub(super) struct Functions {
    status_write_due: StatusWriteDue,
    status_reuse: StatusReuse,
    choose_mode: ChooseMode,
    mode_values: ModeValues,
    ownership_original: OwnershipOriginal,
    observed_mode_commit: ObservedModeCommit,
    mutation_due: MutationDue,
    refresh_due: RefreshDue,
    wall_clock_due: WallClockDue,
    get_active_scheme: GetActiveScheme,
    get_active_scheme_name: GetActiveSchemeName,
    set_active_scheme: SetActiveScheme,
    scheme_snapshot: SchemeSnapshot,
    read_ac_value: ReadAcValue,
    write_ac_value: WriteAcValue,
    read_foreground: ReadForeground,
    adaptive_idle: AdaptiveIdle,
    scan_interval: ScanInterval,
    cpu_window_seconds: CpuWindowSeconds,
    cpu_window_comparable: CpuWindowComparable,
    same_foreground: SameForeground,
    can_reuse: CanReuse,
    comparable_counter: ComparableCounter,
    foreground_coverage: ForegroundCoverage,
    try_percent: TryPercent,
    stabilizer_create: StabilizerCreate,
    stabilizer_destroy: StabilizerDestroy,
    stabilizer_update_distinct: StabilizerUpdateDistinct,
    stabilizer_reset: StabilizerReset,
    classify_workload: ClassifyWorkload,
    cpu_load_select: CpuLoadSelect,
    cpu_load_smooth: CpuLoadSmooth,
    cpu_load_valid: CpuLoadValid,
    known_game: KnownGame,
    last_input_tick: LastInputTick,
    input_idle_confirmed: InputIdleConfirmed,
    system_power_status: SystemPowerStatus,
    cpu_architecture: CpuArchitecture,
}

impl Functions {
    pub(super) fn load(module: HMODULE) -> io::Result<Self> {
        Ok(Self {
            status_write_due: symbol(module, "spanky_ai_power_status_write_due")
                .ok_or_else(|| missing("spanky_ai_power_status_write_due"))?,
            status_reuse: symbol(module, "spanky_ai_power_status_reuse")
                .ok_or_else(|| missing("spanky_ai_power_status_reuse"))?,
            choose_mode: symbol(module, "spanky_ai_power_choose_mode")
                .ok_or_else(|| missing("spanky_ai_power_choose_mode"))?,
            mode_values: symbol(module, "spanky_ai_power_mode_values")
                .ok_or_else(|| missing("spanky_ai_power_mode_values"))?,
            ownership_original: symbol(module, "spanky_ai_power_ownership_original")
                .ok_or_else(|| missing("spanky_ai_power_ownership_original"))?,
            observed_mode_commit: symbol(module, "spanky_ai_power_observed_mode_commit")
                .ok_or_else(|| missing("spanky_ai_power_observed_mode_commit"))?,
            mutation_due: symbol(module, "spanky_ai_power_mutation_due")
                .ok_or_else(|| missing("spanky_ai_power_mutation_due"))?,
            refresh_due: symbol(module, "spanky_ai_power_refresh_due")
                .ok_or_else(|| missing("spanky_ai_power_refresh_due"))?,
            wall_clock_due: symbol(module, "spanky_ai_power_wall_clock_due")
                .ok_or_else(|| missing("spanky_ai_power_wall_clock_due"))?,
            get_active_scheme: symbol(module, "spanky_get_active_power_scheme")
                .ok_or_else(|| missing("spanky_get_active_power_scheme"))?,
            get_active_scheme_name: symbol(module, "spanky_get_active_power_scheme_name_utf8")
                .ok_or_else(|| missing("spanky_get_active_power_scheme_name_utf8"))?,
            set_active_scheme: symbol(module, "spanky_set_active_power_scheme")
                .ok_or_else(|| missing("spanky_set_active_power_scheme"))?,
            scheme_snapshot: symbol(module, "spanky_get_power_scheme_snapshot_utf8")
                .ok_or_else(|| missing("spanky_get_power_scheme_snapshot_utf8"))?,
            read_ac_value: symbol(module, "spanky_read_ac_power_value_index")
                .ok_or_else(|| missing("spanky_read_ac_power_value_index"))?,
            write_ac_value: symbol(module, "spanky_write_ac_power_value_index")
                .ok_or_else(|| missing("spanky_write_ac_power_value_index"))?,
            read_foreground: symbol(module, "spanky_try_read_foreground_window_identity")
                .ok_or_else(|| missing("spanky_try_read_foreground_window_identity"))?,
            adaptive_idle: symbol(module, "spanky_ai_adaptive_idle_is_real")
                .ok_or_else(|| missing("spanky_ai_adaptive_idle_is_real"))?,
            scan_interval: symbol(module, "spanky_ai_scan_interval_seconds")
                .ok_or_else(|| missing("spanky_ai_scan_interval_seconds"))?,
            cpu_window_seconds: symbol(module, "spanky_ai_scan_cpu_window_seconds")
                .ok_or_else(|| missing("spanky_ai_scan_cpu_window_seconds"))?,
            cpu_window_comparable: symbol(module, "spanky_ai_scan_cpu_window_comparable")
                .ok_or_else(|| missing("spanky_ai_scan_cpu_window_comparable"))?,
            same_foreground: symbol(module, "spanky_ai_scan_same_foreground")
                .ok_or_else(|| missing("spanky_ai_scan_same_foreground"))?,
            can_reuse: symbol(module, "spanky_ai_scan_can_reuse")
                .ok_or_else(|| missing("spanky_ai_scan_can_reuse"))?,
            comparable_counter: symbol(module, "spanky_ai_process_cpu_has_comparable_counter")
                .ok_or_else(|| missing("spanky_ai_process_cpu_has_comparable_counter"))?,
            foreground_coverage: symbol(
                module,
                "spanky_ai_process_cpu_has_representative_foreground_coverage",
            )
            .ok_or_else(|| {
                missing("spanky_ai_process_cpu_has_representative_foreground_coverage")
            })?,
            try_percent: symbol(module, "spanky_ai_process_cpu_try_percent")
                .ok_or_else(|| missing("spanky_ai_process_cpu_try_percent"))?,
            stabilizer_create: symbol(module, "spanky_ai_workload_stabilizer_create")
                .ok_or_else(|| missing("spanky_ai_workload_stabilizer_create"))?,
            stabilizer_destroy: symbol(module, "spanky_ai_workload_stabilizer_destroy")
                .ok_or_else(|| missing("spanky_ai_workload_stabilizer_destroy"))?,
            stabilizer_update_distinct: symbol(
                module,
                "spanky_ai_workload_stabilizer_update_distinct",
            )
            .ok_or_else(|| missing("spanky_ai_workload_stabilizer_update_distinct"))?,
            stabilizer_reset: symbol(module, "spanky_ai_workload_stabilizer_reset")
                .ok_or_else(|| missing("spanky_ai_workload_stabilizer_reset"))?,
            classify_workload: symbol(module, "spanky_ai_classify_workload")
                .ok_or_else(|| missing("spanky_ai_classify_workload"))?,
            cpu_load_select: symbol(module, "spanky_ai_cpu_load_try_select")
                .ok_or_else(|| missing("spanky_ai_cpu_load_try_select"))?,
            cpu_load_smooth: symbol(module, "spanky_ai_cpu_load_smooth")
                .ok_or_else(|| missing("spanky_ai_cpu_load_smooth"))?,
            cpu_load_valid: symbol(module, "spanky_ai_cpu_load_is_valid")
                .ok_or_else(|| missing("spanky_ai_cpu_load_is_valid"))?,
            known_game: symbol(module, "spanky_ai_known_game")
                .ok_or_else(|| missing("spanky_ai_known_game"))?,
            last_input_tick: symbol(module, "spanky_try_read_last_input_tick")
                .ok_or_else(|| missing("spanky_try_read_last_input_tick"))?,
            input_idle_confirmed: symbol(module, "spanky_ai_input_idle_is_confirmed")
                .ok_or_else(|| missing("spanky_ai_input_idle_is_confirmed"))?,
            system_power_status: symbol(module, "spanky_try_read_system_power_status")
                .ok_or_else(|| missing("spanky_try_read_system_power_status"))?,
            cpu_architecture: symbol(module, "spanky_read_cpu_architecture_utf8")
                .ok_or_else(|| missing("spanky_read_cpu_architecture_utf8"))?,
        })
    }
}

impl NativeCore {
    pub(crate) fn power_status_write_due(
        &self,
        changed: bool,
        last: i64,
        now: i64,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe { (self.power.status_write_due)(u8::from(changed), last, now) })
    }

    pub(crate) fn power_status_reuse(
        &self,
        known: bool,
        mutated: bool,
        status: Option<&str>,
        preflight: Option<&str>,
    ) -> io::Result<bool> {
        let status = status
            .map(str::encode_utf16)
            .map(|text| text.chain(Some(0)).collect::<Vec<_>>());
        let preflight = preflight
            .map(str::encode_utf16)
            .map(|text| text.chain(Some(0)).collect::<Vec<_>>());
        // SAFETY: Oba buffery žijí po celé volání a délky nepočítají terminátor.
        verdict(unsafe {
            (self.power.status_reuse)(
                u8::from(known),
                u8::from(mutated),
                status.as_ref().map_or(std::ptr::null(), Vec::as_ptr),
                status
                    .as_ref()
                    .map_or(0, |value| value.len().saturating_sub(1) as u32),
                preflight.as_ref().map_or(std::ptr::null(), Vec::as_ptr),
                preflight
                    .as_ref()
                    .map_or(0, |value| value.len().saturating_sub(1) as u32),
            )
        })
    }

    pub(crate) fn choose_power_mode(
        &self,
        input: &PowerModeInput,
        state: &mut PowerModeState,
    ) -> io::Result<i32> {
        let mut next = *state;
        // SAFETY: Obě repr(C) struktury mají ověřenou velikost a žijí po celé volání.
        let mode = unsafe { (self.power.choose_mode)(input, &mut next) };
        if !(1..=3).contains(&mode) {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "NativeCore vrátil neplatný power režim",
            ));
        }
        *state = next;
        Ok(mode)
    }

    pub(crate) fn power_mode_values(&self, mode: i32) -> io::Result<(i32, i32)> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        let values = unsafe { (self.power.mode_values)(mode) };
        if values < 0 {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "Neplatné EPP/Boost hodnoty",
            ));
        }
        Ok((values & 255, values >> 8))
    }

    pub(crate) fn power_ownership_original(
        &self,
        managed: bool,
        applied: i32,
        original: i32,
        current: i32,
        autonomous_epp: bool,
    ) -> io::Result<i32> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        Ok(unsafe {
            (self.power.ownership_original)(
                u8::from(managed),
                applied,
                original,
                current,
                u8::from(autonomous_epp),
            )
        })
    }

    pub(crate) fn power_observed_mode_commit(
        &self,
        changed: bool,
        confirmed: bool,
        same_plan: bool,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe {
            (self.power.observed_mode_commit)(
                u8::from(changed),
                u8::from(confirmed),
                u8::from(same_plan),
            )
        })
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají ABI politiky mutace."
    )]
    pub(crate) fn power_mutation_due(
        &self,
        epp_known: bool,
        current_epp: i32,
        desired_epp: i32,
        epp_enabled: bool,
        boost_known: bool,
        current_boost: i32,
        desired_boost: i32,
        boost_suppressed: bool,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe {
            (self.power.mutation_due)(
                u8::from(epp_known),
                current_epp,
                desired_epp,
                u8::from(epp_enabled),
                u8::from(boost_known),
                current_boost,
                desired_boost,
                u8::from(boost_suppressed),
            )
        })
    }

    pub(crate) fn power_refresh_due(
        &self,
        previous: i64,
        now: i64,
        frequency: i64,
        interval_ticks: i64,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe { (self.power.refresh_due)(previous, now, frequency, interval_ticks) })
    }

    pub(crate) fn power_wall_clock_due(
        &self,
        now: i64,
        previous: i64,
        interval_ticks: i64,
        force: bool,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe {
            (self.power.wall_clock_due)(now, previous, interval_ticks, u8::from(force))
        })
    }

    pub(crate) fn get_active_power_scheme(&self) -> io::Result<Option<PowerGuid>> {
        let mut value = PowerGuid {
            data1: 0,
            data2: 0,
            data3: 0,
            data4: [0; 8],
        };
        // SAFETY: Výstupní GUID má přesnou C ABI velikost a žije po celé volání.
        let result = unsafe { (self.power.get_active_scheme)(&mut value) };
        // The export forwards `PowerGetActiveScheme`, so its return value is an
        // HRESULT: zero means the GUID was written, anything else means it was
        // not. Windows always has an active scheme, so a success has no "absent"
        // reading; the managed reader tests the same `== 0`.
        if result == 0 {
            Ok(Some(value))
        } else {
            Err(io::Error::other(format!(
                "NativeCore vrátil aktivní power plán jako kód {result}"
            )))
        }
    }

    pub(crate) fn get_active_power_scheme_name(&self) -> io::Result<Option<String>> {
        let text = super::read_utf8_snapshot(|buffer, capacity| unsafe {
            (self.power.get_active_scheme_name)(buffer, capacity)
        })?;
        Ok((!text.trim().is_empty()).then_some(text))
    }

    pub(crate) fn set_active_power_scheme(&self, guid: &PowerGuid) -> io::Result<i32> {
        // SAFETY: GUID je platná repr(C) struktura po celé volání.
        //
        // `PowerSetActiveScheme` answers with an HRESULT, so the raw code is
        // returned for the caller to test against zero - the same contract as
        // `write_ac_power_value` and the managed reader. Reading it through
        // `verdict()` would report a successful activation as a refusal.
        Ok(unsafe { (self.power.set_active_scheme)(guid) })
    }

    /// Whether Windows still knows this scheme. It is the same enumeration
    /// `powercfg /list` reads, so a plan the user deleted is refused before the
    /// guard writes anything, instead of recreating values in an orphan key.
    pub(crate) fn has_power_scheme(&self, scheme: &PowerGuid) -> io::Result<bool> {
        let text = read_utf8_snapshot(|buffer, capacity| unsafe {
            (self.power.scheme_snapshot)(buffer, capacity)
        })?;
        // Windows nikdy nevypíše prázdný seznam: vlastní schémata existují vždy.
        // Prázdný výčet tedy znamená, že `PowerEnumerate` odmítl odpovědět už na
        // první položce, a „neznámý výčet" se nesmí tvářit jako „plán byl
        // smazán" – strážce by pak zapsal `reason=plan-missing` pro plán, který
        // je na místě.
        if text.trim().is_empty() {
            return Err(io::Error::other(
                "NativeCore nevrátil žádný power plán; výčet selhal",
            ));
        }
        Ok(text.lines().any(|row| {
            row.split('\t')
                .next()
                .and_then(|guid| PowerGuid::parse(guid).ok())
                .is_some_and(|found| &found == scheme)
        }))
    }

    pub(crate) fn read_ac_power_value(
        &self,
        scheme: &PowerGuid,
        subgroup: &PowerGuid,
        setting: &PowerGuid,
    ) -> io::Result<Option<u32>> {
        let mut value = 0;
        // SAFETY: Vstupní GUIDy a výstupní u32 žijí po celé volání.
        let result = unsafe { (self.power.read_ac_value)(scheme, subgroup, setting, &mut value) };
        // The same HRESULT contract as the active-scheme reader above: zero means
        // `value` holds the effective AC index. Only the two "no such value"
        // codes are absence - windows-rs folds them into 0x8007xxxx rather than
        // the bare Win32 numbers - and every other failure stays an error, so a
        // denied read can never be mistaken for an absent setting.
        const FILE_NOT_FOUND: i32 = 0x8007_0002_u32 as i32;
        const NOT_FOUND: i32 = 0x8007_0490_u32 as i32;
        match result {
            0 => Ok(Some(value)),
            FILE_NOT_FOUND | NOT_FOUND => Ok(None),
            _ => Err(io::Error::other(format!(
                "NativeCore vrátil AC power čtení jako kód {result}"
            ))),
        }
    }

    pub(crate) fn write_ac_power_value(
        &self,
        scheme: &PowerGuid,
        subgroup: &PowerGuid,
        setting: &PowerGuid,
        value: u32,
    ) -> io::Result<i32> {
        // SAFETY: Vstupní GUIDy mají přesné C ABI rozložení.
        Ok(unsafe { (self.power.write_ac_value)(scheme, subgroup, setting, value) })
    }

    pub(crate) fn read_foreground_identity(&self) -> io::Result<Option<ForegroundIdentity>> {
        let mut window = 0_isize;
        let mut process_id = 0_u32;
        // SAFETY: Oba výstupní ukazatele směřují na platné místní hodnoty.
        let result = unsafe { (self.power.read_foreground)(&mut window, &mut process_id) };
        if result == 0 {
            return Ok(None);
        }
        let pid = i32::try_from(process_id)
            .map_err(|_| io::Error::other("Přetékající foreground PID"))?;
        Ok(Some(ForegroundIdentity {
            window: window as i64,
            process_id: pid,
        }))
    }

    pub(crate) fn adaptive_idle_is_real(
        &self,
        cpu_percent: f64,
        user_input_idle: bool,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe { (self.power.adaptive_idle)(cpu_percent, u8::from(user_input_idle)) })
    }

    pub(crate) fn adaptive_scan_interval(
        &self,
        workload: i32,
        game_active: bool,
        cpu_percent: Option<f64>,
        user_away: bool,
    ) -> io::Result<i32> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        let value = unsafe {
            (self.power.scan_interval)(
                workload,
                u8::from(game_active),
                u8::from(cpu_percent.is_some()),
                cpu_percent.unwrap_or(0.0),
                u8::from(user_away),
            )
        };
        if matches!(value, 2 | 3 | 4 | 5 | 15) {
            Ok(value)
        } else {
            Err(io::Error::other("Neplatný adaptive scan interval"))
        }
    }

    pub(crate) fn adaptive_cpu_window_seconds(
        &self,
        previous: i64,
        current: i64,
        frequency: i64,
    ) -> io::Result<f64> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        let value = unsafe { (self.power.cpu_window_seconds)(previous, current, frequency) };
        if value.is_finite() {
            Ok(value)
        } else {
            Err(io::Error::other("Neplatné CPU okno"))
        }
    }

    pub(crate) fn adaptive_cpu_window_comparable(
        &self,
        previous: i64,
        current: i64,
        frequency: i64,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe { (self.power.cpu_window_comparable)(previous, current, frequency) })
    }

    pub(crate) fn adaptive_same_foreground(
        &self,
        before_window: i64,
        before_pid: i32,
        after_window: i64,
        after_pid: i32,
    ) -> io::Result<bool> {
        // SAFETY: Handle jsou hodnoty, nikoli dereferované ukazatele.
        verdict(unsafe {
            (self.power.same_foreground)(
                before_window as isize,
                before_pid,
                after_window as isize,
                after_pid,
            )
        })
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají ABI reuse politiky."
    )]
    pub(crate) fn adaptive_can_reuse(
        &self,
        last_ticks: i64,
        now_ticks: i64,
        interval_ticks: i64,
        previous_pid: i32,
        current_pid: i32,
        has_window: bool,
        previous_window: i64,
        current_window: i64,
    ) -> io::Result<bool> {
        // SAFETY: Handle jsou hodnoty, nikoli dereferované ukazatele.
        verdict(unsafe {
            (self.power.can_reuse)(
                last_ticks,
                now_ticks,
                interval_ticks,
                previous_pid,
                current_pid,
                u8::from(has_window),
                previous_window as isize,
                current_window as isize,
            )
        })
    }

    pub(crate) fn process_counter_comparable(
        &self,
        readable: bool,
        previous_seen: bool,
        previous_ticks: i64,
        current_ticks: i64,
        window_seconds: f64,
        logical: i32,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe {
            (self.power.comparable_counter)(
                u8::from(readable),
                u8::from(previous_seen),
                previous_ticks,
                current_ticks,
                window_seconds,
                logical,
            )
        })
    }

    pub(crate) fn process_foreground_coverage(
        &self,
        comparable: i32,
        process_count: i32,
        foreground_comparable: bool,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe {
            (self.power.foreground_coverage)(
                comparable,
                process_count,
                u8::from(foreground_comparable),
            )
        })
    }

    pub(crate) fn process_cpu_percent(
        &self,
        instances: i32,
        comparable: bool,
        consumed_seconds: f64,
        window_seconds: f64,
        logical: i32,
    ) -> io::Result<Option<f64>> {
        let mut value = 0.0;
        // SAFETY: Výstupní f64 žije po celé volání.
        let result = unsafe {
            (self.power.try_percent)(
                instances,
                u8::from(comparable),
                consumed_seconds,
                window_seconds,
                logical,
                &mut value,
            )
        };
        match result {
            0 => Ok(None),
            1 => Ok(Some(value)),
            _ => Err(io::Error::other("Neplatný process CPU percent")),
        }
    }

    pub(crate) fn classify_workload(
        &self,
        game_active: bool,
        real_idle: bool,
        foreground: Option<&str>,
        top_cpu_process: Option<&str>,
        top_cpu_percent: f64,
        total_load_percent: f64,
    ) -> io::Result<AiWorkloadClass> {
        let foreground = foreground
            .map(str::encode_utf16)
            .map(|text| text.chain(Some(0)).collect::<Vec<_>>());
        let top = top_cpu_process
            .map(str::encode_utf16)
            .map(|text| text.chain(Some(0)).collect::<Vec<_>>());
        // SAFETY: Oba UTF-16 buffery žijí po celé volání; null znamená absent value.
        let value = unsafe {
            (self.power.classify_workload)(
                u8::from(game_active),
                u8::from(real_idle),
                foreground.as_ref().map_or(std::ptr::null(), Vec::as_ptr),
                top.as_ref().map_or(std::ptr::null(), Vec::as_ptr),
                top_cpu_percent,
                total_load_percent,
            )
        };
        match value {
            0 => Ok(AiWorkloadClass::Unknown),
            1 => Ok(AiWorkloadClass::Idle),
            2 => Ok(AiWorkloadClass::Background),
            3 => Ok(AiWorkloadClass::Interactive),
            4 => Ok(AiWorkloadClass::Game),
            _ => Err(io::Error::other(
                "NativeCore vrátil neplatnou třídu workload",
            )),
        }
    }

    pub(crate) fn select_cpu_load(
        &self,
        hardware_percent: Option<f64>,
        process_percent: f64,
        representative_coverage: bool,
    ) -> io::Result<Option<(f64, AiCpuLoadSource)>> {
        let mut selected = 0.0;
        let mut source = 0_u8;
        // SAFETY: Oba výstupní ukazatele směřují na platné místní hodnoty.
        let result = unsafe {
            (self.power.cpu_load_select)(
                hardware_percent.unwrap_or(f64::NAN),
                process_percent,
                u8::from(representative_coverage),
                &mut selected,
                &mut source,
            )
        };
        if result == 0 {
            return Ok(None);
        }
        if result != 1 || !selected.is_finite() {
            return Err(io::Error::other("NativeCore vrátil neplatný CPU load"));
        }
        let source = match source {
            0 => AiCpuLoadSource::Unknown,
            1 => AiCpuLoadSource::Hardware,
            2 => AiCpuLoadSource::NativeProcesses,
            _ => {
                return Err(io::Error::other(
                    "NativeCore vrátil neplatný zdroj CPU load",
                ))
            }
        };
        Ok(Some((selected, source)))
    }

    pub(crate) fn smooth_cpu_load(
        &self,
        previous: f64,
        raw: f64,
        initialized: bool,
        previous_source: AiCpuLoadSource,
        current_source: AiCpuLoadSource,
    ) -> io::Result<f64> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        let value = unsafe {
            (self.power.cpu_load_smooth)(
                previous,
                raw,
                u8::from(initialized),
                source_code(previous_source),
                source_code(current_source),
            )
        };
        if !self.cpu_load_valid(value)? {
            return Err(io::Error::other(
                "NativeCore vrátil neplatné vyhlazení CPU load",
            ));
        }
        Ok(value)
    }

    pub(crate) fn cpu_load_valid(&self, value: f64) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe { (self.power.cpu_load_valid)(value) })
    }

    pub(crate) fn is_known_game(&self, name: Option<&str>) -> io::Result<bool> {
        let Some(name) = name else { return Ok(false) };
        let name = Some(str::encode_utf16(name).chain(Some(0)).collect::<Vec<_>>());
        let length = name
            .as_ref()
            .map_or(0, |value| value.len().saturating_sub(1));
        if length > 32_768 {
            return Ok(false);
        }
        // SAFETY: Buffer je UTF-16 s terminátorem; délka neobsahuje terminátor.
        verdict(unsafe {
            (self.power.known_game)(
                name.as_ref().map_or(std::ptr::null(), Vec::as_ptr),
                length as u32,
            )
        })
    }

    pub(crate) fn read_last_input_tick(&self) -> io::Result<Option<u32>> {
        let mut tick = 0_u32;
        // SAFETY: Výstupní ukazatel směřuje na platnou místní hodnotu.
        let result = unsafe { (self.power.last_input_tick)(&mut tick) };
        match result {
            0 => Ok(None),
            1 => Ok((tick != 0).then_some(tick)),
            _ => Err(io::Error::other("NativeCore nevrátil platný input tick")),
        }
    }

    pub(crate) fn input_idle_confirmed(
        &self,
        now: u32,
        last_input: u32,
        threshold_ms: f64,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe { (self.power.input_idle_confirmed)(now, last_input, threshold_ms) })
    }

    pub(crate) fn has_system_battery(&self) -> io::Result<bool> {
        let mut flag = 0_u8;
        // SAFETY: Export zapisuje jediný bajt do platné místní proměnné.
        let readable = unsafe { (self.power.system_power_status)(&mut flag) };
        match readable {
            0 => Err(io::Error::other(
                "NativeCore nečetl stav napájení; nelze rozlišit notebook od desktopu",
            )),
            1 if flag == 255 => Err(io::Error::other(
                "GetSystemPowerStatus vrací BatteryFlag 255, tedy neznámý stav",
            )),
            1 => Ok(flag != 128),
            _ => Err(io::Error::other("NativeCore nevrátil platný stav baterie")),
        }
    }

    pub(crate) fn cpu_architecture(&self, cpu: &str, vendor: &str) -> io::Result<Option<String>> {
        let cpu = cpu.encode_utf16().chain(Some(0)).collect::<Vec<_>>();
        let vendor = vendor.encode_utf16().chain(Some(0)).collect::<Vec<_>>();
        if cpu.len().saturating_sub(1) > 4_095 || vendor.len().saturating_sub(1) > 255 {
            return Ok(None);
        }
        // SAFETY: Oba vstupy jsou NUL-terminované UTF-16; export validuje délku i kapacitu.
        let result = unsafe {
            (self.power.cpu_architecture)(cpu.as_ptr(), vendor.as_ptr(), std::ptr::null_mut(), 0)
        };
        if result == -1 {
            return Ok(None);
        }
        let snapshot = read_utf8_snapshot(|buffer, capacity| unsafe {
            (self.power.cpu_architecture)(cpu.as_ptr(), vendor.as_ptr(), buffer, capacity)
        });
        match snapshot {
            Ok(value) => Ok(Some(value)),
            Err(error) if error.kind() == io::ErrorKind::NotFound => Ok(None),
            Err(error) => Err(error),
        }
    }

    pub(crate) fn create_workload_stabilizer(&self) -> io::Result<WorkloadStabilizer> {
        // SAFETY: Export vytváří a vrací vlastněný native handle.
        let handle = unsafe { (self.power.stabilizer_create)() };
        if handle <= 0 {
            return Err(io::Error::other(
                "NativeCore nevytvořil workload stabilizer",
            ));
        }
        Ok(WorkloadStabilizer {
            handle,
            destroy: self.power.stabilizer_destroy,
            update_distinct: self.power.stabilizer_update_distinct,
            reset: self.power.stabilizer_reset,
        })
    }
}

const fn source_code(source: AiCpuLoadSource) -> u8 {
    match source {
        AiCpuLoadSource::Unknown => 0,
        AiCpuLoadSource::Hardware => 1,
        AiCpuLoadSource::NativeProcesses => 2,
    }
}

pub struct WorkloadStabilizer {
    handle: isize,
    destroy: StabilizerDestroy,
    update_distinct: StabilizerUpdateDistinct,
    reset: StabilizerReset,
}

impl WorkloadStabilizer {
    pub(crate) fn update_distinct(
        &mut self,
        observed: i32,
        sample_ticks: i64,
    ) -> io::Result<crate::adaptive_power_types::WorkloadStabilizerSnapshot> {
        let mut snapshot = crate::adaptive_power_types::WorkloadStabilizerSnapshot {
            stable: 0,
            candidate: 0,
            votes: 0,
            last_observed_cpu_sample_ticks: 0,
        };
        // SAFETY: Handle vlastní tato instance a snapshot žije po celé volání.
        let result =
            unsafe { (self.update_distinct)(self.handle, observed, sample_ticks, &mut snapshot) };
        if result != 1 {
            return Err(io::Error::other(
                "Workload stabilizer odmítl distinct update",
            ));
        }
        Ok(snapshot)
    }

    pub(crate) fn reset(&mut self) -> io::Result<()> {
        // SAFETY: Handle vlastní tato instance.
        if unsafe { (self.reset)(self.handle) } == 1 {
            Ok(())
        } else {
            Err(io::Error::other("Workload stabilizer odmítl reset"))
        }
    }
}

impl Drop for WorkloadStabilizer {
    fn drop(&mut self) {
        // SAFETY: Handle vlastní tato instance a je uvolněn právě jednou.
        unsafe { (self.destroy)(self.handle) };
    }
}
