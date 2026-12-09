use super::*;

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
