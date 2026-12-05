//! ICMP echo requests through the Windows IP Helper and Winsock APIs.

use windows::core::PCWSTR;
use windows::Win32::Foundation::HANDLE;
use windows::Win32::NetworkManagement::IpHelper::{
    Icmp6CreateFile, Icmp6ParseReplies, Icmp6SendEcho2, IcmpCloseHandle, IcmpCreateFile,
    IcmpSendEcho, ICMPV6_ECHO_REPLY_LH, ICMP_ECHO_REPLY, IP_OPTION_INFORMATION, IP_SUCCESS,
};
use windows::Win32::Networking::WinSock::{
    FreeAddrInfoW, GetAddrInfoW, WSACleanup, WSAStartup, ADDRINFOW, AF_INET, AF_INET6, AF_UNSPEC,
    SOCKADDR_IN, SOCKADDR_IN6, SOCK_DGRAM, WSADATA,
};

const PAYLOAD_BYTES: usize = 32;
const REPLY_BYTES: usize =
    (if std::mem::size_of::<ICMPV6_ECHO_REPLY_LH>() > std::mem::size_of::<ICMP_ECHO_REPLY>() {
        std::mem::size_of::<ICMPV6_ECHO_REPLY_LH>()
    } else {
        std::mem::size_of::<ICMP_ECHO_REPLY>()
    }) + PAYLOAD_BYTES
        + 64;

struct Winsock;

impl Winsock {
    fn new() -> Option<Self> {
        let mut data = WSADATA::default();
        (unsafe { WSAStartup(0x0202, &mut data) } == 0).then_some(Self)
    }
}

impl Drop for Winsock {
    fn drop(&mut self) {
        unsafe { WSACleanup() };
    }
}

struct AddrInfos(*mut ADDRINFOW);

impl Drop for AddrInfos {
    fn drop(&mut self) {
        unsafe { FreeAddrInfoW(Some(self.0)) };
    }
}

struct IcmpHandle(HANDLE);

impl Drop for IcmpHandle {
    fn drop(&mut self) {
        let _ = unsafe { IcmpCloseHandle(self.0) };
    }
}

enum Destination {
    V4(SOCKADDR_IN),
    V6(SOCKADDR_IN6),
}

fn resolve(target: &str) -> Option<Vec<Destination>> {
    let _winsock = Winsock::new()?;
    let wide: Vec<u16> = target.encode_utf16().chain(std::iter::once(0)).collect();
    let hints = ADDRINFOW {
        ai_family: AF_UNSPEC.0 as i32,
        ai_socktype: SOCK_DGRAM.0,
        ..Default::default()
    };
    let mut first = std::ptr::null_mut();
    if unsafe {
        GetAddrInfoW(
            PCWSTR(wide.as_ptr()),
            PCWSTR::null(),
            Some(&hints),
            &mut first,
        )
    } != 0
    {
        return Some(Vec::new());
    }
    if first.is_null() {
        return None;
    }
    let _addresses = AddrInfos(first);
    let mut result = Vec::new();
    let mut current = first;
    while !current.is_null() {
        // SAFETY: GetAddrInfoW owns this non-null linked list until AddrInfos drops.
        let info = unsafe { &*current };
        if !info.ai_addr.is_null() {
            match info.ai_family {
                family
                    if family == AF_INET.0 as i32
                        && info.ai_addrlen >= std::mem::size_of::<SOCKADDR_IN>() =>
                {
                    // SAFETY: the address length proves the family-specific record exists.
                    result.push(Destination::V4(unsafe {
                        *info.ai_addr.cast::<SOCKADDR_IN>()
                    }));
                }
                family
                    if family == AF_INET6.0 as i32
                        && info.ai_addrlen >= std::mem::size_of::<SOCKADDR_IN6>() =>
                {
                    // SAFETY: the address length proves the family-specific record exists.
                    result.push(Destination::V6(unsafe {
                        *info.ai_addr.cast::<SOCKADDR_IN6>()
                    }));
                }
                _ => {}
            }
        }
        current = info.ai_next;
    }
    Some(result)
}

