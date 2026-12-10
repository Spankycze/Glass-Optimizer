use super::*;
use super::part2::*;

impl TrayCore {

    pub(in super::super) fn try_show_hover_popup(&mut self) {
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

    pub(in super::super) fn show_hover_popup(&mut self) -> io::Result<()> {
        if !self.added {
            return Ok(());
        }
        if self.hover.window == 0 {
            self.create_hover_popup()?;
        }
        if self.hover.visible {
            return Ok(());
        }

        let Some(anchor) = self.hover_anchor() else {
            return Ok(());
        };
        let Some((monitor, work)) = hover_monitor_work_area(anchor) else {
            return Ok(());
        };
        let dpi = hover_dpi(self.hwnd, monitor);
        let (work_width, work_height) = hover_work_extent(work);
        let (width, height) = calculate_hover_size(dpi, work_width, work_height);
        let (x, y) = calculate_hover_position(anchor, work, width, height);

        self.apply_hover_region(width, height)?;
        self.place_hover_window(x, y, width, height)
    }

    /// Icon rect from the shell, or the cursor when the shell cannot answer.

    pub(super) fn hover_anchor(&self) -> Option<Rect> {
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
        if shell_status == 0 && has_usable_hover_anchor(anchor) {
            return Some(anchor);
        }

        let mut mouse = Point::default();
        let cursor_status = unsafe {
            // SAFETY: mouse je platný výstup GetCursorPos.
            GetCursorPos(&mut mouse)
        };
        if cursor_status == 0 || !can_make_hover_cursor_anchor(mouse.x, mouse.y) {
            return None;
        }
        Some(Rect {
            left: mouse.x,
            top: mouse.y,
            right: mouse.x + 16,
            bottom: mouse.y + 16,
        })
    }

    pub(super) fn apply_hover_region(&mut self, width: i32, height: i32) -> io::Result<()> {
        let radius = hover_corner_radius(width);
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
        Ok(())
    }

    pub(super) fn place_hover_window(&mut self, x: i32, y: i32, width: i32, height: i32) -> io::Result<()> {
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

    pub(in super::super) fn hide_hover_popup(&mut self) {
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

    pub(in super::super) fn create_hover_popup(&mut self) -> io::Result<()> {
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

    pub(in super::super) fn queue_hover_refresh(&mut self) {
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
}
