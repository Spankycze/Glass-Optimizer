use super::geometry::*;
use super::text::*;
use super::*;

#[derive(Default)]
pub(crate) struct HoverPopup {
    pub(crate) window: isize,
    pub(crate) original_wndproc: Option<WindowProc>,
    pub(crate) header_font: isize,
    pub(crate) body_font: isize,
    pub(crate) font_width: i32,
    pub(crate) visible: bool,
    pub(crate) failure_logged: bool,
    pub(crate) failure_at: Option<Instant>,
    pub(crate) refresh_generation: i32,
    pub(crate) refresh_queued: i32,
}

pub(crate) struct GdiObjectGuard {
    pub(crate) handle: isize,
    pub(crate) owned: bool,
}

impl GdiObjectGuard {
    pub(crate) fn new(handle: isize) -> Self {
        Self {
            handle,
            owned: true,
        }
    }

    pub(crate) fn disarm(&mut self) {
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

pub(crate) struct PaintSession {
    pub(crate) hwnd: isize,
    pub(crate) paint: PaintStruct,
    pub(crate) buffer_dc: isize,
    pub(crate) buffer_bitmap: isize,
    pub(crate) old_bitmap: isize,
    pub(crate) buffer_selected: bool,
}

impl PaintSession {
    pub(crate) fn begin(hwnd: isize) -> io::Result<Self> {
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

    pub(crate) fn create_buffer(&mut self, width: i32, height: i32) -> io::Result<bool> {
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

    pub(crate) fn target_dc(&self) -> isize {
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

pub(crate) fn paint_hover_card(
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

pub(crate) fn fill(
    dc: isize,
    left: i32,
    top: i32,
    right: i32,
    bottom: i32,
    color: u32,
) -> io::Result<()> {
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

pub(crate) fn fill_rounded(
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
