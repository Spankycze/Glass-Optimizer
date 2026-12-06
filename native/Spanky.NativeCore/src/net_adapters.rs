use windows::Win32::Foundation::{ERROR_SUCCESS, GetLastError};
use windows::Win32::NetworkManagement::IpHelper::{
    GetAdaptersAddresses, GetIpInterfaceEntry, SetIpInterfaceEntry, GAA_FLAG_INCLUDE_GATEWAYS,
    GAA_FLAG_SKIP_ANYCAST, GAA_FLAG_SKIP_DNS_SERVER, GAA_FLAG_SKIP_MULTICAST,
    GAA_FLAG_SKIP_UNICAST, IP_ADAPTER_ADDRESSES_LH, IP_ADAPTER_UNICAST_ADDRESS_LH,
    MIB_IPINTERFACE_ROW,
};

use crate::{
    cim_read, dns_udp, dns_upstream, emit_cim_rows, firewall, icmp_echo, read_bounded_utf16,
};

/// Reads the resolver table out of the downloaded upstream DNS document as
/// UTF-8 `protocol\taddress\tport\ttls_host\tprovider\n` rows, in the order the
/// managed catalog builder produced them.
///
/// A null buffer with zero capacity returns the required size; `-1` means the
/// input was unusable (empty, over the bound, not UTF-8), which is the caller's
/// signal to parse the text itself rather than an answer of "no resolvers".
/// # Safety
/// `source` must point to `source_length` readable UTF-8 bytes and `buffer` to
/// `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_parse_dns_upstream_utf8(
    buffer: *mut u8,
    capacity: usize,
    source: *const u8,
    source_length: usize,
) -> isize {
    if (buffer.is_null() && capacity != 0) || source.is_null() {
        return -1;
    }
    // The upstream document is a source file, so a megabyte is already far
    // past anything the real feed carries; more than that is not this parser's
    // input and the caller keeps its own answer.
    if source_length == 0 || source_length > 8 * 1024 * 1024 {
        return -1;
    }
    let Ok(text) = std::str::from_utf8(std::slice::from_raw_parts(source, source_length)) else {
        return -1;
    };
    let bytes = match dns_upstream::rows(text) {
        Some(bytes) => bytes,
        // An argument the row format cannot carry, or a document this parser
        // was not written for: the caller keeps its own answer.
        None => return -1,
    };
    let required = bytes.len().saturating_add(1);
    if required > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity == 0 {
        return required as isize;
    }
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Reads global RSS, receive-window auto-tuning and ECN state.
/// Returns `-1` unless all three values are available and recognized.
///
/// # Safety
/// All out pointers must be writable for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_tcp_global_state(
    rss: *mut i32,
    auto_tuning: *mut i32,
    ecn: *mut i32,
) -> i32 {
    if rss.is_null()
        || auto_tuning.is_null()
        || ecn.is_null()
        || !rss.is_aligned()
        || !auto_tuning.is_aligned()
        || !ecn.is_aligned()
    {
        return -1;
    }
    // SAFETY: the caller guarantees writable, aligned storage for all outputs.
    unsafe {
        rss.write(-1);
        auto_tuning.write(-1);
        ecn.write(-1);
    }
    let Ok(Some((rss_state, auto_tuning_state, ecn_state))) =
        std::panic::catch_unwind(cim_read::tcp_global_state)
    else {
        return -1;
    };
    // SAFETY: the pointers were checked above and remain valid for this call.
    unsafe {
        rss.write(rss_state);
        auto_tuning.write(auto_tuning_state);
        ecn.write(ecn_state);
    }
    0
}

