use std::collections::HashSet;

pub(crate) fn parse_cpu_set_counts(bytes: &[u8]) -> Option<(i32, i32, i32)> {
    let mut offset = 0usize;
    let mut cpu_count = 0i32;
    let mut group_set = HashSet::new();
    let mut efficiency_set = HashSet::new();
    while offset + 8 <= bytes.len() {
        let (Ok(size_bytes), Ok(kind_bytes)) = (
            bytes[offset..offset + 4].try_into(),
            bytes[offset + 4..offset + 8].try_into(),
        ) else {
            return None;
        };
        let size = u32::from_le_bytes(size_bytes) as usize;
        let kind = u32::from_le_bytes(kind_bytes);
        if size < 8 || size > bytes.len() - offset {
            return None;
        }
        if kind == 0 {
            if size < 24 {
                return None;
            }
            let Ok(group_bytes) = bytes[offset + 12..offset + 14].try_into() else {
                return None;
            };
            group_set.insert(u16::from_le_bytes(group_bytes));
            efficiency_set.insert(bytes[offset + 18]);
            cpu_count += 1;
        }
        offset += size;
    }
    if offset != bytes.len() || cpu_count <= 0 {
        return None;
    }
    Some((
        cpu_count,
        group_set.len() as i32,
        efficiency_set.len() as i32,
    ))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_cpu_set_counts(
    count: *mut i32,
    groups: *mut i32,
    efficiencies: *mut i32,
) -> i32 {
    use windows::Win32::System::SystemInformation::GetSystemCpuSetInformation;

    if count.is_null() || groups.is_null() || efficiencies.is_null() {
        return 0;
    }
    let mut required = 0u32;
    let probe = GetSystemCpuSetInformation(None, 0, &mut required, None, None);
    if probe.as_bool() || !(24..=256 * 1024).contains(&required) {
        return 0;
    }
    let mut buffer = vec![0u8; required as usize];
    let mut actual = 0u32;
    if !GetSystemCpuSetInformation(
        Some(buffer.as_mut_ptr().cast()),
        buffer.len() as u32,
        &mut actual,
        None,
        None,
    )
    .as_bool()
        || actual as usize > buffer.len()
    {
        return 0;
    }
    let Some((cpu_count, group_count, efficiency_count)) =
        parse_cpu_set_counts(&buffer[..actual as usize])
    else {
        return 0;
    };
    *count = cpu_count;
    *groups = group_count;
    *efficiencies = efficiency_count;
    1
}

#[no_mangle]
pub unsafe extern "C" fn spanky_try_create_high_resolution_waitable_timer(
    timer: *mut isize,
) -> i32 {
    use windows::Win32::System::Threading::CreateWaitableTimerExW;
    if timer.is_null() {
        return 0;
    }
    let Ok(handle) = CreateWaitableTimerExW(None, windows::core::PCWSTR::null(), 2, 0x0010_0002)
    else {
        return 0;
    };
    *timer = handle.0 as isize;
    1
}

#[no_mangle]
pub unsafe extern "C" fn spanky_try_set_waitable_timer(timer: isize, due_time: *const i64) -> i32 {
    use windows::Win32::Foundation::HANDLE;
    use windows::Win32::System::Threading::SetWaitableTimer;
    if timer == 0 || due_time.is_null() {
        return 0;
    }
    SetWaitableTimer(HANDLE(timer as *mut _), due_time, 0, None, None, false).is_ok() as i32
}

#[no_mangle]
pub unsafe extern "C" fn spanky_wait_waitable_timer(timer: isize, timeout_ms: u32) -> i32 {
    use windows::Win32::Foundation::{HANDLE, WAIT_OBJECT_0};
    use windows::Win32::System::Threading::WaitForSingleObject;
    if timer == 0 {
        return 0;
    }
    (WaitForSingleObject(HANDLE(timer as *mut _), timeout_ms) == WAIT_OBJECT_0) as i32
}

#[no_mangle]
pub unsafe extern "C" fn spanky_close_waitable_timer(timer: isize) -> i32 {
    use windows::Win32::Foundation::{CloseHandle, HANDLE};
    if timer == 0 {
        return 0;
    }
    CloseHandle(HANDLE(timer as *mut _)).is_ok() as i32
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parse_cpu_set_counts_tracks_cores_groups_and_efficiency_classes() {
        let mut buf = Vec::new();
        for (group, eff) in [(0u16, 0u8), (0u16, 1u8), (1u16, 1u8)] {
            let mut rec = [0u8; 32];
            rec[0..4].copy_from_slice(&32u32.to_le_bytes());
            rec[4..8].copy_from_slice(&0u32.to_le_bytes());
            rec[12..14].copy_from_slice(&group.to_le_bytes());
            rec[18] = eff;
            buf.extend_from_slice(&rec);
        }
        assert_eq!(parse_cpu_set_counts(&buf), Some((3, 2, 2)));
        assert_eq!(parse_cpu_set_counts(&buf[..10]), None);
    }
}
