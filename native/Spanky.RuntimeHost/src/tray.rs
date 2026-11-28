use std::cell::{Cell, RefCell};
use std::ffi::c_void;
use std::io;
use std::os::windows::ffi::OsStrExt;
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::path::{Path, PathBuf};
use std::ptr;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::mpsc::{self, Receiver, RecvTimeoutError, Sender};
use std::thread::{self, JoinHandle};
use std::time::{Duration, Instant};

use windows::core::{GUID, PCWSTR, PWSTR};
use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_SUCCESS, WIN32_ERROR,
};
use windows::Win32::Globalization::{
    CompareStringOrdinal, FindStringOrdinal, GetLocaleInfoEx, GetNumberFormatEx, CSTR_EQUAL,
    FIND_FROMSTART, LOCALE_INEGNUMBER, LOCALE_SDECIMAL, LOCALE_SNAN, LOCALE_SNEGINFINITY,
    LOCALE_SPOSINFINITY, LOCALE_STHOUSAND, NUMBERFMTW,
};
use windows::Win32::System::Environment::ExpandEnvironmentStringsW;
use windows::Win32::System::Registry::{
    RegCloseKey, RegDeleteTreeW, RegEnumKeyExW, RegOpenKeyExW, RegQueryValueExW, RegSetValueExW,
    HKEY, HKEY_CURRENT_USER, KEY_READ, KEY_WRITE, REG_DWORD, REG_EXPAND_SZ, REG_SZ, REG_VALUE_TYPE,
};