/// Reads the active profile mask and the Domain/Private/Public enabled mask.
/// Returns `-1` when COM cannot supply a complete snapshot.
///
/// # Safety
/// Both out pointers must be writable for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_firewall_state(active: *mut i32, enabled: *mut u32) -> i32 {
    if active.is_null() || enabled.is_null() {
        return -1;
    }
    // SAFETY: the caller guarantees writable, aligned storage for both outputs.
    unsafe {
        active.write(-1);
        enabled.write(0);
    }
    match std::panic::catch_unwind(firewall::snapshot) {
        Ok(Some((active_profiles, enabled_mask))) => {
            // SAFETY: the pointers passed the null check above and remain valid
            // for this call, so these writes satisfy the FFI contract.
            unsafe {
                active.write(active_profiles);
                enabled.write(enabled_mask);
            }
            0
        }
        _ => -1,
    }
}

/// Enables or disables all three firewall profiles and reads every profile back.
/// Returns `0` only for a verified match, `-1` when COM is unavailable.
///
/// # Safety
/// This function has no pointer parameters.
#[no_mangle]
pub extern "C" fn spanky_set_firewall_all_profiles(enabled: i32) -> i32 {
    std::panic::catch_unwind(|| firewall::set_all(enabled != 0)).unwrap_or(-1)
}

/// Flushes the DNS resolver cache, which is the only thing `ipconfig /flushdns`
/// does. Returns `0` on success and a non-zero code when the resolver refused or
/// the entry point could not be resolved, so the caller keeps its process
/// fallback. No resolver setting is read or written.
#[no_mangle]
pub extern "C" fn spanky_flush_dns_cache() -> i32 {
    use windows::Win32::Foundation::HMODULE;
    use windows::Win32::System::LibraryLoader::{
        GetProcAddress, LoadLibraryExW, LOAD_LIBRARY_SEARCH_SYSTEM32,
    };
    type Flush = unsafe extern "system" fn() -> windows::core::BOOL;
    // `LoadLibraryExW` pins the module for the life of the process, and
    // `DnsFlushResolverCache` is not in the metadata of the pinned `windows`
    // crate, so it is late-bound the way the other optional entry points are.
    static ENTRY: std::sync::OnceLock<Option<Flush>> = std::sync::OnceLock::new();
    let flush = *ENTRY.get_or_init(|| {
        let name: Vec<u16> = "dnsapi.dll"
            .encode_utf16()
            .chain(std::iter::once(0))
            .collect();
        let module: Option<HMODULE> = unsafe {
            LoadLibraryExW(
                windows::core::PCWSTR(name.as_ptr()),
                None,
                LOAD_LIBRARY_SEARCH_SYSTEM32,
            )
        }
        .ok();
        let address = module.and_then(|module| unsafe {
            GetProcAddress(
                module,
                windows::core::PCSTR(c"DnsFlushResolverCache".as_ptr().cast()),
            )
        })?;
        // FARPROC carries the system ABI, which is the ABI of this entry point.
        Some(unsafe { std::mem::transmute_copy(&address) })
    });
    let Some(flush) = flush else {
        return 127;
    };
    if unsafe { flush() }.as_bool() {
        return 0;
    }
    // A refused flush carries a Win32 error; a zero one still means no verdict.
    match unsafe { GetLastError() } {
        ERROR_SUCCESS => 1,
        other => other.0 as i32,
    }
}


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

