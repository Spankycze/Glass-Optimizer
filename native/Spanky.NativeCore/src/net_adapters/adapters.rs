//! Adapter and NIC CIM snapshots: local adapters, disabled bindings, link
//! settings, media-connect state and advanced driver properties.

use windows::Win32::NetworkManagement::IpHelper::{
    GetAdaptersAddresses, GAA_FLAG_SKIP_ANYCAST, GAA_FLAG_SKIP_DNS_SERVER, GAA_FLAG_SKIP_MULTICAST,
    GAA_FLAG_SKIP_UNICAST, IP_ADAPTER_ADDRESSES_LH,
};

use crate::{cim_read, emit_cim_rows, read_bounded_utf16};

#[no_mangle]
/// Returns local network-adapter snapshots as UTF-8 records.
///
/// Each record is `FRIENDLY_NAME\tADAPTER_ID\tIF_TYPE\tOPER_STATUS\tTX_BPS\tMTU\tIPV4_INDEX\tIPV6_INDEX\n`.
/// A null buffer with zero capacity returns the required size as a negative
/// value. The snapshot is read-only and does not alter adapter configuration.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_network_adapter_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use std::ffi::CStr;
    use std::fmt::Write;

    let flags = GAA_FLAG_SKIP_ANYCAST
        | GAA_FLAG_SKIP_DNS_SERVER
        | GAA_FLAG_SKIP_MULTICAST
        | GAA_FLAG_SKIP_UNICAST;
    let mut required = 15 * 1024u32;
    let mut adapters = vec![0u8; required as usize];
    let mut result = GetAdaptersAddresses(
        0,
        flags,
        None,
        Some(adapters.as_mut_ptr().cast::<IP_ADAPTER_ADDRESSES_LH>()),
        &mut required,
    );
    if result == 111 {
        if required == 0 || required > 16 * 1024 * 1024 {
            return -1;
        }
        adapters = vec![0u8; required as usize];
        result = GetAdaptersAddresses(
            0,
            flags,
            None,
            Some(adapters.as_mut_ptr().cast::<IP_ADAPTER_ADDRESSES_LH>()),
            &mut required,
        );
    }
    if result != 0 {
        return -1;
    }

    let base = adapters.as_ptr() as usize;
    let end = match base.checked_add(adapters.len()) {
        Some(value) => value,
        None => return -1,
    };
    let mut current = if adapters.len() >= std::mem::size_of::<IP_ADAPTER_ADDRESSES_LH>() {
        base as *mut IP_ADAPTER_ADDRESSES_LH
    } else {
        std::ptr::null_mut()
    };
    let mut output = String::new();
    for _ in 0..256 {
        if current.is_null() {
            break;
        }
        let address = current as usize;
        let size = std::mem::size_of::<IP_ADAPTER_ADDRESSES_LH>();
        if address < base || address.checked_add(size).is_none_or(|value| value > end) {
            return -1;
        }
        let item = std::ptr::read_unaligned(current);
        let friendly = if item.FriendlyName.is_null() {
            String::new()
        } else {
            let mut length = 0usize;
            while length < 512 && *item.FriendlyName.0.add(length) != 0 {
                length += 1;
            }
            String::from_utf16_lossy(std::slice::from_raw_parts(item.FriendlyName.0, length))
        };
        let id = if item.AdapterName.is_null() {
            String::new()
        } else {
            CStr::from_ptr(item.AdapterName.0.cast())
                .to_string_lossy()
                .into_owned()
        };
        let clean = |value: String| value.replace(['\t', '\r', '\n'], " ");
        if !id.is_empty() {
            let _ = writeln!(
                output,
                "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}",
                clean(friendly),
                clean(id),
                item.IfType,
                item.OperStatus.0,
                item.TransmitLinkSpeed,
                item.Mtu,
                unsafe { item.Anonymous1.Anonymous.IfIndex },
                item.Ipv6IfIndex
            );
        }
        current = item.Next;
    }
    if output.is_empty() {
        output.push('\n');
    }
    let bytes = output.as_bytes();
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        if capacity != 0 {
            return -1;
        }
        return -(bytes.len() as isize);
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

