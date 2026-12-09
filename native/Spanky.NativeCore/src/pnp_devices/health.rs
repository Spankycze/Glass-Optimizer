use super::*;

pub(crate) unsafe fn read_pnp_health_counts() -> Option<(u32, u32, u32, u32, u32)> {
    let present_set =
        SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_PRESENT | DIGCF_ALLCLASSES).ok()?;
    let present_ids = present_instance_ids(present_set);
    let _ = SetupDiDestroyDeviceInfoList(present_set);
    let present_ids = present_ids?;

    let all_set = SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_ALLCLASSES).ok()?;
    let counts = count_health(all_set, &present_ids);
    let _ = SetupDiDestroyDeviceInfoList(all_set);
    let counts = counts?;
    Some((
        counts.observed,
        counts.present,
        counts.disabled,
        counts.absent,
        counts.problems,
    ))
}

/// The counters one full enumeration produces.
#[derive(Default)]
pub(crate) struct HealthCounts {
    pub(crate) observed: u32,
    pub(crate) present: u32,
    pub(crate) disabled: u32,
    pub(crate) absent: u32,
    pub(crate) problems: u32,
}

impl HealthCounts {
    /// One device's contribution. `22` is `CM_PROB_DISABLED`, which counts as
    /// disabled wherever it appears and never as a problem.
    pub(crate) fn add(&mut self, is_present: bool, problem: i32) -> Option<()> {
        self.observed = self.observed.checked_add(1)?;
        if problem == DISABLED_PROBLEM_CODE {
            self.disabled = self.disabled.checked_add(1)?;
        }
        if !is_present {
            self.absent = self.absent.checked_add(1)?;
            return Some(());
        }
        self.present = self.present.checked_add(1)?;
        if problem != 0 && problem != DISABLED_PROBLEM_CODE {
            self.problems = self.problems.checked_add(1)?;
        }
        Some(())
    }
}

/// `CM_PROB_DISABLED`; the one problem code that is a state, not a fault.
pub(crate) const DISABLED_PROBLEM_CODE: i32 = 22;

/// One enumerator step: a device, the end of the list, or a failed enumeration.
unsafe fn next_device(set: HDEVINFO, index: u32) -> Option<Option<SP_DEVINFO_DATA>> {
    let mut data = SP_DEVINFO_DATA {
        cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
        ..Default::default()
    };
    match SetupDiEnumDeviceInfo(set, index, &mut data) {
        Ok(()) => Some(Some(data)),
        Err(error) if error.code() == ERROR_NO_MORE_ITEMS.to_hresult() => Some(None),
        Err(_) => None,
    }
}

/// The instance id of one enumerated device, read into `buffer`.
unsafe fn device_instance_id(
    set: HDEVINFO,
    data: &SP_DEVINFO_DATA,
    buffer: &mut [u16],
) -> Option<String> {
    SetupDiGetDeviceInstanceIdW(set, data, Some(buffer), None).ok()?;
    row_safe_text(buffer)
}

/// The text the API just wrote, when it fits the buffer and survives the
/// one-cell row grammar the callers parse.
pub(crate) fn row_safe_text(buffer: &[u16]) -> Option<String> {
    let end = buffer.iter().position(|&unit| unit == 0)?;
    if end == 0 || end == buffer.len() {
        return None;
    }
    let text = String::from_utf16_lossy(&buffer[..end]);
    if text.contains(['\t', '\r', '\n']) {
        return None;
    }
    Some(text)
}

/// The instance ids of every present device. A duplicate id, an id the row
/// grammar cannot carry, or a failed step makes the whole count untrustworthy.
unsafe fn present_instance_ids(set: HDEVINFO) -> Option<HashSet<String>> {
    let mut ids = HashSet::with_capacity(256);
    let mut buffer = vec![0u16; 1024];
    let mut index = 0u32;
    while let Some(device) = next_device(set, index)? {
        let instance = device_instance_id(set, &device, &mut buffer)?;
        if !ids.insert(instance) {
            return None;
        }
        index += 1;
    }
    Some(ids)
}

/// Counts every device the class-less enumeration reports, marking the ones the
/// present-only enumeration also saw.
unsafe fn count_health(set: HDEVINFO, present_ids: &HashSet<String>) -> Option<HealthCounts> {
    let mut counts = HealthCounts::default();
    let mut buffer = vec![0u16; 1024];
    let mut index = 0u32;
    while let Some(device) = next_device(set, index)? {
        let instance = device_instance_id(set, &device, &mut buffer)?;
        counts.add(
            present_ids.contains(&instance),
            devnode_problem(device.DevInst),
        )?;
        index += 1;
    }
    Some(counts)
}

/// The problem code the devnode reports, or `-1` when it cannot be asked at all.
unsafe fn devnode_problem(dev_inst: u32) -> i32 {
    let mut status = CM_DEVNODE_STATUS_FLAGS(0);
    let mut problem = CM_PROB(0);
    if CM_Get_DevNode_Status(&mut status, &mut problem, dev_inst, 0).0 == 0 {
        return problem.0 as i32;
    }
    -1
}