/// Returns adapter data needed by MTU discovery and DNS inspection: IPv4
/// gateway, DNS servers and the IPv4 unicast addresses of every interface.
/// Records are
/// `NAME\tDESCRIPTION\tTYPE\tUP\tSPEED\tMTU\tIPV4_INDEX\tIPV6_INDEX\tGATEWAY\tDNS_CSV\tIPV6_UNICAST_COUNT\tIPV4_UNICAST_CSV\n`.
/// `GATEWAY` is the first IPv4 gateway the interface reports, with the unusable
/// `0.0.0.0` and `0.0.0.1` placeholders skipped. `DNS_CSV` keeps the order the
/// interface reports, so the managed display order and before/after comparisons
/// stay identical to the operating system.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_mtu_adapter_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use std::fmt::Write;
    use windows::Win32::NetworkManagement::IpHelper::{
        IP_ADAPTER_DNS_SERVER_ADDRESS_XP, IP_ADAPTER_GATEWAY_ADDRESS_LH,
    };
    use windows::Win32::Networking::WinSock::{SOCKADDR, SOCKADDR_IN, SOCKADDR_IN6};

    let flags = GAA_FLAG_SKIP_ANYCAST | GAA_FLAG_SKIP_MULTICAST | GAA_FLAG_INCLUDE_GATEWAYS;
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
    let Some(end) = base.checked_add(adapters.len()) else {
        return -1;
    };
    let within = |ptr: *const u8, length: usize| {
        let address = ptr as usize;
        address >= base && address.checked_add(length).is_some_and(|v| v <= end)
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
        if address < base
            || address
                .checked_add(std::mem::size_of::<IP_ADAPTER_ADDRESSES_LH>())
                .is_none_or(|v| v > end)
        {
            return -1;
        }
        let item = std::ptr::read_unaligned(current);
        let read_wide = |ptr: windows::core::PWSTR| -> String {
            if ptr.is_null() || !within(ptr.0.cast(), 2) {
                return String::new();
            }
            let mut length = 0usize;
            while length < 512 && within(ptr.0.add(length).cast(), 2) && *ptr.0.add(length) != 0 {
                length += 1;
            }
            String::from_utf16_lossy(std::slice::from_raw_parts(ptr.0, length))
        };
        let name = read_wide(item.FriendlyName);
        let description = read_wide(item.Description);
        let clean = |value: String| value.replace(['\t', '\r', '\n'], " ");

        let mut gateway = String::new();
        let mut gateway_found = false;
        let mut gw = item.FirstGatewayAddress;
        for _ in 0..64 {
            if gw.is_null() {
                break;
            }
            let ga = gw as usize;
            if ga < base
                || ga
                    .checked_add(std::mem::size_of::<IP_ADAPTER_GATEWAY_ADDRESS_LH>())
                    .is_none_or(|v| v > end)
            {
                return -1;
            }
            let entry = std::ptr::read_unaligned(gw);
            if !entry.Address.lpSockaddr.is_null()
                && entry.Address.iSockaddrLength as usize >= std::mem::size_of::<SOCKADDR_IN>()
                && within(
                    entry.Address.lpSockaddr.cast(),
                    std::mem::size_of::<SOCKADDR_IN>(),
                )
                && (*entry.Address.lpSockaddr).sa_family.0 == 2
            {
                let sin = std::ptr::read_unaligned(entry.Address.lpSockaddr.cast::<SOCKADDR_IN>());
                let bytes = sin.sin_addr.S_un.S_addr.to_ne_bytes();
                if bytes != [0, 0, 0, 0] && bytes != [0, 0, 0, 1] {
                    let _ = write!(
                        gateway,
                        "{}.{}.{}.{}",
                        bytes[0], bytes[1], bytes[2], bytes[3]
                    );
                    gateway_found = true;
                    break;
                }
            }
            gw = entry.Next;
        }
        if !gw.is_null() && !gateway_found {
            return -1;
        }

        let mut dns = Vec::new();
        let mut dns_ptr = item.FirstDnsServerAddress;
        for _ in 0..64 {
            if dns_ptr.is_null() {
                break;
            }
            let da = dns_ptr as usize;
            if da < base
                || da
                    .checked_add(std::mem::size_of::<IP_ADAPTER_DNS_SERVER_ADDRESS_XP>())
                    .is_none_or(|v| v > end)
            {
                return -1;
            }
            let entry = std::ptr::read_unaligned(dns_ptr);
            if !entry.Address.lpSockaddr.is_null()
                && entry.Address.iSockaddrLength >= std::mem::size_of::<SOCKADDR>() as i32
                && within(
                    entry.Address.lpSockaddr.cast(),
                    std::mem::size_of::<SOCKADDR>(),
                )
            {
                let family = (*entry.Address.lpSockaddr).sa_family.0;
                if family == 2
                    && entry.Address.iSockaddrLength as usize >= std::mem::size_of::<SOCKADDR_IN>()
                    && within(
                        entry.Address.lpSockaddr.cast(),
                        std::mem::size_of::<SOCKADDR_IN>(),
                    )
                {
                    let sin =
                        std::ptr::read_unaligned(entry.Address.lpSockaddr.cast::<SOCKADDR_IN>());
                    let b = sin.sin_addr.S_un.S_addr.to_ne_bytes();
                    if b != [0, 0, 0, 0] {
                        dns.push(format!("{}.{}.{}.{}", b[0], b[1], b[2], b[3]));
                    }
                } else if family == 23
                    && entry.Address.iSockaddrLength as usize >= std::mem::size_of::<SOCKADDR_IN6>()
                    && within(
                        entry.Address.lpSockaddr.cast(),
                        std::mem::size_of::<SOCKADDR_IN6>(),
                    )
                {
                    let sin6 =
                        std::ptr::read_unaligned(entry.Address.lpSockaddr.cast::<SOCKADDR_IN6>());
                    let bytes = sin6.sin6_addr.u.Byte;
                    if bytes != [0; 16] {
                        // .NET never renders the zone id for DNS servers, so
                        // sin6_scope_id stays out of the string for parity.
                        dns.push(std::net::Ipv6Addr::from(bytes).to_string());
                    }
                }
            }
            dns_ptr = entry.Next;
        }
        if !dns_ptr.is_null() {
            return -1;
        }
        // The list stays in the order the interface reports it, so the managed
        // display order and every before/after fingerprint comparison match the
        // operating system instead of a re-sorted copy of it.

        let mut ipv6_unicast_count = 0u32;
        let mut ipv4_unicast = String::new();
        let mut unicast = item.FirstUnicastAddress;
        for _ in 0..256 {
            if unicast.is_null() {
                break;
            }
            let ua = unicast as usize;
            if ua < base
                || ua
                    .checked_add(std::mem::size_of::<IP_ADAPTER_UNICAST_ADDRESS_LH>())
                    .is_none_or(|v| v > end)
            {
                return -1;
            }
            let entry = std::ptr::read_unaligned(unicast);
            if !entry.Address.lpSockaddr.is_null()
                && entry.Address.iSockaddrLength as usize >= std::mem::size_of::<SOCKADDR_IN>()
                && within(
                    entry.Address.lpSockaddr.cast(),
                    std::mem::size_of::<SOCKADDR_IN>(),
                )
                && (*entry.Address.lpSockaddr).sa_family.0 == 2
            {
                let sin = std::ptr::read_unaligned(entry.Address.lpSockaddr.cast::<SOCKADDR_IN>());
                let bytes = sin.sin_addr.S_un.S_addr.to_ne_bytes();
                if bytes != [0, 0, 0, 0] {
                    if !ipv4_unicast.is_empty() {
                        ipv4_unicast.push(',');
                    }
                    let _ = write!(
                        ipv4_unicast,
                        "{}.{}.{}.{}",
                        bytes[0], bytes[1], bytes[2], bytes[3]
                    );
                }
            }
            if !entry.Address.lpSockaddr.is_null()
                && entry.Address.iSockaddrLength as usize >= std::mem::size_of::<SOCKADDR_IN6>()
                && within(
                    entry.Address.lpSockaddr.cast(),
                    std::mem::size_of::<SOCKADDR_IN6>(),
                )
                && (*entry.Address.lpSockaddr).sa_family.0 == 23
            {
                let sin6 =
                    std::ptr::read_unaligned(entry.Address.lpSockaddr.cast::<SOCKADDR_IN6>());
                if sin6.sin6_addr.u.Byte != [0; 16] {
                    ipv6_unicast_count = ipv6_unicast_count.saturating_add(1);
                }
            }
            unicast = entry.Next;
        }
        if !unicast.is_null() {
            return -1;
        }
        let mut id_bytes = Vec::new();
        if !item.AdapterName.is_null() && within(item.AdapterName.0.cast(), 1) {
            for index in 0..4096usize {
                let ptr = item.AdapterName.0.cast::<u8>().add(index);
                if !within(ptr, 1) {
                    return -1;
                }
                let byte = *ptr;
                if byte == 0 {
                    break;
                }
                id_bytes.push(byte);
                if index == 4095 {
                    return -1;
                }
            }
        }
        let id = String::from_utf8_lossy(&id_bytes).into_owned();
        if !id.is_empty() {
            let _ = writeln!(
                output,
                "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}",
                clean(name),
                clean(description),
                item.IfType,
                u8::from(item.OperStatus.0 == 1),
                item.TransmitLinkSpeed,
                item.Mtu,
                item.Anonymous1.Anonymous.IfIndex,
                item.Ipv6IfIndex,
                gateway,
                dns.join(","),
                ipv6_unicast_count,
                ipv4_unicast
            );
        }
        current = item.Next;
    }
    if !current.is_null() {
        return -1;
    }
    if output.is_empty() {
        output.push('\n');
    }
    let bytes = output.as_bytes();
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        return if capacity == 0 {
            -(bytes.len() as isize)
        } else {
            -1
        };
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

