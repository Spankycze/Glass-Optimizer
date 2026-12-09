//! Live probes: the ICMP echo, the UDP DNS datagram and the IPv4 Don't
//! Fragment echo.

use crate::{dns_udp, icmp_echo, read_bounded_utf16};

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
