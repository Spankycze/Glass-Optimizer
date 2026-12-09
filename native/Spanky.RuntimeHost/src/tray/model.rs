use super::core::*;
use super::messages::*;
use super::visuals::*;
use super::*;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum TrayCommand {
    ToggleAuto65,
    FixedRpm(i32),
    OpenFans,
    RestartAgent,
    Exit,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum FanTrayState {
    #[default]
    Ok,
    Warning,
    Error,
}

#[derive(Clone, Debug)]
pub struct TrayUpdate {
    pub profile: FanProfile,
    pub cpu_temp_c: Option<f64>,
    pub rpms: [i32; 4],
    pub active: bool,
    pub state: FanTrayState,
    pub power_mode: String,
    pub game_active: bool,
    pub ai_enabled: bool,
    pub ai_anomaly_score: Option<i32>,
}

impl Default for TrayUpdate {
    fn default() -> Self {
        Self {
            profile: FanProfile::default(),
            cpu_temp_c: None,
            rpms: [-1; 4],
            active: false,
            state: FanTrayState::Ok,
            power_mode: "Balanced".to_owned(),
            game_active: false,
            ai_enabled: false,
            ai_anomaly_score: None,
        }
    }
}

pub struct TrayHandle {
    hwnd: isize,
    updates: Sender<TrayUpdate>,
    thread: Option<JoinHandle<()>>,
    stopped: bool,
}

impl TrayHandle {
    pub fn start(commands: Sender<TrayCommand>) -> io::Result<Self> {
        let (updates, updates_receiver) = mpsc::channel();
        let (ready_sender, ready_receiver) = mpsc::sync_channel(1);
        let abandoned = std::sync::Arc::new(AtomicBool::new(false));
        let thread_abandoned = std::sync::Arc::clone(&abandoned);

        let thread = thread::Builder::new()
            .name("Spankyho Fan Tray UI".to_owned())
            .spawn(move || {
                let created = catch_unwind(AssertUnwindSafe(|| {
                    TrayCore::new(commands, updates_receiver)
                }));
                let mut core = match created {
                    Ok(Ok(core)) => core,
                    Ok(Err(error)) => {
                        let _ = ready_sender.send(Err(error.to_string()));
                        return;
                    }
                    Err(_) => {
                        let _ =
                            ready_sender.send(Err("Fan tray initialization panicked.".to_owned()));
                        return;
                    }
                };

                if thread_abandoned.load(Ordering::Acquire) {
                    let pointer = core.as_mut() as *mut TrayCore;
                    // SAFETY: Boxed core je stále živý a vlastní vytvořené HWND.
                    unsafe { dispose_tray_core(pointer) };
                    return;
                }

                let hwnd = core.hwnd;
                if ready_sender.send(Ok(hwnd)).is_err() {
                    thread_abandoned.store(true, Ordering::Release);
                    let pointer = core.as_mut() as *mut TrayCore;
                    // SAFETY: Boxed core je stále živý a vlastní vytvořené HWND.
                    unsafe { dispose_tray_core(pointer) };
                    return;
                }

                let pointer = core.as_mut() as *mut TrayCore;
                // SAFETY: Ukazatel směřuje na živý Box po celou dobu message loopu.
                let result = catch_unwind(AssertUnwindSafe(|| unsafe { run_message_loop() }));
                // SAFETY: Core zůstává živý až po tomto závěrečném uvolnění.
                unsafe { dispose_tray_core(pointer) };

                match result {
                    Ok(Ok(())) => {}
                    Ok(Err(error)) => {
                        crate::logging::error(
                            "lianli",
                            "Fan tray message loop failed",
                            Some(&error),
                        );
                    }
                    Err(payload) => {
                        crate::logging::panic_report(
                            "lianli",
                            "Fan tray message loop panicked",
                            &payload,
                        );
                    }
                }
            })
            .map_err(io::Error::other)?;

        let hwnd = match ready_receiver.recv_timeout(Duration::from_secs(5)) {
            Ok(Ok(hwnd)) => hwnd,
            Ok(Err(message)) => {
                return Err(io::Error::other(message));
            }
            Err(RecvTimeoutError::Timeout) => {
                abandoned.store(true, Ordering::Release);
                return Err(io::Error::new(
                    io::ErrorKind::TimedOut,
                    "Fan tray initialization timed out.",
                ));
            }
            Err(RecvTimeoutError::Disconnected) => {
                return Err(io::Error::other(
                    "Fan tray thread exited before initialization completed.",
                ));
            }
        };

        Ok(Self {
            hwnd,
            updates,
            thread: Some(thread),
            stopped: false,
        })
    }

    pub fn update(&self, update: TrayUpdate) -> io::Result<()> {
        self.updates.send(update).map_err(io::Error::other)?;
        let posted = unsafe {
            // SAFETY: Handle drží owner HWND živé až do spojení vlákna.
            PostMessageW(self.hwnd, WM_TRAY_WAKE, 0, 0)
        };
        if posted == 0 {
            Err(io::Error::last_os_error())
        } else {
            Ok(())
        }
    }

    pub fn shutdown(mut self) -> io::Result<()> {
        self.request_stop();
        if let Some(thread) = self.thread.take() {
            thread.join().map_err(|payload| {
                io::Error::other(format!(
                    "Fan tray thread panicked: {}",
                    crate::logging::panic_detail_boxed(&payload)
                ))
            })?;
        }
        Ok(())
    }

    pub(super) fn request_stop(&mut self) {
        if self.stopped {
            return;
        }
        self.stopped = true;
        if self
            .thread
            .as_ref()
            .is_some_and(|thread| thread.is_finished())
        {
            return;
        }
        // SAFETY: Handle a owner vlákno zůstávají živé až do následného joinu.
        unsafe {
            let _ = PostMessageW(self.hwnd, WM_TRAY_SHUTDOWN, 0, 0);
        }
    }
}

impl Drop for TrayHandle {
    fn drop(&mut self) {
        self.request_stop();
        if let Some(thread) = self.thread.take() {
            let _ = thread.join();
        }
    }
}

pub fn open_fans() -> io::Result<()> {
    let executable = crate::paths::main_executable_path();
    if !executable.is_file() {
        return Err(io::Error::new(
            io::ErrorKind::NotFound,
            format!("Main executable not found: {}", executable.display()),
        ));
    }
    crate::process_runner::start_detached(executable)
}

pub fn format_fan_rpms(rpms: [i32; 4]) -> String {
    let active: Vec<i32> = rpms.into_iter().filter(|rpm| *rpm > 100).collect();
    if active.is_empty() {
        if rpms.iter().all(|rpm| *rpm < 0) {
            "RPM —".to_owned()
        } else {
            "RPM 0".to_owned()
        }
    } else {
        let values = active
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>()
            .join("/");
        format!("Fan {values} RPM")
    }
}

pub fn build_tooltip(update: &TrayUpdate) -> String {
    let cpu = update
        .cpu_temp_c
        .and_then(format_csharp_zero)
        .map(|temperature| format!("{temperature}°C"))
        .unwrap_or_else(|| "—°C".to_owned());
    let mut mode = if update.profile.cpu_temp_target_enabled {
        "AUTO65".to_owned()
    } else {
        update.power_mode.clone()
    };
    if update.game_active {
        mode.push_str(" • DIABLO PERF");
    }
    if update.ai_enabled {
        if let Some(score) = update.ai_anomaly_score.filter(|&score| score >= 55) {
            let _ = write!(mode, " • AI {score}");
        } else {
            mode.push_str(" • AI AUTO");
        }
    }
    format!("CPU {cpu} • {} • {mode}", format_fan_rpms(update.rpms))
}

pub fn clip_shell_tooltip(tooltip: &str) -> String {
    let mut clipped = String::new();
    let mut units = 0usize;
    for character in tooltip.chars() {
        let character_units = character.len_utf16();
        if units + character_units > 127 {
            break;
        }
        clipped.push(character);
        units += character_units;
    }
    clipped
}

pub(super) fn prepare_tray_display_text(tooltip: &str) -> (String, String) {
    let full = if tooltip.trim().is_empty() {
        "Spankyho Fan Agent".to_owned()
    } else {
        tooltip.trim().to_owned()
    };
    (clip_shell_tooltip(&full), full)
}

pub(super) fn format_csharp_zero(value: f64) -> Option<String> {
    if value.is_nan() {
        return Some(locale_string(LOCALE_SNAN, "NaN"));
    }
    if value == f64::INFINITY {
        return Some(locale_string(LOCALE_SPOSINFINITY, "Infinity"));
    }
    if value == f64::NEG_INFINITY {
        return Some(locale_string(LOCALE_SNEGINFINITY, "-Infinity"));
    }
    let decimal = locale_text(LOCALE_SDECIMAL);
    let thousand = locale_text(LOCALE_STHOUSAND);
    let negative_order = locale_text(LOCALE_INEGNUMBER);
    let negative_order = String::from_utf16_lossy(&negative_order)
        .trim_end_matches('\0')
        .parse::<u32>()
        .unwrap_or(1);
    let value_text = wide(&value.to_string());
    let format = NUMBERFMTW {
        NumDigits: 0,
        LeadingZero: 1,
        Grouping: 0,
        lpDecimalSep: PWSTR(decimal.as_ptr().cast_mut()),
        lpThousandSep: PWSTR(thousand.as_ptr().cast_mut()),
        NegativeOrder: negative_order,
    };
    // SAFETY: Všechny UTF-16 buffery jsou nulou ukončené a žijé po celé volání.
    let required = unsafe {
        GetNumberFormatEx(
            PCWSTR::null(),
            0,
            PCWSTR(value_text.as_ptr()),
            Some(&format),
            None,
        )
    };
    if required <= 0 {
        return None;
    }
    let mut output = vec![0u16; required as usize];
    // SAFETY: Výstupní buffer má vrácenou kapacitu včetně ukončovací nuly.
    let written = unsafe {
        GetNumberFormatEx(
            PCWSTR::null(),
            0,
            PCWSTR(value_text.as_ptr()),
            Some(&format),
            Some(&mut output),
        )
    };
    if written <= 0 || written as usize > output.len() {
        return None;
    }
    Some(String::from_utf16_lossy(&output[..written as usize - 1]).to_owned())
}

pub(super) fn locale_string(kind: u32, fallback: &str) -> String {
    let value = locale_text(kind);
    if value.is_empty() {
        return fallback.to_owned();
    }
    String::from_utf16_lossy(&value)
        .trim_end_matches('\0')
        .to_owned()
}

pub(super) fn locale_text(kind: u32) -> Vec<u16> {
    // SAFETY: NULL locale vybírá aktuální lokalitu a NULL buffer jen zjišťuje délku.
    let required = unsafe { GetLocaleInfoEx(PCWSTR::null(), kind, None) };
    if required <= 0 {
        return wide(if kind == LOCALE_SDECIMAL { "." } else { "" });
    }
    let mut output = vec![0u16; required as usize];
    // SAFETY: Buffer má právě vrácenou kapacitu včetně ukončovací nuly.
    let written = unsafe { GetLocaleInfoEx(PCWSTR::null(), kind, Some(&mut output)) };
    if written <= 0 || written as usize > output.len() {
        output.clear();
    } else {
        output.truncate(written as usize);
    }
    output
}