/// Reads one IP interface MTU for the specified family and interface index.
///
/// # Safety
/// `mtu` must point to one writable `u32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_get_interface_mtus(
    interface_index: u32,
    family: u16,
    mtu: *mut u32,
) -> i32 {
    if interface_index == 0 || !(family == 2 || family == 23) || mtu.is_null() {
        return 0;
    }
    let mut row = MIB_IPINTERFACE_ROW {
        Family: windows::Win32::Networking::WinSock::ADDRESS_FAMILY(family),
        InterfaceIndex: interface_index,
        ..Default::default()
    };
    if GetIpInterfaceEntry(&mut row).0 != 0
        || !(576..=9000).contains(&row.NlMtu)
        || (family == 23 && row.NlMtu < 1280)
    {
        return 0;
    }
    *mtu = row.NlMtu;
    1
}

/// Sends one ICMP echo; returns 0 for no verdict, 1 for loss and 2 for success with RTT in milliseconds.
/// # Safety
/// `target` must be NUL-terminated UTF-16 and `round_trip_ms` must be writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_icmp_echo(
    target: *const u16,
    timeout_ms: u32,
    round_trip_ms: *mut u32,
) -> i32 {
    if round_trip_ms.is_null() {
        return 0;
    }
    let Some(target) = read_bounded_utf16(target, 1023) else {
        return 0;
    };
    let result = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        icmp_echo::echo(&target, timeout_ms)
    }))
    .ok()
    .flatten();
    let Some((success, rtt)) = result else {
        *round_trip_ms = 0;
        return 0;
    };
    *round_trip_ms = if success { rtt } else { 0 };
    if success {
        2
    } else {
        1
    }
}

