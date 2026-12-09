//! MTU discovery and application: the gateway/DNS/unicast snapshot plus the
//! per-interface MTU read and write.

use windows::Win32::NetworkManagement::IpHelper::{
    GetAdaptersAddresses, GetIpInterfaceEntry, SetIpInterfaceEntry, GAA_FLAG_INCLUDE_GATEWAYS,
    GAA_FLAG_SKIP_ANYCAST, GAA_FLAG_SKIP_MULTICAST, IP_ADAPTER_ADDRESSES_LH,
    IP_ADAPTER_UNICAST_ADDRESS_LH, MIB_IPINTERFACE_ROW,
};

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
