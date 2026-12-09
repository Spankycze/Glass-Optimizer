use std::ffi::c_void;
use std::fs::{self};
use std::io;
use std::os::windows::ffi::OsStrExt;

use windows::core::PCWSTR;
use windows::Win32::Foundation::{
    CloseHandle, GetHandleInformation, GENERIC_READ, GENERIC_WRITE, HANDLE,
};
use windows::Win32::Storage::FileSystem::{
    CreateFileW, FILE_ATTRIBUTE_NORMAL, FILE_FLAGS_AND_ATTRIBUTES, FILE_SHARE_NONE, OPEN_ALWAYS,
};

use crate::paths;

use super::*;

pub(crate) struct ExperimentLease {
    pub(crate) handle: isize,
}

impl ExperimentLease {
    pub(crate) fn acquire() -> io::Result<Self> {
        let path = paths::local_app_data_root().join("ai-experiment-global.lock");
        if let Some(parent) = path.parent() {
            fs::create_dir_all(parent)?;
        }
        let wide: Vec<u16> = path.as_os_str().encode_wide().chain(Some(0)).collect();
        // SAFETY: wide je null-terminated UTF-16; share mode None drží exkluzivní lease po celý trial.
        let handle = unsafe {
            CreateFileW(
                PCWSTR(wide.as_ptr()),
                (GENERIC_READ | GENERIC_WRITE).0,
                FILE_SHARE_NONE,
                None,
                OPEN_ALWAYS,
                FILE_FLAGS_AND_ATTRIBUTES(FILE_ATTRIBUTE_NORMAL.0),
                None,
            )
        }
        .map_err(|_| io::Error::last_os_error())?;
        if handle.is_invalid() {
            return Err(io::Error::last_os_error());
        }
        Ok(Self {
            handle: handle.0 as isize,
        })
    }

    pub(crate) fn raw_handle(&self) -> HANDLE {
        HANDLE(self.handle as *mut c_void)
    }

    pub(crate) fn is_valid(&self) -> bool {
        let mut flags = 0_u32;
        // SAFETY: handle vlastní tato instance a flags je platný místní výstup.
        unsafe { GetHandleInformation(self.raw_handle(), &mut flags) }.is_ok()
    }
}

impl Drop for ExperimentLease {
    fn drop(&mut self) {
        // SAFETY: Handle vlastní tato instance a je zavřen právě jednou.
        let _ = unsafe { CloseHandle(self.raw_handle()) };
    }
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(crate) enum Phase {
    A1,
    B,
    A2,
}

impl Phase {
    pub(crate) const fn as_str(self) -> &'static str {
        match self {
            Self::A1 => "A1",
            Self::B => "B",
            Self::A2 => "A2",
        }
    }

    pub(crate) const fn target(self) -> i32 {
        match self {
            Self::B => CANDIDATE_EPP,
            Self::A1 | Self::A2 => REFERENCE_EPP,
        }
    }
}
