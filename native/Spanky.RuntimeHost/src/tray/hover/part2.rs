use super::*;

impl TrayCore {

    pub(in super::super) fn handle_popup_message(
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
            if let Err(payload) = catch_unwind(AssertUnwindSafe(|| self.draw_hover_popup(hwnd))) {
                // Důvod paniky jde do textu zprávy: deduplikace i čtenář
                // deníku pracují s ním, ne s pouhým „paint failed".
                let detail = crate::logging::panic_detail_boxed(&payload);
                self.record_hover_failure(
                    &format!("Fan tray hover paint panicked: {detail}"),
                    None,
                );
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

    pub(in super::super) fn record_hover_failure(
        &mut self,
        message: &str,
        error: Option<&dyn std::error::Error>,
    ) {
        self.hover.failure_logged = true;
        self.hover.failure_at = Some(Instant::now());
        self.hide_hover_popup();
        if let Some(error) = error {
            log_error(message, error);
        } else {
            crate::logging::error("lianli", message, None);
        }
    }

    pub(in super::super) fn ensure_hover_fonts(&mut self, width: i32) -> io::Result<()> {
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

    pub(in super::super) fn release_hover_fonts(&mut self) {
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

    pub(in super::super) fn draw_hover_popup(&mut self, hwnd: isize) -> io::Result<()> {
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

    pub(in super::super) fn dispose_hover_popup(&mut self) {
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

    pub(in super::super) fn dispose(&mut self) {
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

/// Monitor under the anchor and its work area; `None` when Windows cannot answer.
pub(super) fn hover_monitor_work_area(anchor: Rect) -> Option<(isize, Rect)> {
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
        return None;
    }
    let mut info = MonitorInfo {
        cb_size: std::mem::size_of::<MonitorInfo>() as u32,
        ..Default::default()
    };
    let info_status = unsafe {
        // SAFETY: info je platná výstupní MONITORINFOW po celé volání.
        GetMonitorInfoW(monitor, &mut info)
    };
    (info_status != 0 && has_usable_hover_work_area(info.rc_work))
        .then_some((monitor, info.rc_work))
}

/// Window DPI scaled to 96..288, refined by the monitor answer when it exists.
pub(super) fn hover_dpi(hwnd: isize, monitor: isize) -> i32 {
    let mut dpi = unsafe {
        // SAFETY: GetDpiForWindow přijímá platné owner HWND.
        GetDpiForWindow(hwnd)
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
    dpi
}

/// Work-area extent in pixels, never below one.
pub(in super::super) fn hover_work_extent(work: Rect) -> (i32, i32) {
    let width = (i64::from(work.right) - i64::from(work.left)).clamp(1, i64::from(i32::MAX)) as i32;
    let height =
        (i64::from(work.bottom) - i64::from(work.top)).clamp(1, i64::from(i32::MAX)) as i32;
    (width, height)
}

/// Corner radius scaled from the 480 px design width, floored at 4 px.
pub(in super::super) fn hover_corner_radius(width: i32) -> i32 {
    (18.0 * f64::from(width) / 480.0).round_ties_even().max(4.0) as i32
}