use crate::fan_profile::FanProfile;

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
                    Err(_) => {
                        crate::logging::error("lianli", "Fan tray message loop panicked", None);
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
            thread
                .join()
                .map_err(|_| io::Error::other("Fan tray thread panicked."))?;
        }
        Ok(())
    }

    fn request_stop(&mut self) {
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
        if update.ai_anomaly_score.is_some_and(|score| score >= 55) {
            mode.push_str(&format!(
                " • AI {}",
                update.ai_anomaly_score.unwrap_or_default()
            ));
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

fn prepare_tray_display_text(tooltip: &str) -> (String, String) {
    let full = if tooltip.trim().is_empty() {
        "Spankyho Fan Agent".to_owned()
    } else {
        tooltip.trim().to_owned()
    };
    (clip_shell_tooltip(&full), full)
}

fn format_csharp_zero(value: f64) -> Option<String> {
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

fn locale_string(kind: u32, fallback: &str) -> String {
    let value = locale_text(kind);
    if value.is_empty() {
        return fallback.to_owned();
    }
    String::from_utf16_lossy(&value)
        .trim_end_matches('\0')
        .to_owned()
}

fn locale_text(kind: u32) -> Vec<u16> {
    // SAFETY: NULL locale vybírá aktuální lokalitu a NULL buffer jen zjišťuje délku.
    let required = unsafe { GetLocaleInfoEx(PCWSTR::null(), kind, None) };
    if required <= 0 {
        return wide(if kind == LOCALE_SDECIMAL { "." } else { "" });
    }
    let mut output = vec![0u16; required as usize];
    // SAFETY: Buffer má právě vrácenou kapacitu včetně ukončovací nuly.
    let written = unsafe { GetLocaleInfoEx(PCWSTR::null(), kind, Some(&mut output)) };
    if written <= 0 || written as usize > output.len() {
        output.truncate(0);
    } else {
        output.truncate(written as usize);
    }
    output
}

struct TrayCore {
    hwnd: isize,
    commands: Sender<TrayCommand>,
    updates: Receiver<TrayUpdate>,
    latest: TrayUpdate,
    icons: TrayIconSet,
    original_wndproc: Option<WindowProc>,
    taskbar_created_message: u32,
    added: bool,
    shell_recovery_pending: bool,
    last_shell_failure: Instant,
    last_shell_failure_logged: Option<Instant>,
    last_notified_tooltip: Option<String>,
    last_notified_state: Option<FanTrayState>,
    last_notify: Option<Instant>,
    first_update_logged: bool,
    popup_tooltip: String,
    hover: HoverPopup,
    context_menu_active: Cell<bool>,
    last_open_click: Option<u64>,
    disposed: bool,
}

impl TrayCore {
    fn new(commands: Sender<TrayCommand>, updates: Receiver<TrayUpdate>) -> io::Result<Box<Self>> {
        let class_name = wide("STATIC");
        let window_name = wide("Spankyho Fan Agent");
        let icons = TrayIconSet::load();
        let hwnd = unsafe {
            // SAFETY: STATIC je systémová třída a všechny buffery žijé po celé volání.
            CreateWindowExW(
                0,
                class_name.as_ptr(),
                window_name.as_ptr(),
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                ptr::null_mut(),
            )
        };
        if hwnd == 0 {
            let mut icons = icons;
            icons.release();
            return Err(io::Error::last_os_error());
        }

        let mut core = Box::new(Self {
            hwnd,
            commands,
            updates,
            latest: TrayUpdate::default(),
            icons,
            original_wndproc: None,
            taskbar_created_message: 0,
            added: false,
            shell_recovery_pending: false,
            last_shell_failure: Instant::now(),
            last_shell_failure_logged: None,
            last_notified_tooltip: None,
            last_notified_state: None,
            last_notify: None,
            first_update_logged: false,
            popup_tooltip: build_tooltip(&TrayUpdate::default()),
            hover: HoverPopup::default(),
            context_menu_active: Cell::new(false),
            last_open_click: None,
            disposed: false,
        });
        let pointer = core.as_mut() as *mut TrayCore;

        // SAFETY: userdata se nastavuje na nově vytvořené, ještě nepodtříděné okno.
        unsafe {
            SetLastError(0);
        }
        let previous = unsafe {
            // SAFETY: userdata drží stabilní adresu boxovaného core.
            SetWindowLongPtrW(hwnd, GWLP_USERDATA, pointer as isize)
        };
        if previous == 0 {
            let error = io::Error::last_os_error();
            if error.raw_os_error() != Some(0) {
                // SAFETY: Boxed core je živý a vlastní okno.
                unsafe { dispose_tray_core(pointer) };
                return Err(error);
            }
        }

        let original = unsafe {
            // SAFETY: user32 volá callback pouze na owner vlákně tohoto okna.
            SetWindowLongPtrW(hwnd, GWLP_WNDPROC, window_proc as *const () as isize)
        };
        if original == 0 {
            let error = io::Error::last_os_error();
            // SAFETY: Boxed core je živý a vlastní okno.
            unsafe { dispose_tray_core(pointer) };
            return Err(error);
        }
        // SAFETY: Návratová hodnota je původní funkční ukazatel stejné šířky.
        core.original_wndproc = Some(unsafe { std::mem::transmute::<isize, WindowProc>(original) });
        core.taskbar_created_message = unsafe {
            // SAFETY: Název zprávy je nulou ukončený pro celé volání.
            RegisterWindowMessageW(wide("TaskbarCreated").as_ptr())
        };

        let tooltip = core.popup_tooltip.clone();
        core.added = core.add_icon(&tooltip, core.latest.state);
        core.shell_recovery_pending = !core.added;
        core.last_shell_failure = Instant::now();
        if !core.added {
            log_last_os_error("Fan tray icon registration failed");
            core.last_shell_failure_logged = Some(Instant::now());
        }
        Ok(core)
    }

    fn drain_updates(&mut self) {
        loop {
            match self.updates.try_recv() {
                Ok(update) => self.apply_update(update),
                Err(mpsc::TryRecvError::Empty | mpsc::TryRecvError::Disconnected) => return,
            }
        }
    }

    fn apply_update(&mut self, update: TrayUpdate) {
        let tooltip = build_tooltip(&update);
        let (shell_text, popup_text) = prepare_tray_display_text(&tooltip);
        let previous_popup_text = self.popup_tooltip.clone();
        let previous_state = self.latest.state;
        self.latest = update;
        self.popup_tooltip = popup_text;
        if self.hover.visible
            && (previous_state != self.latest.state || previous_popup_text != self.popup_tooltip)
        {
            self.queue_hover_refresh();
        }

        let now = Instant::now();
        if self.shell_recovery_pending {
            if now.saturating_duration_since(self.last_shell_failure) >= Duration::from_secs(15) {
                self.recover_icon(&shell_text);
            }
            return;
        }
        if !self.added {
            self.recover_icon(&shell_text);
            return;
        }
        if !self.should_notify(&shell_text, now) {
            return;
        }
        if self.modify_icon(&shell_text, self.latest.state) {
            self.mark_notified(shell_text, now);
        } else {
            self.recover_icon(&shell_text);
        }
    }

    fn should_notify(&self, tooltip: &str, now: Instant) -> bool {
        let Some(last_notify) = self.last_notify else {
            return true;
        };
        let elapsed = now.saturating_duration_since(last_notify);
        if self.last_notified_state != Some(self.latest.state) {
            return true;
        }
        if self.last_notified_tooltip.as_deref() != Some(tooltip) {
            elapsed >= Duration::from_secs(5)
        } else {
            elapsed >= Duration::from_secs(45)
        }
    }

    fn mark_notified(&mut self, tooltip: String, now: Instant) {
        self.last_notified_tooltip = Some(tooltip);
        self.last_notified_state = Some(self.latest.state);
        self.last_notify = Some(now);
        if !self.first_update_logged {
            self.first_update_logged = true;
            crate::logging::info(
                "lianli",
                format!(
                    "FAN_TRAY_READY tooltip={}",
                    self.last_notified_tooltip.as_deref().unwrap_or_default()
                ),
            );
        }
    }

    fn recover_icon(&mut self, tooltip: &str) {
        let state = self.latest.state;
        let readded = self.add_icon(tooltip, state);
        let recovered = readded || (self.added && self.modify_icon(tooltip, state));
        if recovered {
            self.added = true;
            self.shell_recovery_pending = false;
            self.mark_notified(tooltip.to_owned(), Instant::now());
            return;
        }

        self.shell_recovery_pending = true;
        self.last_shell_failure = Instant::now();
        if self.last_shell_failure_logged.is_none_or(|last| {
            Instant::now().saturating_duration_since(last) >= Duration::from_secs(60)
        }) {
            log_last_os_error("Fan tray icon recovery failed");
            self.last_shell_failure_logged = Some(Instant::now());
        }
    }

    fn reregister_after_explorer_restart(&mut self) {
        let tooltip = self.popup_tooltip.clone();
        self.added = self.add_icon(&tooltip, self.latest.state);
        if self.added {
            self.shell_recovery_pending = false;
            self.last_notified_tooltip = None;
        } else {
            self.shell_recovery_pending = true;
            self.last_shell_failure = Instant::now()
                .checked_sub(Duration::from_secs(15))
                .unwrap_or_else(Instant::now);
        }
        self.hide_hover_popup();
        self.hover.failure_logged = false;
        self.hover.failure_at = None;
    }

    fn notify_data(&self, tooltip: &str, state: FanTrayState) -> NotifyIconDataW {
        let clipped = clip_shell_tooltip(tooltip);
        let icon = self.icons.for_state(state);
        let mut data = NotifyIconDataW {
            cb_size: std::mem::size_of::<NotifyIconDataW>() as u32,
            h_wnd: self.hwnd,
            u_id: TRAY_ICON_ID,
            u_flags: NIF_MESSAGE | NIF_TIP | if icon != 0 { NIF_ICON } else { 0 },
            u_callback_message: WM_APP_TRAY,
            h_icon: icon,
            ..Default::default()
        };
        for (destination, character) in data.sz_tip.iter_mut().zip(clipped.encode_utf16()) {
            *destination = character;
        }
        data
    }

    fn add_icon(&self, tooltip: &str, state: FanTrayState) -> bool {
        let mut data = self.notify_data(tooltip, state);
        // SAFETY: NotifyIconDataW a cbSize odpovídají x64 shell ABI.
        unsafe {
            if Shell_NotifyIconW(NIM_ADD, &mut data) == 0 {
                return false;
            }
            data.u_timeout_or_version = NOTIFY_ICON_VERSION_4;
            let _ = Shell_NotifyIconW(NIM_SETVERSION, &mut data);
        }
        true
    }

    fn modify_icon(&self, tooltip: &str, state: FanTrayState) -> bool {
        let mut data = self.notify_data(tooltip, state);
        // SAFETY: NotifyIconDataW a cbSize odpovídají x64 shell ABI.
        unsafe { Shell_NotifyIconW(NIM_MODIFY, &mut data) != 0 }
    }

    fn delete_icon(&self) {
        let mut data = self.notify_data("Spankyho Fan Agent", self.latest.state);
        // SAFETY: Okno a ikony jsou ještě platné během závěrečného uvolnění.
        unsafe {
            let _ = Shell_NotifyIconW(NIM_DELETE, &mut data);
        }
    }

    fn handle_window_message(&mut self, message: u32, w_param: usize, l_param: isize) -> isize {
        if message == WM_TRAY_WAKE {
            self.drain_updates();
            return 0;
        }
        if self.taskbar_created_message != 0 && message == self.taskbar_created_message {
            self.reregister_after_explorer_restart();
            return 0;
        }
        if needs_hover_reposition(message) {
            self.hide_hover_popup();
        }
        if message == WM_APP_TRAY {
            return self.handle_tray_callback(l_param);
        }

        if let Some(original) = self.original_wndproc {
            // SAFETY: original je uložená procedura STATIC okna.
            unsafe { CallWindowProcW(Some(original), self.hwnd, message, w_param, l_param) }
        } else {
            // SAFETY: DefWindowProcW přijímá platné HWND a parametry zprávy.
            unsafe { DefWindowProcW(self.hwnd, message, w_param, l_param) }
        }
    }

    fn handle_tray_callback(&mut self, l_param: isize) -> isize {
        let event = l_param as u32 & 0xFFFF;
        if self.context_menu_active.get()
            && matches!(
                event,
                WM_LBUTTONUP | WM_LBUTTONDBLCLK | NIN_POPUPOPEN | WM_MOUSEMOVE
            )
        {
            return 0;
        }

        if matches!(event, WM_CONTEXTMENU | WM_RBUTTONUP) {
            if self.context_menu_active.get() {
                return 0;
            }
            self.context_menu_active.set(true);
            let result = catch_unwind(AssertUnwindSafe(|| {
                self.hide_hover_popup();
                self.show_context_menu()
            }));
            self.context_menu_active.set(false);
            match result {
                Ok(Ok(Some(command))) => self.send_command(command),
                Ok(Ok(None)) => {}
                Ok(Err(error)) => log_error("Fan tray context menu unavailable", &error),
                Err(_) => log_error(
                    "Fan tray context menu panicked",
                    &io::Error::other("Native context menu tracking failed."),
                ),
            }
            return 0;
        }

        if matches!(event, WM_LBUTTONUP | WM_LBUTTONDBLCLK) {
            self.hide_hover_popup();
            let now = unsafe {
                // SAFETY: GetTickCount64 nemá parametry ani požadavky na životnost.
                GetTickCount64()
            };
            let double_click_ms = unsafe {
                // SAFETY: GetDoubleClickTime nemá parametry ani požadavky na životnost.
                GetDoubleClickTime()
            };
            if should_queue_open_click(self.last_open_click, now, double_click_ms) {
                self.last_open_click = Some(now);
                self.send_command(TrayCommand::OpenFans);
            }
            return 0;
        }

        if matches!(event, NIN_POPUPOPEN | WM_MOUSEMOVE) {
            self.try_show_hover_popup();
            return 0;
        }
        if event == NIN_POPUPCLOSE {
            self.hide_hover_popup();
            return 0;
        }
        0
    }

    fn send_command(&self, command: TrayCommand) {
        if let Err(error) = self.commands.send(command) {
            log_error("Fan tray command channel is closed", &error);
        }
    }

    fn show_context_menu(&mut self) -> io::Result<Option<TrayCommand>> {
        let menu = unsafe {
            // SAFETY: CreatePopupMenu vrací menu vlastněné tímto vláknem.
            CreatePopupMenu()
        };
        if menu == 0 {
            return Err(io::Error::last_os_error());
        }
        let menu = MenuGuard(menu);

        let profile = FanProfile::load(crate::paths::fan_profile_path()).unwrap_or_default();
        if self.latest.active {
            let flags = MF_STRING
                | if profile.cpu_temp_target_enabled {
                    MF_CHECKED
                } else {
                    0
                };
            append_menu_item(menu.0, flags, CMD_AUTO65, Some("AUTO 65 °C (min 1620 RPM)"))?;
            append_menu_item(menu.0, MF_SEPARATOR, 0, None)?;
            append_menu_item(menu.0, MF_STRING, CMD_700, Some("700 RPM"))?;
            append_menu_item(menu.0, MF_STRING, CMD_1100, Some("1100 RPM"))?;
            append_menu_item(menu.0, MF_STRING, CMD_1620, Some("1620 RPM"))?;
            append_menu_item(menu.0, MF_STRING, CMD_2100, Some("2100 RPM"))?;
            append_menu_item(menu.0, MF_SEPARATOR, 0, None)?;
            append_menu_item(
                menu.0,
                MF_STRING,
                CMD_OPEN_FANS,
                Some("Otevřít Ventilátory"),
            )?;
        } else {
            append_menu_item(
                menu.0,
                MF_STRING | MF_DISABLED,
                0,
                Some("Ventilátory: Lian Li SL-Infinity nenalezeny"),
            )?;
        }
        append_menu_item(menu.0, MF_STRING, CMD_RESTART, Some("Restart Fan Agentu"))?;

        let Some((x, y)) = self.context_menu_point() else {
            return Ok(None);
        };
        // SAFETY: SetForegroundWindow ovlivní pouze skryté okno tray.
        unsafe {
            let _ = SetForegroundWindow(self.hwnd);
        }
        let selected = unsafe {
            // SAFETY: Menu je platné a TrackPopupMenuEx běží na owner vlákně.
            TrackPopupMenuEx(
                menu.0,
                TPM_RIGHTBUTTON | TPM_RETURNCMD,
                x,
                y,
                self.hwnd,
                ptr::null(),
            )
        };
        // SAFETY: WM_NULL po tracku rozlušťní stale menu stav na platném HWND.
        unsafe {
            let _ = PostMessageW(self.hwnd, WM_NULL, 0, 0);
        }
        Ok(menu_command(selected))
    }

    fn context_menu_point(&self) -> Option<(i32, i32)> {
        let mut point = Point::default();
        let cursor_succeeded = unsafe {
            // SAFETY: point je platný výstupní parametr po celé volání.
            GetCursorPos(&mut point)
        };
        if cursor_succeeded != 0 {
            return Some((point.x, point.y));
        }

        let identifier = NotifyIconIdentifier {
            cb_size: std::mem::size_of::<NotifyIconIdentifier>() as u32,
            h_wnd: self.hwnd,
            u_id: TRAY_ICON_ID,
            ..Default::default()
        };
        let mut rectangle = Rect::default();
        let status = unsafe {
            // SAFETY: Obě struktury jsou platné výstupy Shell_NotifyIconGetRect.
            Shell_NotifyIconGetRect(&identifier, &mut rectangle)
        };
        if status == 0 && has_usable_hover_anchor(rectangle) {
            return Some(hover_anchor_center(rectangle));
        }
        None
    }

    fn try_show_hover_popup(&mut self) {
        if self.hover.failure_logged
            && self.hover.failure_at.is_some_and(|failed| {
                Instant::now().saturating_duration_since(failed) < Duration::from_secs(60)
            })
        {
            return;
        }
        self.hover.failure_logged = false;
        if let Err(error) = self.show_hover_popup() {
            self.record_hover_failure("Fan tray hover popup unavailable", Some(&error));
        }
    }

    fn show_hover_popup(&mut self) -> io::Result<()> {
        if !self.added {
            return Ok(());
        }
        if self.hover.window == 0 {
            self.create_hover_popup()?;
        }
        if self.hover.visible {
            return Ok(());
        }

        let identifier = NotifyIconIdentifier {
            cb_size: std::mem::size_of::<NotifyIconIdentifier>() as u32,
            h_wnd: self.hwnd,
            u_id: TRAY_ICON_ID,
            ..Default::default()
        };
        let mut anchor = Rect::default();
        let shell_status = unsafe {
            // SAFETY: Identifier i rect jsou platné výstupy Shell_NotifyIconGetRect.
            Shell_NotifyIconGetRect(&identifier, &mut anchor)
        };
        if shell_status != 0 || !has_usable_hover_anchor(anchor) {
            let mut mouse = Point::default();
            let cursor_status = unsafe {
                // SAFETY: mouse je platný výstup GetCursorPos.
                GetCursorPos(&mut mouse)
            };
            if cursor_status == 0 || !can_make_hover_cursor_anchor(mouse.x, mouse.y) {
                return Ok(());
            }
            anchor = Rect {
                left: mouse.x,
                top: mouse.y,
                right: mouse.x + 16,
                bottom: mouse.y + 16,
            };
        }

        let center = hover_anchor_center(anchor);
        let monitor = unsafe {
            // SAFETY: MonitorFromPoint přijímá hodnotu POINT a konstantní flag.
            MonitorFromPoint(
                Point {
                    x: center.0,
                    y: center.1,
                },
                MONITOR_DEFAULT_NEAREST,
            )
        };
        if monitor == 0 {
            return Ok(());
        }
        let mut info = MonitorInfo {
            cb_size: std::mem::size_of::<MonitorInfo>() as u32,
            ..Default::default()
        };
        let info_status = unsafe {
            // SAFETY: info je platná výstupní MONITORINFOW po celé volání.
            GetMonitorInfoW(monitor, &mut info)
        };
        if info_status == 0 || !has_usable_hover_work_area(info.rc_work) {
            return Ok(());
        }

        let mut dpi = unsafe {
            // SAFETY: GetDpiForWindow přijímá platné owner HWND.
            GetDpiForWindow(self.hwnd)
        }
        .clamp(96, 288) as i32;
        let mut dpi_x = 0u32;
        let mut dpi_y = 0u32;
        let dpi_status = unsafe {
            // SAFETY: Monitor a oba DPI výstupy jsou platné pro celé volání.
            GetDpiForMonitor(monitor, 0, &mut dpi_x, &mut dpi_y)
        };
        if dpi_status == 0 {
            dpi = dpi_x.clamp(96, 288) as i32;
        }
        let work_width = (i64::from(info.rc_work.right) - i64::from(info.rc_work.left))
            .clamp(1, i64::from(i32::MAX)) as i32;
        let work_height = (i64::from(info.rc_work.bottom) - i64::from(info.rc_work.top))
            .clamp(1, i64::from(i32::MAX)) as i32;
        let (width, height) = calculate_hover_size(dpi, work_width, work_height);
        let (x, y) = calculate_hover_position(anchor, info.rc_work, width, height);

        let radius = (18.0 * f64::from(width) / 480.0).round_ties_even().max(4.0) as i32;
        let region = unsafe {
            // SAFETY: CreateRoundRectRgn nepřijímá ukazatele a rozměry jsou omezené.
            CreateRoundRectRgn(0, 0, width + 1, height + 1, radius, radius)
        };
        if region == 0 {
            return Err(io::Error::other(
                "Unable to create rounded tray popup clipping region.",
            ));
        }
        let mut region = GdiObjectGuard::new(region);
        let region_status = unsafe {
            // SAFETY: Okno i region jsou platné; při úspěchu region převezme okno.
            SetWindowRgn(self.hover.window, region.handle, 0)
        };
        if region_status == 0 {
            return Err(io::Error::other(
                "Unable to apply rounded tray popup clipping region.",
            ));
        }
        region.disarm();

        let positioned = unsafe {
            // SAFETY: HWND je platné a HWND_TOPMOST je předdefinovaný ukazatel -1.
            SetWindowPos(
                self.hover.window,
                -1,
                x,
                y,
                width,
                height,
                SWP_NOACTIVATE | SWP_SHOWWINDOW,
            )
        };
        if positioned == 0 {
            return Err(io::Error::last_os_error());
        }
        self.hover.visible = true;
        let invalidated = unsafe {
            // SAFETY: Platné HWND, NULL rect a false erase odpovídají API.
            InvalidateRect(self.hover.window, ptr::null(), 0)
        };
        if invalidated == 0 {
            self.hover.visible = false;
            return Err(io::Error::last_os_error());
        }
        Ok(())
    }

    fn hide_hover_popup(&mut self) {
        if self.hover.window != 0 && self.hover.visible {
            // SAFETY: ShowWindow přijímá platné HWND během jeho životnosti.
            unsafe {
                let _ = ShowWindow(self.hover.window, SW_HIDE);
            }
        }
        self.hover.visible = false;
        self.hover.refresh_generation = self.hover.refresh_generation.wrapping_add(1);
        if self.hover.refresh_generation == 0 {
            self.hover.refresh_generation = self.hover.refresh_generation.wrapping_add(1);
        }
        self.hover.refresh_queued = 0;
    }

    fn create_hover_popup(&mut self) -> io::Result<()> {
        let class_name = wide("STATIC");
        let window_name = wide("Glass Optimizer — Tray");
        let window = unsafe {
            // SAFETY: STATIC je systémová třída a řetězce žijé po celé volání.
            CreateWindowExW(
                WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_LAYERED,
                class_name.as_ptr(),
                window_name.as_ptr(),
                WS_POPUP,
                0,
                0,
                480,
                220,
                self.hwnd,
                0,
                0,
                ptr::null_mut(),
            )
        };
        if window == 0 {
            return Err(io::Error::last_os_error());
        }

        let pointer = self as *mut TrayCore;
        // SAFETY: userdata se nastavuje na nově vytvořené, ještě nepodtříděné okno.
        unsafe {
            SetLastError(0);
        }
        let previous = unsafe {
            // SAFETY: userdata drží stabilní adresu boxovaného core.
            SetWindowLongPtrW(window, GWLP_USERDATA, pointer as isize)
        };
        if previous == 0 {
            let error = io::Error::last_os_error();
            if error.raw_os_error() != Some(0) {
                // SAFETY: Okno ještě není podtříděné a nemá přivlastněné prostředky.
                unsafe {
                    let _ = DestroyWindow(window);
                }
                return Err(error);
            }
        }

        let original = unsafe {
            // SAFETY: user32 volá callback pouze na owner vlákně tohoto okna.
            SetWindowLongPtrW(
                window,
                GWLP_WNDPROC,
                popup_window_proc as *const () as isize,
            )
        };
        if original == 0 {
            let error = io::Error::last_os_error();
            // SAFETY: Okno je platné a podtřídění se nepodařilo.
            unsafe {
                let _ = SetWindowLongPtrW(window, GWLP_USERDATA, 0);
                let _ = DestroyWindow(window);
            }
            return Err(error);
        }
        self.hover.window = window;
        // SAFETY: Návratová hodnota je původní funkční ukazatel stejné šířky.
        self.hover.original_wndproc =
            Some(unsafe { std::mem::transmute::<isize, WindowProc>(original) });

        if !apply_verified_hover_alpha(window, TRAY_GLASS_OPACITY) {
            let error = io::Error::last_os_error();
            self.dispose_hover_popup();
            return Err(error);
        }
        Ok(())
    }

    fn queue_hover_refresh(&mut self) {
        if self.hover.window == 0 || !self.hover.visible {
            return;
        }
        let generation = self.hover.refresh_generation;
        if generation == 0 || self.hover.refresh_queued != 0 {
            return;
        }
        self.hover.refresh_queued = generation;
        let posted = unsafe {
            // SAFETY: Platné HWND dostane token aktuální hover generace.
            PostMessageW(self.hover.window, WM_POPUP_REFRESH, generation as usize, 0)
        };
        if posted == 0 && self.hover.refresh_queued == generation {
            self.hover.refresh_queued = 0;
        }
    }

    fn handle_popup_message(
        &mut self,
        hwnd: isize,
        message: u32,
        w_param: usize,
        l_param: isize,
    ) -> isize {
        if needs_hover_reposition(message) {
            self.hide_hover_popup();
            if message == WM_DPICHANGED {
                return 0;
            }
        }
        if message == WM_POPUP_REFRESH {
            let generation = w_param as u32 as i32;
            if generation != 0 && self.hover.refresh_queued == generation {
                self.hover.refresh_queued = 0;
                if self.hover.visible {
                    // SAFETY: Platné HWND, NULL rect a false erase odpovídají API.
                    unsafe {
                        let _ = InvalidateRect(hwnd, ptr::null(), 0);
                    }
                }
            }
            return 0;
        }
        if message == WM_NCHITTEST {
            return HTTRANSPARENT as isize;
        }
        if message == WM_ERASEBKGND {
            return 1;
        }
        if message == WM_PAINT {
            if let Err(_) = catch_unwind(AssertUnwindSafe(|| self.draw_hover_popup(hwnd))) {
                self.record_hover_failure("Fan tray hover paint failed", None);
            }
            return 0;
        }
        if let Some(original) = self.hover.original_wndproc {
            // SAFETY: original je uložená procedura STATIC okna.
            unsafe { CallWindowProcW(Some(original), hwnd, message, w_param, l_param) }
        } else {
            // SAFETY: DefWindowProcW přijímá platné HWND a parametry zprávy.
            unsafe { DefWindowProcW(hwnd, message, w_param, l_param) }
        }
    }

    fn record_hover_failure(&mut self, message: &str, error: Option<&dyn std::error::Error>) {
        self.hover.failure_logged = true;
        self.hover.failure_at = Some(Instant::now());
        self.hide_hover_popup();
        if let Some(error) = error {
            log_error(message, error);
        } else {
            crate::logging::error("lianli", message, None);
        }
    }

    fn ensure_hover_fonts(&mut self, width: i32) -> io::Result<()> {
        if self.hover.font_width == width
            && self.hover.header_font != 0
            && self.hover.body_font != 0
        {
            return Ok(());
        }
        self.release_hover_fonts();
        let scale = f64::from(width) / 480.0;
        let face_name = wide("Segoe UI");
        let header = unsafe {
            // SAFETY: Název fontu je nulou ukončený a scalované rozměry jsou konečné.
            CreateFontW(
                -((19.0 * scale).round_ties_even() as i32),
                0,
                0,
                0,
                700,
                0,
                0,
                0,
                1,
                0,
                0,
                5,
                0,
                face_name.as_ptr(),
            )
        };
        let body = unsafe {
            // SAFETY: Název fontu je nulou ukončený a scalované rozměry jsou konečné.
            CreateFontW(
                -((15.0 * scale).round_ties_even() as i32),
                0,
                0,
                0,
                400,
                0,
                0,
                0,
                1,
                0,
                0,
                5,
                0,
                face_name.as_ptr(),
            )
        };
        self.hover.header_font = header;
        self.hover.body_font = body;
        if header == 0 || body == 0 {
            self.release_hover_fonts();
            return Err(io::Error::other("Unable to create Segoe UI tray fonts."));
        }
        self.hover.font_width = width;
        Ok(())
    }

    fn release_hover_fonts(&mut self) {
        if self.hover.header_font != 0 {
            // SAFETY: Font vlastní pouze tento hover a není již vybrán v DC.
            unsafe {
                let _ = DeleteObject(self.hover.header_font);
            }
        }
        if self.hover.body_font != 0 {
            // SAFETY: Font vlastní pouze tento hover a není již vybrán v DC.
            unsafe {
                let _ = DeleteObject(self.hover.body_font);
            }
        }
        self.hover.header_font = 0;
        self.hover.body_font = 0;
        self.hover.font_width = 0;
    }

    fn draw_hover_popup(&mut self, hwnd: isize) -> io::Result<()> {
        let mut session = PaintSession::begin(hwnd)?;
        let mut bounds = Rect::default();
        let bounds_status = unsafe {
            // SAFETY: bounds je platný výstup GetClientRect.
            GetClientRect(hwnd, &mut bounds)
        };
        if bounds_status == 0 {
            return Err(io::Error::last_os_error());
        }
        let width = (i64::from(bounds.right) - i64::from(bounds.left)).max(1) as i32;
        let height = (i64::from(bounds.bottom) - i64::from(bounds.top)).max(1) as i32;
        let has_buffer = session.create_buffer(width, height)?;
        self.ensure_hover_fonts(width)?;
        paint_hover_card(
            session.target_dc(),
            width,
            height,
            &self.popup_tooltip,
            self.latest.state,
            self.hover.header_font,
            self.hover.body_font,
        )?;
        if has_buffer {
            let copied = unsafe {
                // SAFETY: Oba DC jsou platné, buffer je vybrán a rop je SRCCOPY.
                BitBlt(
                    session.paint.hdc,
                    0,
                    0,
                    width,
                    height,
                    session.buffer_dc,
                    0,
                    0,
                    SRCCOPY,
                )
            };
            if copied == 0 {
                return Err(io::Error::last_os_error());
            }
        }
        Ok(())
    }

    fn dispose_hover_popup(&mut self) {
        self.hide_hover_popup();
        if self.hover.window != 0 {
            if let Some(original) = self.hover.original_wndproc.take() {
                // SAFETY: Obnovení procedury probíhá před znišením platného HWND.
                unsafe {
                    let _ = SetWindowLongPtrW(
                        self.hover.window,
                        GWLP_WNDPROC,
                        original as usize as isize,
                    );
                }
            }
            // SAFETY: userdata se maže před DestroyWindow, které může volat procedury.
            unsafe {
                let _ = SetWindowLongPtrW(self.hover.window, GWLP_USERDATA, 0);
                let _ = DestroyWindow(self.hover.window);
            }
            self.hover.window = 0;
        }
        self.release_hover_fonts();
        self.hover.failure_logged = false;
        self.hover.failure_at = None;
    }

    fn dispose(&mut self) {
        if self.disposed {
            return;
        }
        self.disposed = true;
        self.dispose_hover_popup();
        if self.added {
            self.delete_icon();
            self.added = false;
        }
        if let Some(original) = self.original_wndproc.take() {
            // SAFETY: Procedura se obnovuje na platném owner HWND.
            unsafe {
                let _ = SetWindowLongPtrW(self.hwnd, GWLP_WNDPROC, original as usize as isize);
            }
        }
        // SAFETY: userdata se maže před zničením owner HWND.
        unsafe {
            let _ = SetWindowLongPtrW(self.hwnd, GWLP_USERDATA, 0);
        }
        self.icons.release();
        // SAFETY: Owner HWND je platný a ještě nebyl zničen.
        unsafe {
            let _ = DestroyWindow(self.hwnd);
        }
    }
}

#[derive(Default)]
struct HoverPopup {
    window: isize,
    original_wndproc: Option<WindowProc>,
    header_font: isize,
    body_font: isize,
    font_width: i32,
    visible: bool,
    failure_logged: bool,
    failure_at: Option<Instant>,
    refresh_generation: i32,
    refresh_queued: i32,
}

struct TrayIconSet {
    app: TrayIcon,
    warning: TrayIcon,
    error: TrayIcon,
}

impl TrayIconSet {
    fn load() -> Self {
        let size = tray_icon_size();
        let runtime_base = crate::paths::executable_directory();
        let main_base = crate::paths::main_executable_path()
            .parent()
            .map(Path::to_path_buf)
            .filter(|path| !path.as_os_str().is_empty())
            .unwrap_or_else(|| runtime_base.clone());
        let app = load_first_branded_icon(
            &[
                main_base.join("Assets").join("App.ico"),
                runtime_base.join("Assets").join("App.ico"),
                main_base.join("App.ico"),
                runtime_base.join("App.ico"),
            ],
            size,
        )
        .unwrap_or_else(|| TrayIcon {
            handle: unsafe {
                // SAFETY: NULL instance a IDI_APPLICATION vybírají sdílenou stock ikonu.
                LoadIconW(0, IDI_APPLICATION as *const u16)
            },
            owned: false,
        });
        let warning = load_first_branded_icon(
            &[
                main_base.join("Assets").join("TrayWarning.ico"),
                runtime_base.join("Assets").join("TrayWarning.ico"),
            ],
            size,
        )
        .unwrap_or_else(|| TrayIcon {
            handle: unsafe {
                // SAFETY: NULL instance a IDI_WARNING vybírají sdílenou stock ikonu.
                LoadIconW(0, IDI_WARNING as *const u16)
            },
            owned: false,
        });
        let error = load_first_branded_icon(
            &[
                main_base.join("Assets").join("TrayError.ico"),
                runtime_base.join("Assets").join("TrayError.ico"),
            ],
            size,
        )
        .unwrap_or_else(|| TrayIcon {
            handle: unsafe {
                // SAFETY: NULL instance a IDI_ERROR vybírají sdílenou stock ikonu.
                LoadIconW(0, IDI_ERROR as *const u16)
            },
            owned: false,
        });
        Self {
            app,
            warning,
            error,
        }
    }

    fn for_state(&self, state: FanTrayState) -> isize {
        match state {
            FanTrayState::Warning if self.warning.handle != 0 => self.warning.handle,
            FanTrayState::Error if self.error.handle != 0 => self.error.handle,
            _ => self.app.handle,
        }
    }

    fn release(&mut self) {
        self.app.release();
        self.warning.release();
        self.error.release();
    }
}

struct TrayIcon {
    handle: isize,
    owned: bool,
}

impl TrayIcon {
    fn release(&mut self) {
        if self.owned && self.handle != 0 {
            // SAFETY: owned=true znamená HICON vytvořený LoadImageW.
            unsafe {
                if DestroyIcon(self.handle) == 0 {
                    log_last_os_error("Fan tray icon cleanup failed");
                }
            }
        }
        self.handle = 0;
        self.owned = false;
    }
}

fn tray_icon_size() -> i32 {
    let dpi = unsafe {
        // SAFETY: GetDpiForSystem nemá parametry ani požadavky na životnost.
        GetDpiForSystem()
    };
    select_tray_icon_size(dpi)
}

fn select_tray_icon_size(system_dpi: u32) -> i32 {
    let dpi = system_dpi.clamp(96, u32::MAX) as f64;
    ((dpi * 16.0 / 96.0).round_ties_even() as i32).clamp(16, 48)
}

fn load_first_branded_icon(paths: &[PathBuf], size: i32) -> Option<TrayIcon> {
    paths.iter().find_map(|path| load_branded_icon(path, size))
}

fn load_branded_icon(path: &Path, size: i32) -> Option<TrayIcon> {
    if !path.is_file() {
        return None;
    }
    let path = wide_path(path);
    let handle = unsafe {
        // SAFETY: Cesta je nulou ukončená a výstup patří tomu, kdo LoadImageW zavolal.
        LoadImageW(0, path.as_ptr(), IMAGE_ICON, size, size, LR_LOADFROMFILE)
    };
    if handle == 0 {
        None
    } else {
        Some(TrayIcon {
            handle,
            owned: true,
        })
    }
}

struct MenuGuard(isize);

impl Drop for MenuGuard {
    fn drop(&mut self) {
        if self.0 != 0 {
            // SAFETY: Guard výhradně vlastní menu z CreatePopupMenu.
            unsafe {
                let _ = DestroyMenu(self.0);
            }
        }
    }
}

struct GdiObjectGuard {
    handle: isize,
    owned: bool,
}

impl GdiObjectGuard {
    fn new(handle: isize) -> Self {
        Self {
            handle,
            owned: true,
        }
    }

    fn disarm(&mut self) {
        self.owned = false;
    }
}

impl Drop for GdiObjectGuard {
    fn drop(&mut self) {
        if self.owned && self.handle != 0 {
            // SAFETY: Guard výhradně vlastní GDI objekt, který ještě nebyl předán OS.
            unsafe {
                let _ = DeleteObject(self.handle);
            }
        }
    }
}

struct PaintSession {
    hwnd: isize,
    paint: PaintStruct,
    buffer_dc: isize,
    buffer_bitmap: isize,
    old_bitmap: isize,
    buffer_selected: bool,
}

impl PaintSession {
    fn begin(hwnd: isize) -> io::Result<Self> {
        let mut paint = PaintStruct::default();
        let paint_dc = unsafe {
            // SAFETY: paint je platná výstupní PAINTSTRUCT pro celé BeginPaint.
            BeginPaint(hwnd, &mut paint)
        };
        if paint_dc == 0 {
            return Err(io::Error::other("Unable to begin tray popup paint."));
        }
        Ok(Self {
            hwnd,
            paint: PaintStruct {
                hdc: paint_dc,
                ..paint
            },
            buffer_dc: 0,
            buffer_bitmap: 0,
            old_bitmap: 0,
            buffer_selected: false,
        })
    }

    fn create_buffer(&mut self, width: i32, height: i32) -> io::Result<bool> {
        let dc = unsafe {
            // SAFETY: Paint DC je platný pro celé volání.
            CreateCompatibleDC(self.paint.hdc)
        };
        if dc == 0 {
            return Ok(false);
        }
        self.buffer_dc = dc;
        let bitmap = unsafe {
            // SAFETY: Paint DC je platný a rozměry klienta jsou kladné.
            CreateCompatibleBitmap(self.paint.hdc, width, height)
        };
        if bitmap == 0 {
            return Ok(false);
        }
        self.buffer_bitmap = bitmap;
        let old = unsafe {
            // SAFETY: DC i bitmap patří této paint session.
            SelectObject(self.buffer_dc, bitmap)
        };
        if old == 0 || old == -1 {
            return Ok(false);
        }
        self.old_bitmap = old;
        self.buffer_selected = true;
        Ok(true)
    }

    fn target_dc(&self) -> isize {
        if self.buffer_selected {
            self.buffer_dc
        } else {
            self.paint.hdc
        }
    }
}

impl Drop for PaintSession {
    fn drop(&mut self) {
        // SAFETY: Session uvolňuje pouze vlastní DC, bitmap a párování BeginPaint.
        unsafe {
            if self.buffer_selected && self.old_bitmap != 0 && self.old_bitmap != -1 {
                let _ = SelectObject(self.buffer_dc, self.old_bitmap);
            }
            if self.buffer_bitmap != 0 {
                let _ = DeleteObject(self.buffer_bitmap);
            }
            if self.buffer_dc != 0 {
                let _ = DeleteDC(self.buffer_dc);
            }
            let _ = EndPaint(self.hwnd, &self.paint);
        }
    }
}

fn paint_hover_card(
    dc: isize,
    width: i32,
    height: i32,
    tooltip: &str,
    state: FanTrayState,
    header_font: isize,
    body_font: isize,
) -> io::Result<()> {
    let scale = f64::from(width) / 480.0;
    let px = |value: f64| (value * scale).round_ties_even() as i32;
    let accent = hover_status_accent(state);
    fill(dc, 0, 0, width, height, rgb(24, 24, 24))?;
    fill_rounded(
        dc,
        px(16.0),
        px(18.0),
        width - px(16.0),
        height - px(18.0),
        px(8.0),
        rgb(64, 64, 64),
    )?;
    fill_rounded(
        dc,
        px(17.0),
        px(19.0),
        width - px(17.0),
        height - px(19.0),
        px(8.0),
        rgb(32, 32, 32),
    )?;
    // SAFETY: SetBkMode přijímá platný DC a konstantu TRANSPARENT.
    unsafe {
        let _ = SetBkMode(dc, 1);
    }

    let text = |value: &str,
                x: f64,
                top: f64,
                right: f64,
                size: f64,
                color: u32,
                bold: bool|
     -> io::Result<()> {
        let font = if bold { header_font } else { body_font };
        let mut value = wide(value);
        let old = unsafe {
            // SAFETY: Font patří hover session a DC je platný.
            SelectObject(dc, font)
        };
        if old == 0 || old == -1 {
            return Err(io::Error::other("Unable to select tray popup font."));
        }
        let mut rect = Rect {
            left: px(x),
            top: px(top),
            right: px(right),
            bottom: px(top + size),
        };
        // SAFETY: Text, rect i DC žijé po celé DrawTextW.
        unsafe {
            let _ = SetTextColor(dc, color);
            let _ = DrawTextW(
                dc,
                value.as_mut_ptr(),
                -1,
                &mut rect,
                DT_SINGLELINE | DT_VCENTER | DT_END_ELLIPSIS | DT_NOPREFIX,
            );
            let _ = SelectObject(dc, old);
        }
        Ok(())
    };

    let parts: Vec<&str> = tooltip
        .split('•')
        .map(str::trim)
        .filter(|part| !part.is_empty())
        .collect();
    text(
        "Teplota CPU",
        46.0,
        42.0,
        150.0,
        24.0,
        rgb(206, 206, 206),
        false,
    )?;
    text(
        format_cpu_tray_value(parts.first().copied()),
        160.0,
        42.0,
        300.0,
        24.0,
        rgb(255, 255, 255),
        true,
    )?;

    let fan_text = parts.get(1).copied().unwrap_or("RPM —");
    let fan_speeds = parse_fan_rpm_values(fan_text);
    text(
        "FAN · RPM",
        318.0,
        42.0,
        438.0,
        24.0,
        rgb(206, 206, 206),
        false,
    )?;
    if let Some(speeds) = fan_speeds {
        for (index, speed) in speeds.iter().enumerate() {
            text(
                speed,
                318.0,
                70.0 + index as f64 * 22.0,
                438.0,
                22.0,
                rgb(255, 255, 255),
                true,
            )?;
        }
    } else {
        text(
            "Nedostupné",
            318.0,
            70.0,
            438.0,
            26.0,
            rgb(255, 255, 255),
            false,
        )?;
        text(
            "Bez odečtu",
            318.0,
            100.0,
            438.0,
            22.0,
            rgb(206, 206, 206),
            false,
        )?;
    }

    let mode = parts.get(2).copied().unwrap_or("AUTO");
    let mut ai = "—";
    let mut activity = String::new();
    for part in parts.iter().skip(3) {
        if ai == "—" && strip_prefix_ignore_ascii_case(part, "AI ").is_some() {
            ai = &part[3..];
        } else if activity.is_empty() {
            activity.push_str(part);
        } else {
            activity.push_str(" · ");
            activity.push_str(part);
        }
    }
    text("Režim", 46.0, 78.0, 150.0, 24.0, rgb(206, 206, 206), false)?;
    text(mode, 160.0, 78.0, 300.0, 24.0, rgb(255, 255, 255), true)?;
    text("AI", 46.0, 114.0, 150.0, 24.0, rgb(206, 206, 206), false)?;
    text(ai, 160.0, 114.0, 300.0, 24.0, rgb(255, 255, 255), true)?;
    let status = match state {
        FanTrayState::Error => "Chyba",
        FanTrayState::Warning => "Varování",
        FanTrayState::Ok => "V pořádku",
    };
    let status = if activity.is_empty() {
        status.to_owned()
    } else {
        format!("{status} · {activity}")
    };
    fill(
        dc,
        px(44.0),
        px(164.0),
        px(436.0),
        px(164.0) + px(1.0).max(1),
        rgb(56, 56, 56),
    )?;
    fill_rounded(
        dc,
        px(44.0),
        px(180.0),
        px(52.0),
        px(188.0),
        px(4.0),
        accent,
    )?;
    text(&status, 64.0, 172.0, 438.0, 24.0, rgb(238, 238, 238), false)?;
    Ok(())
}

fn fill(dc: isize, left: i32, top: i32, right: i32, bottom: i32, color: u32) -> io::Result<()> {
    let brush = unsafe {
        // SAFETY: CreateSolidBrush přijímá pouze COLORREF hodnotu.
        CreateSolidBrush(color)
    };
    if brush == 0 {
        return Err(io::Error::other("Unable to create tray solid brush."));
    }
    let _brush = GdiObjectGuard::new(brush);
    let rect = Rect {
        left,
        top,
        right,
        bottom,
    };
    // SAFETY: DC, rect a brush jsou platné po celé FillRect.
    unsafe {
        let _ = FillRect(dc, &rect, brush);
    }
    Ok(())
}

fn fill_rounded(
    dc: isize,
    left: i32,
    top: i32,
    right: i32,
    bottom: i32,
    corner: i32,
    color: u32,
) -> io::Result<()> {
    let region = unsafe {
        // SAFETY: CreateRoundRectRgn přijímá jen souřadnice a rozmět elips.
        CreateRoundRectRgn(left, top, right, bottom, corner, corner)
    };
    if region == 0 {
        return fill(dc, left, top, right, bottom, color);
    }
    let _region = GdiObjectGuard::new(region);
    let brush = unsafe {
        // SAFETY: CreateSolidBrush přijímá pouze COLORREF hodnotu.
        CreateSolidBrush(color)
    };
    if brush == 0 {
        return Err(io::Error::other("Unable to create tray rounded brush."));
    }
    let _brush = GdiObjectGuard::new(brush);
    // SAFETY: DC, region a brush jsou platné po celé FillRgn.
    unsafe {
        let _ = FillRgn(dc, region, brush);
    }
    Ok(())
}

fn format_cpu_tray_value(raw: Option<&str>) -> &str {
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

fn parse_fan_rpm_values(fan_text: &str) -> Option<Vec<&str>> {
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

fn strip_prefix_ignore_ascii_case<'a>(value: &'a str, prefix: &str) -> Option<&'a str> {
    let head = value.get(..prefix.len())?;
    if head.eq_ignore_ascii_case(prefix) {
        Some(&value[prefix.len()..])
    } else {
        None
    }
}

fn strip_suffix_ignore_ascii_case<'a>(value: &'a str, suffix: &str) -> Option<&'a str> {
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

fn rgb(red: u8, green: u8, blue: u8) -> u32 {
    u32::from(red) | (u32::from(green) << 8) | (u32::from(blue) << 16)
}

fn hover_status_accent(state: FanTrayState) -> u32 {
    match state {
        FanTrayState::Error => rgb(251, 130, 133),
        FanTrayState::Warning => rgb(248, 192, 96),
        FanTrayState::Ok => rgb(94, 181, 255),
    }
}

fn has_usable_hover_anchor(rect: Rect) -> bool {
    rect.right > rect.left && rect.bottom > rect.top
}

fn hover_anchor_center(rect: Rect) -> (i32, i32) {
    let x = (i64::from(rect.left) + (i64::from(rect.right) - i64::from(rect.left)) / 2)
        .clamp(i64::from(i32::MIN), i64::from(i32::MAX)) as i32;
    let y = (i64::from(rect.top) + (i64::from(rect.bottom) - i64::from(rect.top)) / 2)
        .clamp(i64::from(i32::MIN), i64::from(i32::MAX)) as i32;
    (x, y)
}

fn can_make_hover_cursor_anchor(x: i32, y: i32) -> bool {
    x <= i32::MAX - 16 && y <= i32::MAX - 16
}

fn has_usable_hover_work_area(rect: Rect) -> bool {
    i64::from(rect.right) - i64::from(rect.left) >= 12
        && i64::from(rect.bottom) - i64::from(rect.top) >= 12
}

fn calculate_hover_size(dpi: i32, work_width: i32, work_height: i32) -> (i32, i32) {
    let dpi_scale = f64::from(dpi.clamp(96, 288)) / 96.0;
    let available_width = (f64::from(work_width) - 10.0).max(1.0);
    let available_height = (f64::from(work_height) - 10.0).max(1.0);
    let scale = dpi_scale
        .min(available_width / 480.0)
        .min(available_height / 220.0);
    (
        ((480.0 * scale).floor() as i32).max(1),
        ((220.0 * scale).floor() as i32).max(1),
    )
}

fn calculate_hover_position(anchor: Rect, work: Rect, width: i32, height: i32) -> (i32, i32) {
    const GAP: i64 = 10;
    const MARGIN: i64 = 5;
    let center = hover_anchor_center(anchor);
    let mut x = i64::from(center.0) - i64::from(width / 2);
    let mut y = i64::from(anchor.top) - i64::from(height) - GAP;
    if i64::from(anchor.right) <= i64::from(work.left) {
        x = i64::from(anchor.right) + GAP;
        y = i64::from(center.1) - i64::from(height / 2);
    } else if i64::from(anchor.left) >= i64::from(work.right) {
        x = i64::from(anchor.left) - i64::from(width) - GAP;
        y = i64::from(center.1) - i64::from(height / 2);
    } else if i64::from(anchor.bottom) <= i64::from(work.top) {
        y = i64::from(anchor.bottom) + GAP;
    } else if y < i64::from(work.top) + MARGIN {
        y = i64::from(anchor.bottom) + GAP;
    }

    let min_x = (i64::from(work.left) + MARGIN).clamp(i64::from(i32::MIN), i64::from(i32::MAX));
    let min_y = (i64::from(work.top) + MARGIN).clamp(i64::from(i32::MIN), i64::from(i32::MAX));
    let max_x = (min_x.max(i64::from(work.right) - i64::from(width) - MARGIN))
        .clamp(i64::from(i32::MIN), i64::from(i32::MAX));
    let max_y = (min_y.max(i64::from(work.bottom) - i64::from(height) - MARGIN))
        .clamp(i64::from(i32::MIN), i64::from(i32::MAX));
    (x.clamp(min_x, max_x) as i32, y.clamp(min_y, max_y) as i32)
}

fn needs_hover_reposition(message: u32) -> bool {
    matches!(message, WM_DISPLAYCHANGE | WM_SETTINGCHANGE | WM_DPICHANGED)
}

fn apply_verified_hover_alpha(hwnd: isize, opacity: u8) -> bool {
    let applied = unsafe {
        // SAFETY: HWND je platné a alpha/flag odpovídají layered window API.
        SetLayeredWindowAttributes(hwnd, 0, opacity, LWA_ALPHA)
    };
    if applied == 0 {
        return false;
    }
    let mut alpha = 0u8;
    let mut flags = 0u32;
    let read = unsafe {
        // SAFETY: Oba výstupy jsou platné po celé GetLayeredWindowAttributes.
        GetLayeredWindowAttributes(hwnd, ptr::null_mut(), &mut alpha, &mut flags)
    };
    read != 0 && alpha == opacity && flags & LWA_ALPHA != 0
}

fn append_menu_item(menu: isize, flags: u32, command: u32, text: Option<&str>) -> io::Result<()> {
    let text = text.map(wide);
    let text_pointer = text
        .as_deref()
        .map_or(ptr::null::<u16>(), |value| value.as_ptr());
    let appended = unsafe {
        // SAFETY: Menu je platné a text je nulou ukončený, případně NULL pro separator.
        AppendMenuW(menu, flags, command as usize, text_pointer)
    };
    if appended == 0 {
        Err(io::Error::last_os_error())
    } else {
        Ok(())
    }
}

fn menu_command(selected: u32) -> Option<TrayCommand> {
    match selected {
        CMD_AUTO65 => Some(TrayCommand::ToggleAuto65),
        CMD_700 => Some(TrayCommand::FixedRpm(700)),
        CMD_1100 => Some(TrayCommand::FixedRpm(1100)),
        CMD_1620 => Some(TrayCommand::FixedRpm(1620)),
        CMD_2100 => Some(TrayCommand::FixedRpm(2100)),
        CMD_OPEN_FANS => Some(TrayCommand::OpenFans),
        CMD_RESTART => Some(TrayCommand::RestartAgent),
        _ => None,
    }
}

fn should_queue_open_click(last_click: Option<u64>, now: u64, double_click_ms: u32) -> bool {
    let interval = if (1..=5000).contains(&double_click_ms) {
        u64::from(double_click_ms)
    } else {
        500
    };
    last_click.is_none_or(|last| now.wrapping_sub(last) >= interval)
}

/// Přenos C# `TryPromoteSelfIcon`. Výhradně volat po explicitním bezpečnostním rozhodnutí.
/// Tato funkce mění HKCU `NotifyIconSettings`; tray runtime ji sám nikdy nevolá.
pub fn try_promote_self_icon() {
    match catch_unwind(AssertUnwindSafe(promote_self_icon)) {
        Ok(Ok(())) => {}
        Ok(Err(error)) => log_error("Tray icon promotion failed", &error),
        Err(_) => log_error(
            "Tray icon promotion failed",
            &io::Error::other("Native tray icon promotion panicked."),
        ),
    }
}

fn promote_self_icon() -> io::Result<()> {
    let subkey = wide(r"Control Panel\NotifyIconSettings");
    let mut root = HKEY::default();
    let status = unsafe {
        // SAFETY: Subkey je nulou ukončený a root je platný výstup.
        RegOpenKeyExW(
            HKEY_CURRENT_USER,
            PCWSTR(subkey.as_ptr()),
            None,
            KEY_READ | KEY_WRITE,
            &mut root,
        )
    };
    if status == ERROR_FILE_NOT_FOUND {
        return Ok(());
    }
    if status != ERROR_SUCCESS {
        return Err(io::Error::from_raw_os_error(status.0 as i32));
    }
    let root = RegistryKeyGuard(root);
    let executable = std::env::current_exe()
        .ok()
        .and_then(|path| path.to_str().map(str::to_owned))
        .unwrap_or_default();
    let mut stale = Vec::new();

    for name in registry_subkeys(root.0)? {
        let name_text = wide(&name);
        let mut key = HKEY::default();
        let status = unsafe {
            // SAFETY: Název i výstupní handle jsou platné pro celé volání.
            RegOpenKeyExW(
                root.0,
                PCWSTR(name_text.as_ptr()),
                None,
                KEY_READ | KEY_WRITE,
                &mut key,
            )
        };
        if status != ERROR_SUCCESS {
            continue;
        }
        let key = RegistryKeyGuard(key);
        let path = registry_string(key.0, "ExecutablePath")?.unwrap_or_default();
        let tooltip = registry_string(key.0, "InitialTooltip")?.unwrap_or_default();
        let ours = contains_ignore_case(&path, "SpankyhoOptimizer")
            || contains_ignore_case(&tooltip, "Spankyho Fan");
        if !ours {
            continue;
        }
        if !executable.trim().is_empty() && equals_ignore_case(&path, &executable) {
            let value_name = wide("IsPromoted");
            let value = 1u32.to_le_bytes();
            let status = unsafe {
                // SAFETY: Handle, název i čtyřbajtová DWORD data jsou platné.
                RegSetValueExW(
                    key.0,
                    PCWSTR(value_name.as_ptr()),
                    None,
                    REG_DWORD,
                    Some(value.as_slice()),
                )
            };
            if status != ERROR_SUCCESS {
                return Err(io::Error::from_raw_os_error(status.0 as i32));
            }
        } else if !path.trim().is_empty() && contains_ignore_case(&path, "SpankyhoOptimizer") {
            stale.push(name);
        }
    }

    for name in stale {
        let name = wide(&name);
        // SAFETY: Root i nulou ukončený název jsou platné; absence klíče je ignorována.
        unsafe {
            let _ = RegDeleteTreeW(root.0, PCWSTR(name.as_ptr()));
        }
    }
    Ok(())
}

fn registry_subkeys(root: HKEY) -> io::Result<Vec<String>> {
    let mut names = Vec::new();
    let mut index = 0u32;
    loop {
        let mut buffer = vec![0u16; 256];
        let mut length = buffer.len() as u32;
        let status = unsafe {
            // SAFETY: Root, buffer a délka jsou platné po celé enumeraci.
            RegEnumKeyExW(
                root,
                index,
                Some(PWSTR(buffer.as_mut_ptr())),
                &mut length,
                None,
                None,
                None,
                None,
            )
        };
        if status == WIN32_ERROR(259) {
            break;
        }
        if status == ERROR_MORE_DATA {
            index += 1;
            continue;
        }
        if status != ERROR_SUCCESS {
            return Err(io::Error::from_raw_os_error(status.0 as i32));
        }
        names.push(String::from_utf16_lossy(&buffer[..length as usize]).to_owned());
        index += 1;
    }
    Ok(names)
}

fn registry_string(key: HKEY, name: &str) -> io::Result<Option<String>> {
    let name = wide(name);
    let mut value_type = REG_VALUE_TYPE(0);
    let mut size = 0u32;
    let status = unsafe {
        // SAFETY: Název je nulou ukončený a výstupy typu/velikosti jsou platné.
        RegQueryValueExW(
            key,
            PCWSTR(name.as_ptr()),
            None,
            Some(&mut value_type),
            None,
            Some(&mut size),
        )
    };
    if status == ERROR_FILE_NOT_FOUND {
        return Ok(None);
    }
    if status != ERROR_SUCCESS {
        return Err(io::Error::from_raw_os_error(status.0 as i32));
    }
    if value_type != REG_SZ && value_type != REG_EXPAND_SZ {
        return Ok(None);
    }
    if size == 0 {
        return Ok(Some(String::new()));
    }
    let mut data = vec![0u8; size as usize];
    let status = unsafe {
        // SAFETY: Buffer odpovídá dotazované velikosti a všechny výstupy jsou platné.
        RegQueryValueExW(
            key,
            PCWSTR(name.as_ptr()),
            None,
            Some(&mut value_type),
            Some(data.as_mut_ptr()),
            Some(&mut size),
        )
    };
    if status != ERROR_SUCCESS {
        return Err(io::Error::from_raw_os_error(status.0 as i32));
    }
    data.truncate(size as usize);
    if data.len() % 2 != 0 {
        data.pop();
    }
    let mut units: Vec<u16> = data
        .chunks_exact(2)
        .map(|chunk| u16::from_le_bytes([chunk[0], chunk[1]]))
        .collect();
    while units.last() == Some(&0) {
        units.pop();
    }
    let text = String::from_utf16_lossy(&units).to_owned();
    if value_type == REG_EXPAND_SZ {
        Ok(Some(expand_environment(&text)))
    } else {
        Ok(Some(text))
    }
}

fn expand_environment(value: &str) -> String {
    let source = wide(value);
    // SAFETY: Zdroj je nulou ukončený a NULL výstup jen zjišťuje požadovanou délku.
    let required = unsafe { ExpandEnvironmentStringsW(PCWSTR(source.as_ptr()), None) };
    if required == 0 {
        return value.to_owned();
    }
    let mut output = vec![0u16; required as usize];
    // SAFETY: Výstupní buffer má vrácenou kapacitu včetně ukončovací nuly.
    let written = unsafe { ExpandEnvironmentStringsW(PCWSTR(source.as_ptr()), Some(&mut output)) };
    if written == 0 || written as usize > output.len() {
        return value.to_owned();
    }
    String::from_utf16_lossy(&output[..written as usize - 1]).to_owned()
}

struct RegistryKeyGuard(HKEY);

impl Drop for RegistryKeyGuard {
    fn drop(&mut self) {
        // SAFETY: Guard výhradně vlastní otevřený registrový handle.
        unsafe {
            let _ = RegCloseKey(self.0);
        }
    }
}

fn contains_ignore_case(source: &str, value: &str) -> bool {
    let source: Vec<u16> = source.encode_utf16().collect();
    let value: Vec<u16> = value.encode_utf16().collect();
    // SAFETY: Oba UTF-16 slice žijé po celé porovnání.
    unsafe { FindStringOrdinal(FIND_FROMSTART, &source, &value, true) >= 0 }
}

fn equals_ignore_case(left: &str, right: &str) -> bool {
    let left: Vec<u16> = left.encode_utf16().collect();
    let right: Vec<u16> = right.encode_utf16().collect();
    // SAFETY: Oba UTF-16 slice žijé po celé porovnání.
    unsafe { CompareStringOrdinal(&left, &right, true) == CSTR_EQUAL }
}

fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

fn wide_path(path: &Path) -> Vec<u16> {
    path.as_os_str()
        .encode_wide()
        .chain(std::iter::once(0))
        .collect()
}

fn log_last_os_error(message: &str) {
    let error = io::Error::last_os_error();
    log_error(message, &error);
}

fn log_error(message: &str, error: &dyn std::error::Error) {
    crate::logging::error("lianli", message, Some(error));
}

unsafe fn run_message_loop() -> io::Result<()> {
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

unsafe fn dispose_tray_core(core: *mut TrayCore) {
    if core.is_null() {
        return;
    }
    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        // SAFETY: Ukazatel pochází z živého Box<TrayCore> a teardown běží jednou.
        (*core).dispose();
    }));
    if result.is_err() {
        let _ = catch_unwind(AssertUnwindSafe(|| {
            crate::logging::error("lianli", "Fan tray cleanup panicked", None);
        }));
    }
    // SAFETY: WM_QUIT musí dostat owner vlákno; opakované zaslání je neškodné.
    unsafe {
        PostQuitMessage(0);
    }
}