/// Reads the optional CIM enrichment of one adapter from `root\\StandardCimv2`.
/// Records are `FULLDUPLEX\tRSS\tQUEUES\tRSC\n` where booleans are `-1` unknown,
/// `0` false, `1` true and `QUEUES` is a count or `-1` unknown.
///
/// # Safety
/// `description` and `name` must be readable, NUL-terminated UTF-16 strings.
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_net_adapter_cim_utf8(
    description: *const u16,
    name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let mut output = match (
        read_bounded_utf16(description, 256),
        read_bounded_utf16(name, 256),
    ) {
        (Some(description), Some(name)) => match cim_read::net_adapter_cim_tsv(&description, &name)
        {
            Some(output) => output,
            None => return -1,
        },
        _ => return -1,
    };
    if output.is_empty() {
        output.push('\n');
    }
    let bytes = output.as_bytes();
    if buffer.is_null() {
        if capacity != 0 {
            return -1;
        }
        return -(bytes.len() as isize);
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

#[no_mangle]
/// Reads the disabled `ms_tcpip6` / `ms_pacer` bindings as UTF-8 TSV rows
/// `NAME\tCOMPONENT_ID\n`; an empty result means nothing is disabled. Pure read.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_disabled_bindings_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    match cim_read::disabled_binding_rows_tsv() {
        Some(output) => emit_cim_rows(output, buffer, capacity),
        None => -1,
    }
}

#[no_mangle]
/// Reads one adapter's link settings as a single UTF-8 TSV row
/// `MEDIA_CONNECT\tRSS\tRSC_IPV4\tRSC_IPV6\tSELECTIVE_SUSPEND`, where `-3` is a
/// rejected query, `-2` a class with no row and `-1` an unreadable property.
/// Pure read: no adapter, binding or driver is changed.
///
/// # Safety
/// `name` must be null or a UTF-16 string of at most 256 units. `buffer` must be
/// null when `capacity` is zero, or point to writable storage of at least
/// `capacity` bytes.
pub unsafe extern "C" fn spanky_get_nic_link_settings_utf8(
    name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    match read_bounded_utf16(name, 256)
        .as_deref()
        .and_then(cim_read::nic_link_settings_tsv)
    {
        Some(output) => emit_cim_rows(output, buffer, capacity),
        None => -1,
    }
}

#[no_mangle]
/// Reads one adapter's `MediaConnectState`: `-4` when the read did not run,
/// `-3` a rejected query, `-2` no row, `-1` an unreadable property, otherwise
/// the provider state. Pure read, polled by the link wait after a restart.
///
/// # Safety
/// `name` must be null or a UTF-16 string of at most 256 units.
pub unsafe extern "C" fn spanky_get_nic_media_connect_state(name: *const u16) -> i32 {
    match read_bounded_utf16(name, 256).as_deref() {
        Some(name) => cim_read::nic_media_connect_state(name) as i32,
        None => cim_read::READ_UNAVAILABLE as i32,
    }
}

#[no_mangle]
/// Reads one adapter's advanced driver properties as UTF-8 TSV rows
/// `PATH\tDISPLAY_NAME\tDISPLAY_VALUE\tREGISTRY_KEYWORD\tREGISTRY_VALUES\t
/// VALID_DISPLAY_VALUES\tVALID_REGISTRY_VALUES\n`, where several values in one
/// property are separated by U+001F. `-1` means the read cannot be trusted at
/// all, so the caller must not treat it as an empty property set. Pure read: no
/// property, driver or adapter setting is written.
///
/// # Safety
/// `name` must be null or a UTF-16 string of at most 256 units. `buffer` must be
/// null when `capacity` is zero, or point to writable storage of at least
/// `capacity` bytes.
pub unsafe extern "C" fn spanky_get_nic_advanced_properties_utf8(
    name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    match read_bounded_utf16(name, 256)
        .as_deref()
        .and_then(cim_read::nic_advanced_properties_tsv)
    {
        Some(output) => emit_cim_rows(output, buffer, capacity),
        None => -1,
    }
}
