use super::*;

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