/// Exchanges one UDP DNS datagram; 0 falls back, 1 returns bytes and 2 reports transport failure.
/// # Safety
/// `address` must be NUL-terminated UTF-16, `request` and `response` must match
/// their lengths, and the output pointers must be writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_dns_udp_query(
    address: *const u16,
    port: u16,
    request: *const u8,
    request_length: usize,
    timeout_ms: u32,
    response: *mut u8,
    response_capacity: usize,
    response_length: *mut usize,
    elapsed_us: *mut u64,
) -> i32 {
    if response_length.is_null() || elapsed_us.is_null() {
        return 0;
    }
    *response_length = 0;
    *elapsed_us = 0;
    if request.is_null()
        || response.is_null()
        || !(12..=512).contains(&request_length)
        || response_capacity < 65_507
        || response_capacity > isize::MAX as usize
        || port == 0
        || !(1..=5000).contains(&timeout_ms)
    {
        return 0;
    }
    let Some(address) = read_bounded_utf16(address, 63) else {
        return 0;
    };
    let request = std::slice::from_raw_parts(request, request_length);
    let response = std::slice::from_raw_parts_mut(response, response_capacity);
    let outcome = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        dns_udp::query(&address, port, request, timeout_ms, response)
    }))
    .ok()
    .flatten();
    let Some(outcome) = outcome else {
        return 0;
    };
    match outcome {
        dns_udp::Outcome::Received {
            len,
            elapsed_us: elapsed,
        } => {
            *response_length = len;
            *elapsed_us = elapsed;
            1
        }
        dns_udp::Outcome::Failed {
            elapsed_us: elapsed,
        } => {
            *elapsed_us = elapsed;
            2
        }
    }
}

