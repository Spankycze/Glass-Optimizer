use windows::Win32::Foundation::{GetLastError, ERROR_SUCCESS};
use windows::Win32::NetworkManagement::IpHelper::{
    GetAdaptersAddresses, GetIpInterfaceEntry, SetIpInterfaceEntry, GAA_FLAG_INCLUDE_GATEWAYS,
    GAA_FLAG_SKIP_ANYCAST, GAA_FLAG_SKIP_DNS_SERVER, GAA_FLAG_SKIP_MULTICAST,
    GAA_FLAG_SKIP_UNICAST, GET_ADAPTERS_ADDRESSES_FLAGS, IP_ADAPTER_ADDRESSES_LH,
    MIB_IPINTERFACE_ROW,
};
use windows::Win32::Networking::WinSock::{SOCKADDR_IN, SOCKADDR_IN6, SOCKET_ADDRESS};

use crate::{
    cim_read, dns_udp, dns_upstream, emit_cim_rows, firewall, icmp_echo, read_bounded_utf16,
};

/// The shared answer shape of the text snapshots: `-len` asks the caller for the
/// room, a short buffer gets the same `-len` back, and null with a non-zero
/// capacity is a caller mistake.
unsafe fn write_utf8_answer(output: &str, buffer: *mut u8, capacity: usize) -> isize {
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

/// First allocation `GetAdaptersAddresses` is offered; the retry accepts what it
/// answers instead, up to `ADAPTER_BUFFER_LIMIT`.
const ADAPTER_BUFFER_BYTES: u32 = 15 * 1024;
const ADAPTER_BUFFER_LIMIT: u32 = 16 * 1024 * 1024;
const ERROR_BUFFER_OVERFLOW: u32 = 111;
/// Bounds on the linked lists one table can carry, so a cycle ends the run
/// instead of the process.
const ADAPTER_COUNT_LIMIT: usize = 256;
const WIDE_READ_LIMIT: usize = 512;
const ADAPTER_ID_LIMIT: usize = 4096;

/// A buffer `GetAdaptersAddresses` filled, plus the range every pointer it
/// returned has to stay inside before that pointer may be read.
struct AdapterBlock {
    adapters: Vec<u8>,
    base: usize,
    end: usize,
}

impl AdapterBlock {
    /// Asks for every adapter and retries once with the size the helper asks
    /// for when the first guess was too small. `None` is the `-1` answer.
    fn load(flags: GET_ADAPTERS_ADDRESSES_FLAGS) -> Option<Self> {
        let mut required = ADAPTER_BUFFER_BYTES;
        let mut adapters = vec![0u8; required as usize];
        let mut status = ask_adapters(&mut adapters, flags, &mut required);
        if status == ERROR_BUFFER_OVERFLOW {
            if required == 0 || required > ADAPTER_BUFFER_LIMIT {
                return None;
            }
            adapters = vec![0u8; required as usize];
            status = ask_adapters(&mut adapters, flags, &mut required);
        }
        if status != 0 {
            return None;
        }
        let base = adapters.as_ptr() as usize;
        let end = base.checked_add(adapters.len())?;
        Some(Self {
            adapters,
            base,
            end,
        })
    }

    fn contains(&self, pointer: *const u8, length: usize) -> bool {
        let address = pointer as usize;
        address >= self.base && (address.checked_add(length)).is_some_and(|end| end <= self.end)
    }

    /// A pointer the helper returned, read only once the block proves the whole
    /// struct lies inside it. `None` is the `-1` answer for a table that does
    /// not add up; an unaligned address inside the block is legal.
    unsafe fn entry<T: Copy>(&self, pointer: *const T) -> Option<T> {
        let address = pointer as usize;
        let size = std::mem::size_of::<T>();
        if address < self.base || (address.checked_add(size)).is_none_or(|end| end > self.end) {
            return None;
        }
        Some(std::ptr::read_unaligned(pointer))
    }

    /// The first adapter, or null when the buffer is smaller than one record.
    fn head(&self) -> *mut IP_ADAPTER_ADDRESSES_LH {
        if self.adapters.len() >= std::mem::size_of::<IP_ADAPTER_ADDRESSES_LH>() {
            self.base as *mut IP_ADAPTER_ADDRESSES_LH
        } else {
            std::ptr::null_mut()
        }
    }
}

fn ask_adapters(
    adapters: &mut [u8],
    flags: GET_ADAPTERS_ADDRESSES_FLAGS,
    required: &mut u32,
) -> u32 {
    // SAFETY: `adapters` supplies `adapters.len()` writable bytes and the helper
    // writes no further than the size it reports back.
    unsafe {
        GetAdaptersAddresses(
            0,
            flags,
            None,
            Some(adapters.as_mut_ptr().cast::<IP_ADAPTER_ADDRESSES_LH>()),
            required,
        )
    }
}

/// A NUL-terminated UTF-16 field the block owns, read up to a fixed bound so a
/// missing terminator cannot walk the process past the block.
unsafe fn read_wide(block: &AdapterBlock, pointer: windows::core::PWSTR) -> String {
    if pointer.is_null() || !block.contains(pointer.0.cast(), 2) {
        return String::new();
    }
    let mut length = 0usize;
    while length < WIDE_READ_LIMIT
        && block.contains(pointer.0.add(length).cast(), 2)
        && *pointer.0.add(length) != 0
    {
        length += 1;
    }
    String::from_utf16_lossy(std::slice::from_raw_parts(pointer.0, length))
}

/// One text field without the characters that would break the row or the line.
fn clean_field(value: String) -> String {
    value.replace(['\t', '\r', '\n'], " ")
}

/// The adapter id, which is the interface's NUL-terminated ANSI name. An adapter
/// without one is skipped; a run of 4096 bytes with no terminator is not an id.
unsafe fn adapter_id(block: &AdapterBlock, item: &IP_ADAPTER_ADDRESSES_LH) -> Option<String> {
    let name = item.AdapterName;
    if name.is_null() || !block.contains(name.0.cast(), 1) {
        return Some(String::new());
    }
    let mut bytes = Vec::new();
    for index in 0..ADAPTER_ID_LIMIT {
        let pointer = name.0.cast::<u8>().add(index);
        if !block.contains(pointer, 1) {
            return None;
        }
        let byte = *pointer;
        if byte == 0 {
            return Some(String::from_utf8_lossy(&bytes).into_owned());
        }
        bytes.push(byte);
    }
    None
}

mod adapters;
mod dns;
mod firewall_state;
mod mtu;
mod probes;
mod tcp;
