use super::*;

/// Returns local network-adapter snapshots as UTF-8 records.
///
/// Each record is `FRIENDLY_NAME\tADAPTER_ID\tIF_TYPE\tOPER_STATUS\tTX_BPS\tMTU\tIPV4_INDEX\tIPV6_INDEX\n`.
/// A null buffer with zero capacity returns the required size as a negative
/// value. The snapshot is read-only and does not alter adapter configuration.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_network_adapter_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    match adapter_identity_rows() {
        Some(output) => write_utf8_answer(&output, buffer, capacity),
        None => -1,
    }
}

/// The identity rows of every adapter that reports an id, in the order Windows
/// lists them. A chain longer than the loop allows is truncated here, which is
/// how this snapshot has always answered.
fn adapter_identity_rows() -> Option<String> {
    let block = AdapterBlock::load(identity_flags())?;
    let mut output = String::new();
    let mut current = block.head();
    for _ in 0..ADAPTER_COUNT_LIMIT {
        if current.is_null() {
            break;
        }
        // SAFETY: `head`/`Next` are pointers the helper returned and `entry`
        // proves the address is inside the block before the record is copied.
        let item = unsafe { block.entry(current)? };
        output.push_str(&unsafe { adapter_identity_row(&block, &item)? });
        current = item.Next;
    }
    if output.is_empty() {
        output.push('\n');
    }
    Some(output)
}

/// The identity snapshot asks the helper for names and link state only.
fn identity_flags() -> GET_ADAPTERS_ADDRESSES_FLAGS {
    GAA_FLAG_SKIP_ANYCAST
        | GAA_FLAG_SKIP_DNS_SERVER
        | GAA_FLAG_SKIP_MULTICAST
        | GAA_FLAG_SKIP_UNICAST
}

/// One identity row, or an empty text for an adapter that reports no id (which
/// is how the skip shows up in the output). `None` is the `-1` answer.
unsafe fn adapter_identity_row(
    block: &AdapterBlock,
    item: &IP_ADAPTER_ADDRESSES_LH,
) -> Option<String> {
    use std::fmt::Write;

    let name = clean_field(read_wide(block, item.FriendlyName));
    let id = adapter_id(block, item)?;
    if id.is_empty() {
        return Some(String::new());
    }
    let mut row = String::new();
    let _ = writeln!(
        row,
        "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}",
        name,
        clean_field(id),
        item.IfType,
        item.OperStatus.0,
        item.TransmitLinkSpeed,
        item.Mtu,
        item.Anonymous1.Anonymous.IfIndex,
        item.Ipv6IfIndex
    );
    Some(row)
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

#[cfg(test)]
mod tests {
    use super::*;
    use windows::Win32::NetworkManagement::Ndis::IF_OPER_STATUS;

    fn block_over(bytes: Vec<u8>) -> AdapterBlock {
        let base = bytes.as_ptr() as usize;
        let end = base + bytes.len();
        AdapterBlock {
            adapters: bytes,
            base,
            end,
        }
    }

    #[test]
    fn an_identity_row_keeps_the_eight_columns_and_cleans_the_text() {
        let mut bytes = vec![0u8; 64];
        bytes[..5].copy_from_slice(b"eth0\0");
        let name = [0x0041u16, 0x0009, 0x0042, 0];
        for (index, unit) in name.iter().enumerate() {
            let at = 8 + index * 2;
            bytes[at..at + 2].copy_from_slice(&unit.to_ne_bytes());
        }
        let block = block_over(bytes);
        let mut item: IP_ADAPTER_ADDRESSES_LH = unsafe { std::mem::zeroed() };
        item.AdapterName = windows::core::PSTR(block.base as *mut u8);
        item.FriendlyName = windows::core::PWSTR((block.base + 8) as *mut u16);
        item.IfType = 6;
        item.OperStatus = IF_OPER_STATUS(1);
        item.TransmitLinkSpeed = 1_000_000_000;
        item.Mtu = 1500;
        item.Anonymous1.Anonymous.IfIndex = 3;
        item.Ipv6IfIndex = 7;

        let row = unsafe { adapter_identity_row(&block, &item) }.expect("řádek");
        // The tab inside the name would split the record, so it is cleaned away.
        assert_eq!(row, "A B\teth0\t6\t1\t1000000000\t1500\t3\t7\n");
    }

    #[test]
    fn an_adapter_without_an_id_produces_no_row() {
        let block = block_over(vec![0u8; 8]);
        let item: IP_ADAPTER_ADDRESSES_LH = unsafe { std::mem::zeroed() };
        assert_eq!(
            unsafe { adapter_identity_row(&block, &item) }.as_deref(),
            Some("")
        );
    }
}
