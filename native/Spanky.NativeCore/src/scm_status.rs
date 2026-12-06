use std::collections::HashSet;
use std::fmt::Write as _;

use windows::core::PCWSTR;
use windows::Win32::System::Services::{
    CloseServiceHandle, EnumServicesStatusExW, OpenSCManagerW, ENUM_SERVICE_STATUS_PROCESSW,
    ENUM_SERVICE_TYPE, SC_ENUM_PROCESS_INFO, SC_MANAGER_ENUMERATE_SERVICE, SERVICE_STATE_ALL,
};

pub(crate) unsafe fn read_scm_status_counts(service_type: u32) -> Option<(u32, u32)> {
    let manager = match OpenSCManagerW(None, None, SC_MANAGER_ENUMERATE_SERVICE) {
        Ok(handle) => handle,
        Err(_) => return None,
    };
    let result = (|| {
        let mut needed = 0u32;
        let mut returned = 0u32;
        let probe = EnumServicesStatusExW(
            manager,
            SC_ENUM_PROCESS_INFO,
            ENUM_SERVICE_TYPE(service_type),
            SERVICE_STATE_ALL,
            None,
            &mut needed,
            &mut returned,
            None,
            PCWSTR::null(),
        );
        if probe.is_ok() || needed == 0 || needed > 16 * 1024 * 1024 {
            return None;
        }
        let mut aligned = vec![0u64; (needed as usize).div_ceil(8)];
        let bytes = std::slice::from_raw_parts_mut(
            aligned.as_mut_ptr().cast::<u8>(),
            needed as usize,
        );
        let mut actual = 0u32;
        if EnumServicesStatusExW(
            manager,
            SC_ENUM_PROCESS_INFO,
            ENUM_SERVICE_TYPE(service_type),
            SERVICE_STATE_ALL,
            Some(bytes),
            &mut actual,
            &mut returned,
            None,
            PCWSTR::null(),
        )
        .is_err()
        {
            return None;
        }
        let item_size = std::mem::size_of::<ENUM_SERVICE_STATUS_PROCESSW>();
        let array_bytes = (returned as usize).checked_mul(item_size)?;
        if array_bytes > bytes.len() || (actual != 0 && actual as usize > bytes.len()) {
            return None;
        }
        let base = bytes.as_ptr() as usize;
        let end = base.checked_add(bytes.len())?;
        let mut seen = HashSet::new();
        let mut observed = 0u32;
        let mut stopped = 0u32;
        for index in 0..returned as usize {
            let item = std::ptr::read_unaligned(
                bytes
                    .as_ptr()
                    .add(index * item_size)
                    .cast::<ENUM_SERVICE_STATUS_PROCESSW>(),
            );
            let name_ptr = item.lpServiceName.0 as usize;
            if name_ptr < base || name_ptr >= end || !(name_ptr - base).is_multiple_of(2) {
                return None;
            }
            let max_units = ((end - name_ptr) / 2).min(256);
            let mut len = 0usize;
            while len < max_units && *item.lpServiceName.0.add(len) != 0 {
                len += 1;
            }
            if len == 0 || len == max_units {
                return None;
            }
            let name = String::from_utf16_lossy(std::slice::from_raw_parts(
                item.lpServiceName.0,
                len,
            ));
            if name.contains(['\t', '\r', '\n']) || !seen.insert(name.to_lowercase()) {
                return None;
            }
            let state = item.ServiceStatusProcess.dwCurrentState.0;
            if !(1..=7).contains(&state) {
                return None;
            }
            observed = observed.checked_add(1)?;
            if state == 1 {
                stopped = stopped.checked_add(1)?;
            }
        }
        Some((observed, stopped))
    })();
    let _ = CloseServiceHandle(manager);
    result
}

pub(crate) unsafe fn read_scm_status_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
    service_type: u32,
) -> isize {
    let manager = match OpenSCManagerW(None, None, SC_MANAGER_ENUMERATE_SERVICE) {
        Ok(handle) => handle,
        Err(_) => return -1,
    };
    let result = (|| {
        let mut needed = 0u32;
        let mut returned = 0u32;
        let probe = EnumServicesStatusExW(
            manager,
            SC_ENUM_PROCESS_INFO,
            ENUM_SERVICE_TYPE(service_type),
            SERVICE_STATE_ALL,
            None,
            &mut needed,
            &mut returned,
            None,
            PCWSTR::null(),
        );
        if probe.is_ok() || needed == 0 || needed > 16 * 1024 * 1024 {
            return None;
        }
        let mut aligned = vec![0u64; (needed as usize).div_ceil(8)];
        let bytes = std::slice::from_raw_parts_mut(
            aligned.as_mut_ptr().cast::<u8>(),
            needed as usize,
        );
        let mut actual = 0u32;
        if EnumServicesStatusExW(
            manager,
            SC_ENUM_PROCESS_INFO,
            ENUM_SERVICE_TYPE(service_type),
            SERVICE_STATE_ALL,
            Some(bytes),
            &mut actual,
            &mut returned,
            None,
            PCWSTR::null(),
        )
        .is_err()
        {
            return None;
        }
        let item_size = std::mem::size_of::<ENUM_SERVICE_STATUS_PROCESSW>();
        let array_bytes = (returned as usize).checked_mul(item_size)?;
        if array_bytes > bytes.len() || (actual != 0 && actual as usize > bytes.len()) {
            return None;
        }
        let base = bytes.as_ptr() as usize;
        let end = base.checked_add(bytes.len())?;
        let mut output = String::with_capacity(returned as usize * 32);
        for index in 0..returned as usize {
            let item = std::ptr::read_unaligned(
                bytes
                    .as_ptr()
                    .add(index * item_size)
                    .cast::<ENUM_SERVICE_STATUS_PROCESSW>(),
            );
            let name_ptr = item.lpServiceName.0 as usize;
            if name_ptr < base || name_ptr >= end || !(name_ptr - base).is_multiple_of(2) {
                return None;
            }
            let max_units = ((end - name_ptr) / 2).min(256);
            let mut len = 0usize;
            while len < max_units && *item.lpServiceName.0.add(len) != 0 {
                len += 1;
            }
            if len == 0 || len == max_units {
                return None;
            }
            let name = String::from_utf16_lossy(std::slice::from_raw_parts(
                item.lpServiceName.0,
                len,
            ));
            if name.contains(['\t', '\r', '\n']) {
                return None;
            }
            let _ = writeln!(output, "{name}\t{}", item.ServiceStatusProcess.dwCurrentState.0);
        }
        Some(output)
    })();
    let _ = CloseServiceHandle(manager);
    let Some(output) = result else {
        return -1;
    };
    let required = output.len().saturating_add(1);
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(output.as_ptr(), buffer, output.len());
    *buffer.add(output.len()) = 0;
    output.len() as isize
}
