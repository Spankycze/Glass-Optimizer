use super::messages::*;
use super::model::*;
use super::visuals::*;
use super::*;

pub(super) struct TrayCore {
    pub(super) hwnd: isize,
    pub(super) commands: Sender<TrayCommand>,
    pub(super) updates: Receiver<TrayUpdate>,
    pub(super) latest: TrayUpdate,
    pub(super) icons: TrayIconSet,
    pub(super) original_wndproc: Option<WindowProc>,
    pub(super) taskbar_created_message: u32,
    pub(super) added: bool,
    pub(super) shell_recovery_pending: bool,
    pub(super) last_shell_failure: Instant,
    pub(super) last_shell_failure_logged: Option<Instant>,
    pub(super) last_notified_tooltip: Option<String>,
    pub(super) last_notified_state: Option<FanTrayState>,
    pub(super) last_notify: Option<Instant>,
    pub(super) first_update_logged: bool,
    pub(super) popup_tooltip: String,
    pub(super) hover: HoverPopup,
    pub(super) context_menu_active: Cell<bool>,
    pub(super) last_open_click: Option<u64>,
    pub(super) disposed: bool,
}

impl TrayCore {
    pub(super) fn new(
        commands: Sender<TrayCommand>,
        updates: Receiver<TrayUpdate>,
    ) -> io::Result<Box<Self>> {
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

    pub(super) fn drain_updates(&mut self) {
        loop {
            match self.updates.try_recv() {
                Ok(update) => self.apply_update(update),
                Err(mpsc::TryRecvError::Empty | mpsc::TryRecvError::Disconnected) => return,
            }
        }
    }

    pub(super) fn apply_update(&mut self, update: TrayUpdate) {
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

    pub(super) fn should_notify(&self, tooltip: &str, now: Instant) -> bool {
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

    pub(super) fn mark_notified(&mut self, tooltip: String, now: Instant) {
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

    pub(super) fn recover_icon(&mut self, tooltip: &str) {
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

    pub(super) fn reregister_after_explorer_restart(&mut self) {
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

    pub(super) fn notify_data(&self, tooltip: &str, state: FanTrayState) -> NotifyIconDataW {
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

    pub(super) fn add_icon(&self, tooltip: &str, state: FanTrayState) -> bool {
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

    pub(super) fn modify_icon(&self, tooltip: &str, state: FanTrayState) -> bool {
        let mut data = self.notify_data(tooltip, state);
        // SAFETY: NotifyIconDataW a cbSize odpovídají x64 shell ABI.
        unsafe { Shell_NotifyIconW(NIM_MODIFY, &mut data) != 0 }
    }

    pub(super) fn delete_icon(&self) {
        let mut data = self.notify_data("Spankyho Fan Agent", self.latest.state);
        // SAFETY: Okno a ikony jsou ještě platné během závěrečného uvolnění.
        unsafe {
            let _ = Shell_NotifyIconW(NIM_DELETE, &mut data);
        }
    }

    pub(super) fn handle_window_message(
        &mut self,
        message: u32,
        w_param: usize,
        l_param: isize,
    ) -> isize {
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

    pub(super) fn handle_tray_callback(&mut self, l_param: isize) -> isize {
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
                Err(payload) => log_error(
                    "Fan tray context menu panicked",
                    &io::Error::other(format!(
                        "Native context menu tracking failed: {}",
                        crate::logging::panic_detail_boxed(&payload)
                    )),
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

    pub(super) fn send_command(&self, command: TrayCommand) {
        if let Err(error) = self.commands.send(command) {
            log_error("Fan tray command channel is closed", &error);
        }
    }

    pub(super) fn show_context_menu(&mut self) -> io::Result<Option<TrayCommand>> {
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

    pub(super) fn context_menu_point(&self) -> Option<(i32, i32)> {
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
}
