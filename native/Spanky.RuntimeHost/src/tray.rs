use std::cell::{Cell, RefCell};
use std::ffi::c_void;
use std::fmt::Write;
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
use windows::Win32::Globalization::{
    GetLocaleInfoEx, GetNumberFormatEx, LOCALE_INEGNUMBER, LOCALE_SDECIMAL, LOCALE_SNAN,
    LOCALE_SNEGINFINITY, LOCALE_SPOSINFINITY, LOCALE_STHOUSAND, NUMBERFMTW,
};

use crate::fan_profile::FanProfile;

mod core;
mod hover;
mod messages;
mod model;
#[cfg(test)]
mod tests;
mod visuals;

use self::messages::{MonitorInfo, Msg, NotifyIconDataW, NotifyIconIdentifier, PaintStruct};

pub use model::{
    build_tooltip, clip_shell_tooltip, format_fan_rpms, open_fans, FanTrayState, TrayCommand,
    TrayHandle, TrayUpdate,
};

#[cfg(target_arch = "x86_64")]
const _: () = {
    assert!(std::mem::size_of::<NotifyIconDataW>() == 976);
    assert!(std::mem::size_of::<NotifyIconIdentifier>() == 40);
    assert!(std::mem::size_of::<Msg>() == 48);
    assert!(std::mem::size_of::<MonitorInfo>() == 40);
    assert!(std::mem::size_of::<PaintStruct>() == 72);
};