/// Sends one bounded IPv4 ICMP echo with the Don't Fragment flag.
/// Returns 1 only for a successful echo reply, otherwise 0.
///
/// # Safety
/// This function has no pointer arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_ipv4_df_echo(
    destination_address: u32,
    payload_bytes: u16,
    timeout_ms: u32,
) -> i32 {
    use windows::Win32::NetworkManagement::IpHelper::{
        IcmpCloseHandle, IcmpCreateFile, IcmpSendEcho, ICMP_ECHO_REPLY, IP_FLAG_DF,
        IP_OPTION_INFORMATION, IP_SUCCESS,
    };

    if destination_address == 0
        || !(548..=1472).contains(&payload_bytes)
        || !(1..=5000).contains(&timeout_ms)
    {
        return 0;
    }

    let Ok(handle) = IcmpCreateFile() else {
        return 0;
    };
    let payload = vec![0u8; payload_bytes as usize];
    let reply_size = std::mem::size_of::<ICMP_ECHO_REPLY>() + payload_bytes as usize;
    let words = reply_size.div_ceil(std::mem::size_of::<usize>());
    let mut reply_storage = vec![0usize; words];
    let reply = reply_storage.as_mut_ptr().cast::<ICMP_ECHO_REPLY>();
    let options = IP_OPTION_INFORMATION {
        Ttl: 64,
        Flags: IP_FLAG_DF as u8,
        ..Default::default()
    };
    let sent = IcmpSendEcho(
        handle,
        destination_address,
        payload.as_ptr().cast(),
        payload_bytes,
        Some(&options),
        reply.cast(),
        reply_size as u32,
        timeout_ms,
    );
    let success = sent > 0 && (*reply).Status == IP_SUCCESS;
    let _ = IcmpCloseHandle(handle);
    i32::from(success)
}

/// Applies one interface MTU, using only the selected IP family and index.
/// This mutating ABI is deliberately narrow; callers must preserve snapshot,
/// authorization, read-back, and rollback policy around it.
///
/// # Safety
/// This function has no pointer arguments; the caller must authorize the network mutation.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_set_interface_mtu(
    interface_index: u32,
    family: u16,
    mtu: u32,
) -> i32 {
    if interface_index == 0
        || !(family == 2 || family == 23)
        || !(576..=9000).contains(&mtu)
        || (family == 23 && mtu < 1280)
    {
        return 0;
    }
    let mut row = MIB_IPINTERFACE_ROW {
        Family: windows::Win32::Networking::WinSock::ADDRESS_FAMILY(family),
        InterfaceIndex: interface_index,
        ..Default::default()
    };
    if GetIpInterfaceEntry(&mut row).0 != 0 {
        return 0;
    }
    row.NlMtu = mtu;
    if family == 2 {
        // GetIpInterfaceEntry reports the dead IPv4 site prefix as 64, which
        // SetIpInterfaceEntry rejects as an invalid parameter (87), so the
        // round-tripped row could never be written back. The field is
        // unsupported for IPv4 and the documented value for a set is zero.
        row.SitePrefixLength = 0;
    }
    if SetIpInterfaceEntry(&mut row).0 == 0 {
        1
    } else {
        0
    }
}
