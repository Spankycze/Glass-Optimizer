use std::io;
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::ptr;
use std::time::{Duration, Instant};

use super::hover_layout::{
    apply_verified_hover_alpha, calculate_hover_position, calculate_hover_size,
    can_make_hover_cursor_anchor, has_usable_hover_anchor, has_usable_hover_work_area,
    hover_anchor_center, needs_hover_reposition,
};
use super::message_loop::popup_window_proc;
use super::paint::{paint_hover_card, GdiObjectGuard, PaintSession};
use super::win32::*;
use super::window::TrayCore;

impl TrayCore {
    pub(super) fn try_show_hover_popup(&mut self) {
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

    pub(super) fn hide_hover_popup(&mut self) {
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

    pub(super) fn queue_hover_refresh(&mut self) {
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

    pub(super) fn handle_popup_message(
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

    pub(super) fn record_hover_failure(&mut self, message: &str, error: Option<&dyn std::error::Error>) {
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

    pub(super) fn dispose_hover_popup(&mut self) {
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
}

#[derive(Default)]
pub(super) struct HoverPopup {
    window: isize,
    original_wndproc: Option<WindowProc>,
    header_font: isize,
    body_font: isize,
    font_width: i32,
    pub(super) visible: bool,
    pub(super) failure_logged: bool,
    pub(super) failure_at: Option<Instant>,
    refresh_generation: i32,
    refresh_queued: i32,
}