fn send_v4(
    destination: &SOCKADDR_IN,
    payload: &[u8],
    reply: &mut [usize],
    timeout_ms: u32,
) -> Option<(bool, u32)> {
    let handle = unsafe { IcmpCreateFile().ok()? };
    let options = IP_OPTION_INFORMATION {
        Ttl: 64,
        ..Default::default()
    };
    let sent = unsafe {
        IcmpSendEcho(
            handle,
            destination.sin_addr.S_un.S_addr,
            payload.as_ptr().cast(),
            payload.len() as u16,
            Some(&options),
            reply.as_mut_ptr().cast(),
            std::mem::size_of_val(reply) as u32,
            timeout_ms,
        )
    };
    let _ = unsafe { IcmpCloseHandle(handle) };
    if sent == 0 {
        return Some((false, 0));
    }
    // SAFETY: the reply storage is sized for ICMP_ECHO_REPLY plus the request payload.
    let echo = unsafe { &*reply.as_ptr().cast::<ICMP_ECHO_REPLY>() };
    Some((echo.Status == IP_SUCCESS, echo.RoundTripTime))
}

fn send_v6(
    destination: &SOCKADDR_IN6,
    payload: &[u8],
    reply: &mut [usize],
    timeout_ms: u32,
) -> Option<(bool, u32)> {
    use windows::Win32::Foundation::{CloseHandle, GetLastError, ERROR_IO_PENDING, WAIT_OBJECT_0};
    use windows::Win32::System::Threading::{CreateEventW, WaitForSingleObject};

    let handle = IcmpHandle(unsafe { Icmp6CreateFile().ok()? });
    let event = unsafe { CreateEventW(None, false, false, PCWSTR::null()) }.ok()?;
    let source = SOCKADDR_IN6 {
        sin6_family: AF_INET6,
        ..Default::default()
    };
    let options = IP_OPTION_INFORMATION {
        Ttl: 128,
        ..Default::default()
    };
    let sent = unsafe {
        Icmp6SendEcho2(
            handle.0,
            Some(event),
            None,
            None,
            &source,
            destination,
            payload.as_ptr().cast(),
            payload.len() as u16,
            Some(&options),
            reply.as_mut_ptr().cast(),
            std::mem::size_of_val(reply) as u32,
            timeout_ms,
        )
    };
    let send_error = if sent == 0 {
        unsafe { GetLastError().0 }
    } else {
        0
    };
    if sent == 0 && send_error != ERROR_IO_PENDING.0 {
        drop(handle);
        let _ = unsafe { CloseHandle(event) };
        return Some((false, 0));
    }
    let wait = unsafe { WaitForSingleObject(event, timeout_ms.saturating_add(250)) };
    // Close the ICMP handle before closing the event or returning `reply` so any
    // pending async IRP finishes before `event` and `reply` are released.
    drop(handle);
    let _ = unsafe { CloseHandle(event) };
    if wait != WAIT_OBJECT_0 {
        return Some((false, 0));
    }
    if unsafe {
        Icmp6ParseReplies(
            reply.as_mut_ptr().cast(),
            std::mem::size_of_val(reply) as u32,
        )
    } == 0
    {
        return Some((false, 0));
    }
    // SAFETY: the aligned reply storage also covers ICMPV6_ECHO_REPLY_LH and its IPv6 header.
    let echo = unsafe { &*reply.as_ptr().cast::<ICMPV6_ECHO_REPLY_LH>() };
    let success = echo.Status == IP_SUCCESS;
    Some((success, if success { echo.RoundTripTime } else { 0 }))
}

pub fn echo(target: &str, timeout_ms: u32) -> Option<(bool, u32)> {
    if target.is_empty() || timeout_ms == 0 || timeout_ms > 5000 {
        return None;
    }
    let destinations = resolve(target)?;
    let payload = vec![0u8; PAYLOAD_BYTES];
    let mut reply = vec![0usize; REPLY_BYTES.div_ceil(std::mem::size_of::<usize>())];
    let mut last_rtt = 0;
    for destination in destinations {
        let result = match destination {
            Destination::V4(address) => send_v4(&address, &payload, &mut reply, timeout_ms),
            Destination::V6(address) => send_v6(&address, &payload, &mut reply, timeout_ms),
        };
        match result {
            Some((true, rtt)) => return Some((true, rtt)),
            Some((false, rtt)) => last_rtt = rtt,
            None => return None,
        }
    }
    Some((false, last_rtt))
}