unsafe extern "system" fn window_proc(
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
        Err(_) => {
            let _ = catch_unwind(AssertUnwindSafe(|| {
                crate::logging::error("lianli", "Fan tray window procedure panicked", None);
            }));
            0
        }
    }
}

unsafe extern "system" fn popup_window_proc(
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

#[derive(Clone, Copy)]
struct DeferredTrayMessage {
    message: u32,
    w_param: usize,
    l_param: isize,
}

fn defer_nested_tray_message(hwnd: isize, message: u32, w_param: usize, l_param: isize) {
    let core = unsafe {
        // SAFETY: userdata je čten jen jako ukazatel během platného callbacku.
        GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *const TrayCore
    };
    let taskbar_message = if core.is_null() {
        0
    } else {
        // SAFETY: Pole je Copy a thread je synchronně uvnitř vlastního WndProc.
        unsafe { ptr::addr_of!((*core).taskbar_created_message).read() }
    };
    let shell_close = message == WM_APP_TRAY && (l_param as u32 & 0xFFFF) == NIN_POPUPCLOSE;
    if shell_close
        || message == WM_TRAY_WAKE
        || needs_hover_reposition(message)
        || (taskbar_message != 0 && message == taskbar_message)
    {
        DEFERRED_TRAY_MESSAGES.with(|messages| {
            if let Ok(mut messages) = messages.try_borrow_mut() {
                if messages.len() < 64 {
                    messages.push(DeferredTrayMessage {
                        message,
                        w_param,
                        l_param,
                    });
                }
            }
        });
    }
}

fn process_deferred_tray_messages(hwnd: isize) {
    let messages = DEFERRED_TRAY_MESSAGES.with(|messages| {
        messages
            .try_borrow_mut()
            .map(|mut messages| std::mem::take(&mut *messages))
            .unwrap_or_default()
    });
    let core = unsafe {
        // SAFETY: userdata je čten jen jako ukazatel během platného callbacku.
        GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *mut TrayCore
    };
    if core.is_null() {
        return;
    }
    for message in messages {
        let result = catch_unwind(AssertUnwindSafe(|| unsafe {
            // SAFETY: Core je živý a žádný další WndProc neběží během tohoto zpracování.
            (*core).handle_window_message(message.message, message.w_param, message.l_param)
        }));
        if result.is_err() {
            let _ = catch_unwind(AssertUnwindSafe(|| {
                crate::logging::error("lianli", "Deferred fan tray callback panicked", None);
            }));
        }
    }
}

thread_local! {
    static WNDPROC_ACTIVE: Cell<bool> = const { Cell::new(false) };
    static DEFERRED_TRAY_MESSAGES: RefCell<Vec<DeferredTrayMessage>> = const { RefCell::new(Vec::new()) };
}

struct WndProcActiveGuard;

impl Drop for WndProcActiveGuard {
    fn drop(&mut self) {
        let _ = WNDPROC_ACTIVE.try_with(|active| active.set(false));
    }
}

type WindowProc =
    unsafe extern "system" fn(hwnd: isize, message: u32, w_param: usize, l_param: isize) -> isize;

#[repr(C)]
struct NotifyIconDataW {
    cb_size: u32,
    h_wnd: isize,
    u_id: u32,
    u_flags: u32,
    u_callback_message: u32,
    h_icon: isize,
    sz_tip: [u16; 128],
    dw_state: u32,
    dw_state_mask: u32,
    sz_info: [u16; 256],
    u_timeout_or_version: u32,
    sz_info_title: [u16; 64],
    dw_info_flags: u32,
    guid_item: GUID,
    h_balloon_icon: isize,
}

impl Default for NotifyIconDataW {
    fn default() -> Self {
        Self {
            cb_size: 0,
            h_wnd: 0,
            u_id: 0,
            u_flags: 0,
            u_callback_message: 0,
            h_icon: 0,
            sz_tip: [0; 128],
            dw_state: 0,
            dw_state_mask: 0,
            sz_info: [0; 256],
            u_timeout_or_version: 0,
            sz_info_title: [0; 64],
            dw_info_flags: 0,
            guid_item: GUID::default(),
            h_balloon_icon: 0,
        }
    }
}

#[repr(C)]
#[derive(Default)]
struct NotifyIconIdentifier {
    cb_size: u32,
    h_wnd: isize,
    u_id: u32,
    guid_item: GUID,
}

#[repr(C)]
#[derive(Default)]
struct Msg {
    hwnd: isize,
    message: u32,
    w_param: usize,
    l_param: isize,
    time: u32,
    point: Point,
    l_private: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
struct Point {
    x: i32,
    y: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
struct Rect {
    left: i32,
    top: i32,
    right: i32,
    bottom: i32,
}

#[repr(C)]
#[derive(Default)]
struct MonitorInfo {
    cb_size: u32,
    rc_monitor: Rect,
    rc_work: Rect,
    flags: u32,
}

#[repr(C)]
#[derive(Default)]
struct PaintStruct {
    hdc: isize,
    f_erase: i32,
    rc_paint: Rect,
    f_restore: i32,
    f_inc_update: i32,
    rgb_reserved: [u8; 32],
}

#[cfg(target_arch = "x86_64")]
const _: () = {
    assert!(std::mem::size_of::<NotifyIconDataW>() == 976);
    assert!(std::mem::size_of::<NotifyIconIdentifier>() == 40);
    assert!(std::mem::size_of::<Msg>() == 48);
    assert!(std::mem::size_of::<MonitorInfo>() == 40);
    assert!(std::mem::size_of::<PaintStruct>() == 72);
};

#[link(name = "user32")]
extern "system" {
    fn CreateWindowExW(
        ex_style: u32,
        class_name: *const u16,
        window_name: *const u16,
        style: u32,
        x: i32,
        y: i32,
        width: i32,
        height: i32,
        parent: isize,
        menu: isize,
        instance: isize,
        parameter: *mut c_void,
    ) -> isize;
    fn DestroyWindow(hwnd: isize) -> i32;
    fn DefWindowProcW(hwnd: isize, message: u32, w_param: usize, l_param: isize) -> isize;
    fn CallWindowProcW(
        procedure: Option<WindowProc>,
        hwnd: isize,
        message: u32,
        w_param: usize,
        l_param: isize,
    ) -> isize;
    fn SetWindowLongPtrW(hwnd: isize, index: i32, value: isize) -> isize;
    fn GetWindowLongPtrW(hwnd: isize, index: i32) -> isize;
    fn GetMessageW(message: *mut Msg, hwnd: isize, min: u32, max: u32) -> i32;
    fn TranslateMessage(message: *const Msg) -> i32;
    fn DispatchMessageW(message: *const Msg) -> isize;
    fn PostMessageW(hwnd: isize, message: u32, w_param: usize, l_param: isize) -> i32;
    fn PostQuitMessage(exit_code: i32);
    fn CreatePopupMenu() -> isize;
    fn AppendMenuW(menu: isize, flags: u32, command: usize, text: *const u16) -> i32;
    fn DestroyMenu(menu: isize) -> i32;
    fn TrackPopupMenuEx(
        menu: isize,
        flags: u32,
        x: i32,
        y: i32,
        reserved: isize,
        parameters: *const c_void,
    ) -> u32;
    fn SetForegroundWindow(hwnd: isize) -> i32;
    fn GetCursorPos(point: *mut Point) -> i32;
    fn GetDoubleClickTime() -> u32;
    fn RegisterWindowMessageW(message: *const u16) -> u32;
    fn LoadIconW(instance: isize, name: *const u16) -> isize;
    fn LoadImageW(
        instance: isize,
        name: *const u16,
        image_type: u32,
        width: i32,
        height: i32,
        flags: u32,
    ) -> isize;
    fn DestroyIcon(icon: isize) -> i32;
    fn GetDpiForSystem() -> u32;
    fn GetDpiForWindow(hwnd: isize) -> u32;
    fn MonitorFromPoint(point: Point, flags: u32) -> isize;
    fn GetMonitorInfoW(monitor: isize, info: *mut MonitorInfo) -> i32;
    fn SetWindowPos(
        hwnd: isize,
        insert_after: isize,
        x: i32,
        y: i32,
        width: i32,
        height: i32,
        flags: u32,
    ) -> i32;
    fn SetLayeredWindowAttributes(hwnd: isize, color_key: u32, alpha: u8, flags: u32) -> i32;
    fn GetLayeredWindowAttributes(
        hwnd: isize,
        color_key: *mut u32,
        alpha: *mut u8,
        flags: *mut u32,
    ) -> i32;
    fn ShowWindow(hwnd: isize, command: i32) -> i32;
    fn InvalidateRect(hwnd: isize, rect: *const Rect, erase: i32) -> i32;
    fn CreateRoundRectRgn(
        left: i32,
        top: i32,
        right: i32,
        bottom: i32,
        ellipse_width: i32,
        ellipse_height: i32,
    ) -> isize;
    fn SetWindowRgn(hwnd: isize, region: isize, redraw: i32) -> i32;
    fn BeginPaint(hwnd: isize, paint: *mut PaintStruct) -> isize;
    fn EndPaint(hwnd: isize, paint: *const PaintStruct) -> i32;
    fn GetClientRect(hwnd: isize, rect: *mut Rect) -> i32;
    fn DrawTextW(dc: isize, text: *const u16, characters: i32, rect: *mut Rect, format: u32)
        -> i32;
    fn FillRect(dc: isize, rect: *const Rect, brush: isize) -> i32;
}

#[link(name = "shell32")]
extern "system" {
    fn Shell_NotifyIconW(message: u32, data: *mut NotifyIconDataW) -> i32;
    fn Shell_NotifyIconGetRect(identifier: *const NotifyIconIdentifier, rect: *mut Rect) -> i32;
}

#[link(name = "shcore")]
extern "system" {
    fn GetDpiForMonitor(monitor: isize, dpi_type: i32, dpi_x: *mut u32, dpi_y: *mut u32) -> i32;
}

#[link(name = "gdi32")]
extern "system" {
    fn CreateSolidBrush(color: u32) -> isize;
    fn DeleteObject(object: isize) -> i32;
    fn FillRgn(dc: isize, region: isize, brush: isize) -> i32;
    fn CreateCompatibleDC(dc: isize) -> isize;
    fn CreateCompatibleBitmap(dc: isize, width: i32, height: i32) -> isize;
    fn DeleteDC(dc: isize) -> i32;
    fn BitBlt(
        destination: isize,
        x: i32,
        y: i32,
        width: i32,
        height: i32,
        source: isize,
        source_x: i32,
        source_y: i32,
        raster_operation: u32,
    ) -> i32;
    fn SelectObject(dc: isize, object: isize) -> isize;
    fn SetBkMode(dc: isize, mode: i32) -> i32;
    fn SetTextColor(dc: isize, color: u32) -> u32;
    fn CreateFontW(
        height: i32,
        width: i32,
        escapement: i32,
        orientation: i32,
        weight: i32,
        italic: u32,
        underline: u32,
        strike_out: u32,
        character_set: u32,
        output_precision: u32,
        clip_precision: u32,
        quality: u32,
        pitch_and_family: u32,
        face_name: *const u16,
    ) -> isize;
}

#[link(name = "kernel32")]
extern "system" {
    fn SetLastError(error: u32);
    fn GetTickCount64() -> u64;
}

const GWLP_WNDPROC: i32 = -4;
const GWLP_USERDATA: i32 = -21;
const IDI_APPLICATION: isize = 32512;
const IDI_WARNING: isize = 32515;
const IDI_ERROR: isize = 32513;
const TRAY_ICON_ID: u32 = 1;

const NIM_ADD: u32 = 0x00000000;
const NIM_MODIFY: u32 = 0x00000001;
const NIM_DELETE: u32 = 0x00000002;
const NIM_SETVERSION: u32 = 0x00000004;
const NIF_MESSAGE: u32 = 0x00000001;
const NIF_ICON: u32 = 0x00000002;
const NIF_TIP: u32 = 0x00000004;
const NOTIFY_ICON_VERSION_4: u32 = 4;

const WM_NULL: u32 = 0x0000;
const WM_PAINT: u32 = 0x000F;
const WM_ERASEBKGND: u32 = 0x0014;
const WM_SETTINGCHANGE: u32 = 0x001A;
const WM_MOUSEMOVE: u32 = 0x0200;
const WM_LBUTTONUP: u32 = 0x0202;
const WM_LBUTTONDBLCLK: u32 = 0x0203;
const WM_RBUTTONUP: u32 = 0x0205;
const WM_CONTEXTMENU: u32 = 0x007B;
const WM_DISPLAYCHANGE: u32 = 0x007E;
const WM_NCHITTEST: u32 = 0x0084;
const WM_DPICHANGED: u32 = 0x02E0;
const WM_APP_TRAY: u32 = 0x8000 + 77;
const WM_TRAY_WAKE: u32 = 0x8000 + 78;
const WM_TRAY_SHUTDOWN: u32 = 0x8000 + 79;
const WM_POPUP_REFRESH: u32 = 0x8000 + 80;
// shellapi.h: NIN_POPUPOPEN = WM_USER + 6, NIN_POPUPCLOSE = WM_USER + 7.
// Hodnoty 0x0404/0x0405 od shellu nikdy nedorazily, takže hover popup se po
// odjetí myši nezavíral (hlášení 28. 11.).
const NIN_POPUPOPEN: u32 = 0x0400 + 6;
const NIN_POPUPCLOSE: u32 = 0x0400 + 7;

const MF_STRING: u32 = 0x00000000;
const MF_DISABLED: u32 = 0x00000002;
const MF_CHECKED: u32 = 0x00000008;
const MF_SEPARATOR: u32 = 0x0800;
const TPM_RIGHTBUTTON: u32 = 0x0002;
const TPM_RETURNCMD: u32 = 0x0100;

const WS_POPUP: u32 = 0x80000000;
const WS_EX_TOPMOST: u32 = 0x00000008;
const WS_EX_TOOLWINDOW: u32 = 0x00000080;
const WS_EX_NOACTIVATE: u32 = 0x08000000;
const WS_EX_LAYERED: u32 = 0x00080000;
const LWA_ALPHA: u32 = 0x00000002;
const SWP_NOACTIVATE: u32 = 0x0010;
const SWP_SHOWWINDOW: u32 = 0x0040;
const SW_HIDE: i32 = 0;
const DT_SINGLELINE: u32 = 0x0020;
const DT_VCENTER: u32 = 0x0004;
const DT_END_ELLIPSIS: u32 = 0x8000;
const DT_NOPREFIX: u32 = 0x0800;
const HTTRANSPARENT: i32 = -1;
const MONITOR_DEFAULT_NEAREST: u32 = 2;
const SRCCOPY: u32 = 0x00CC0020;
const IMAGE_ICON: u32 = 1;
const LR_LOADFROMFILE: u32 = 0x00000010;
const TRAY_GLASS_OPACITY: u8 = 255;

const CMD_AUTO65: u32 = 1001;
const CMD_700: u32 = 1002;
const CMD_1100: u32 = 1003;
const CMD_1620: u32 = 1004;
const CMD_2100: u32 = 1005;
const CMD_OPEN_FANS: u32 = 1006;
const CMD_RESTART: u32 = 1007;
