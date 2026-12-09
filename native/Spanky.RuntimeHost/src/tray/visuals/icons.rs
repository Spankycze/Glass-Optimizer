use super::text::*;
use super::*;

pub(crate) struct TrayIconSet {
    pub(crate) app: TrayIcon,
    pub(crate) warning: TrayIcon,
    pub(crate) error: TrayIcon,
}

impl TrayIconSet {
    pub(crate) fn load() -> Self {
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

    pub(crate) fn for_state(&self, state: FanTrayState) -> isize {
        match state {
            FanTrayState::Warning if self.warning.handle != 0 => self.warning.handle,
            FanTrayState::Error if self.error.handle != 0 => self.error.handle,
            _ => self.app.handle,
        }
    }

    pub(crate) fn release(&mut self) {
        self.app.release();
        self.warning.release();
        self.error.release();
    }
}

pub(crate) struct TrayIcon {
    pub(crate) handle: isize,
    pub(crate) owned: bool,
}

impl TrayIcon {
    pub(crate) fn release(&mut self) {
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

pub(crate) fn tray_icon_size() -> i32 {
    let dpi = unsafe {
        // SAFETY: GetDpiForSystem nemá parametry ani požadavky na životnost.
        GetDpiForSystem()
    };
    select_tray_icon_size(dpi)
}

pub(crate) fn select_tray_icon_size(system_dpi: u32) -> i32 {
    let dpi = system_dpi.clamp(96, u32::MAX) as f64;
    ((dpi * 16.0 / 96.0).round_ties_even() as i32).clamp(16, 48)
}

pub(crate) fn load_first_branded_icon(paths: &[PathBuf], size: i32) -> Option<TrayIcon> {
    paths.iter().find_map(|path| load_branded_icon(path, size))
}

pub(crate) fn load_branded_icon(path: &Path, size: i32) -> Option<TrayIcon> {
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
