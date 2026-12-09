use super::*;

/// Reads one SetupAPI property into the caller's scratch buffer. An enumeration
/// asks for several properties per device, and a fresh buffer for each one made
/// allocation, not the syscalls, the dominant cost.
pub(crate) unsafe fn property_into(
    set: HDEVINFO,
    data: &SP_DEVINFO_DATA,
    property: SETUP_DI_REGISTRY_PROPERTY,
    buffer: &mut Vec<u16>,
) -> String {
    if buffer.is_empty() {
        buffer.resize(2048, 0);
    }
    // Keep the byte buffer aligned for UTF-16 returned by SetupAPI.
    let mut required = 0u32;
    let bytes = std::slice::from_raw_parts_mut(
        buffer.as_mut_ptr().cast::<u8>(),
        std::mem::size_of_val(buffer.as_slice()),
    );
    if SetupDiGetDeviceRegistryPropertyW(
        set,
        data,
        property,
        None,
        Some(bytes),
        Some(&mut required),
    )
    .is_err()
    {
        return String::new();
    }
    let units = (required as usize / 2).min(buffer.len());
    let slice = &buffer[..units];
    let end = slice.iter().position(|&x| x == 0).unwrap_or(slice.len());
    clean_field(String::from_utf16_lossy(&slice[..end]))
}

#[derive(Clone, Copy, PartialEq, Eq)]
pub(crate) enum PresentDeviceFilter {
    All,
    UsbHidCandidates,
}

// .NET OrdinalIgnoreCase has no non-ASCII-to-ASCII folds for these letters.

fn ascii_prefix_may_match(text: &str, prefix: &str) -> bool {
    text.get(..prefix.len())
        .is_some_and(|value| value.eq_ignore_ascii_case(prefix))
}

fn ascii_contains_may_match(text: &str, needle: &str) -> bool {
    text.as_bytes()
        .windows(needle.len())
        .any(|value| value.eq_ignore_ascii_case(needle.as_bytes()))
}

fn is_usb_hid_candidate(instance: &str, class: &str, name: &str) -> bool {
    ascii_prefix_may_match(instance, "USB\\")
        || ascii_prefix_may_match(instance, "HID\\")
        || class.eq_ignore_ascii_case("USB")
        || class.eq_ignore_ascii_case("HIDClass")
        || class.eq_ignore_ascii_case("Keyboard")
        || class.eq_ignore_ascii_case("Mouse")
        || ascii_contains_may_match(name, "USB")
        || ascii_contains_may_match(name, "HID")
}

pub(crate) unsafe fn enumerate_devices(filter: PresentDeviceFilter) -> Option<String> {
    use std::fmt::Write;
    let Ok(set) =
        SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_PRESENT | DIGCF_ALLCLASSES)
    else {
        return None;
    };
    let mut output = String::with_capacity(32 * 1024);
    let mut id = vec![0u16; 1024];
    let mut scratch = Vec::new();
    let mut index = 0u32;
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(set, index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(set, &data, Some(&mut id), None).is_ok() {
            let end = id.iter().position(|&x| x == 0).unwrap_or(id.len());
            let instance = clean_field(String::from_utf16_lossy(&id[..end]));
            let class_name = property_into(set, &data, SPDRP_CLASS, &mut scratch);
            let mut friendly = property_into(set, &data, SPDRP_FRIENDLYNAME, &mut scratch);
            if friendly.is_empty() {
                friendly = property_into(set, &data, SPDRP_DEVICEDESC, &mut scratch);
            }
            if filter == PresentDeviceFilter::UsbHidCandidates
                && !is_usb_hid_candidate(&instance, &class_name, &friendly)
            {
                index += 1;
                continue;
            }
            let manufacturer = property_into(set, &data, SPDRP_MFG, &mut scratch);
            let mut native_status = CM_DEVNODE_STATUS_FLAGS(0);
            let mut native_problem = CM_PROB(0);
            let problem_code = if CM_Get_DevNode_Status(
                &mut native_status,
                &mut native_problem,
                data.DevInst,
                0,
            )
            .0 == 0
            {
                native_problem.0 as i32
            } else {
                -1
            };
            let _ = writeln!(
                output,
                "{instance}\t{class_name}\t{friendly}\t{}\t{problem_code}",
                if manufacturer.is_empty() {
                    "Unknown"
                } else {
                    &manufacturer
                }
            );
        }
        index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(set);
    Some(output)
}
