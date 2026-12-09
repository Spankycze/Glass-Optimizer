use super::*;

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
    match render_mtu_snapshot() {
        Some(output) => write_utf8_answer(&output, buffer, capacity),
        None => -1,
    }
}

/// Gateway-aware flag set: this snapshot reports gateways, nothing else.
fn mtu_flags() -> GET_ADAPTERS_ADDRESSES_FLAGS {
    GAA_FLAG_SKIP_ANYCAST | GAA_FLAG_SKIP_MULTICAST | GAA_FLAG_INCLUDE_GATEWAYS
}

/// Bounds on the linked lists one table can carry, so a cycle ends the run
/// instead of the process.
const ADDRESS_COUNT_LIMIT: usize = 64;

/// The whole snapshot, or `None` for the `-1` answer: no table, or one whose
/// pointers do not stay inside the buffer the IP helper filled.
fn render_mtu_snapshot() -> Option<String> {
    let block = AdapterBlock::load(mtu_flags())?;
    let mut output = String::new();
    let mut current = block.head();
    for _ in 0..ADAPTER_COUNT_LIMIT {
        if current.is_null() {
            break;
        }
        // SAFETY: `head`/`Next` are pointers the helper returned and `entry`
        // proves the address is inside the block before the struct is copied.
        let item = unsafe { block.entry(current)? };
        output.push_str(&unsafe { adapter_row(&block, &item)? });
        current = item.Next;
    }
    // A chain longer than the loop allows is not a table this build can read.
    if !current.is_null() {
        return None;
    }
    if output.is_empty() {
        output.push('\n');
    }
    Some(output)
}

/// One record, or an empty text for an adapter that reports no id (which is how
/// the skip shows up in the output). `None` is the `-1` answer.
unsafe fn adapter_row(block: &AdapterBlock, item: &IP_ADAPTER_ADDRESSES_LH) -> Option<String> {
    use std::fmt::Write;

    let name = clean_field(read_wide(block, item.FriendlyName));
    let description = clean_field(read_wide(block, item.Description));
    let gateway = gateway_address(block, item)?;
    let dns = dns_servers(block, item)?;
    let (ipv4_unicast, ipv6_unicast_count) = unicast_summary(block, item)?;
    let id = adapter_id(block, item)?;
    if id.is_empty() {
        return Some(String::new());
    }
    let mut row = String::new();
    let _ = writeln!(
        row,
        "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}",
        name,
        description,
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
    Some(row)
}

fn ipv4_text(bytes: [u8; 4]) -> String {
    format!("{}.{}.{}.{}", bytes[0], bytes[1], bytes[2], bytes[3])
}

/// The IPv4 address a socket address carries, when it is a complete IPv4 one
/// that the block holds in full.
unsafe fn ipv4_bytes(block: &AdapterBlock, address: &SOCKET_ADDRESS) -> Option<[u8; 4]> {
    let pointer = address.lpSockaddr;
    if pointer.is_null()
        || (address.iSockaddrLength as usize) < std::mem::size_of::<SOCKADDR_IN>()
        || !block.contains(pointer.cast(), std::mem::size_of::<SOCKADDR_IN>())
        || (*pointer).sa_family.0 != 2
    {
        return None;
    }
    let sin = std::ptr::read_unaligned(pointer.cast::<SOCKADDR_IN>());
    Some(sin.sin_addr.S_un.S_addr.to_ne_bytes())
}

/// The IPv6 address a socket address carries, when it is a complete IPv6 one
/// that the block holds in full.
unsafe fn ipv6_bytes(block: &AdapterBlock, address: &SOCKET_ADDRESS) -> Option<[u8; 16]> {
    let pointer = address.lpSockaddr;
    if pointer.is_null()
        || (address.iSockaddrLength as usize) < std::mem::size_of::<SOCKADDR_IN6>()
        || !block.contains(pointer.cast(), std::mem::size_of::<SOCKADDR_IN6>())
        || (*pointer).sa_family.0 != 23
    {
        return None;
    }
    let sin6 = std::ptr::read_unaligned(pointer.cast::<SOCKADDR_IN6>());
    Some(sin6.sin6_addr.u.Byte)
}

/// The first usable IPv4 gateway the interface lists, or an empty text. The
/// all-zero and all-ones addresses are the placeholder Windows writes when the
/// interface has no gateway.
unsafe fn gateway_address(block: &AdapterBlock, item: &IP_ADAPTER_ADDRESSES_LH) -> Option<String> {
    let mut pointer = item.FirstGatewayAddress;
    for _ in 0..ADDRESS_COUNT_LIMIT {
        if pointer.is_null() {
            break;
        }
        let entry = block.entry(pointer)?;
        if let Some(bytes) = ipv4_bytes(block, &entry.Address) {
            if bytes != [0, 0, 0, 0] && bytes != [0, 0, 0, 1] {
                return Some(ipv4_text(bytes));
            }
        }
        pointer = entry.Next;
    }
    // A chain the loop could not walk to its end is not a table this build reads.
    if pointer.is_null() {
        Some(String::new())
    } else {
        None
    }
}

/// The DNS servers the interface lists, in the order it reports them, so the
/// managed display order and every before/after fingerprint comparison match.
unsafe fn dns_servers(block: &AdapterBlock, item: &IP_ADAPTER_ADDRESSES_LH) -> Option<Vec<String>> {
    let mut servers = Vec::new();
    let mut pointer = item.FirstDnsServerAddress;
    for _ in 0..ADDRESS_COUNT_LIMIT {
        if pointer.is_null() {
            break;
        }
        let entry = block.entry(pointer)?;
        if let Some(bytes) = ipv4_bytes(block, &entry.Address) {
            if bytes != [0, 0, 0, 0] {
                servers.push(ipv4_text(bytes));
            }
        } else if let Some(bytes) = ipv6_bytes(block, &entry.Address) {
            if bytes != [0; 16] {
                // .NET never renders the zone id for DNS servers, so
                // sin6_scope_id stays out of the string for parity.
                servers.push(std::net::Ipv6Addr::from(bytes).to_string());
            }
        }
        pointer = entry.Next;
    }
    if pointer.is_null() {
        Some(servers)
    } else {
        None
    }
}

/// The IPv4 unicast addresses as one comma-joined text and the IPv6 count, both
/// as the managed snapshot reports them.
unsafe fn unicast_summary(
    block: &AdapterBlock,
    item: &IP_ADAPTER_ADDRESSES_LH,
) -> Option<(String, u32)> {
    let mut ipv4 = String::new();
    let mut ipv6_count = 0u32;
    let mut pointer = item.FirstUnicastAddress;
    for _ in 0..ADAPTER_COUNT_LIMIT {
        if pointer.is_null() {
            break;
        }
        let entry = block.entry(pointer)?;
        if let Some(bytes) = ipv4_bytes(block, &entry.Address) {
            if bytes != [0, 0, 0, 0] {
                if !ipv4.is_empty() {
                    ipv4.push(',');
                }
                ipv4.push_str(&ipv4_text(bytes));
            }
        }
        if let Some(bytes) = ipv6_bytes(block, &entry.Address) {
            if bytes != [0; 16] {
                ipv6_count = ipv6_count.saturating_add(1);
            }
        }
        pointer = entry.Next;
    }
    if pointer.is_null() {
        Some((ipv4, ipv6_count))
    } else {
        None
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use windows::Win32::Networking::WinSock::{ADDRESS_FAMILY, SOCKADDR};

    /// A block over a buffer the test already filled; the address is taken once
    /// so the block keeps pointing at the same allocation.
    fn block_over(bytes: Vec<u8>) -> AdapterBlock {
        let base = bytes.as_ptr() as usize;
        let end = base + bytes.len();
        AdapterBlock {
            adapters: bytes,
            base,
            end,
        }
    }

    fn zeroed_item() -> IP_ADAPTER_ADDRESSES_LH {
        // SAFETY: all-zero is a valid value for this record (null pointers and
        // zeroed counters), and the test only sets a pointer into its block.
        unsafe { std::mem::zeroed() }
    }

    #[test]
    fn the_answer_shape_asks_for_room_before_it_writes() {
        let mut room = [0u8; 8];
        // SAFETY: `room` has the capacity the call is given; the null cases are
        // the ones the ABI calls out as "tell me the size".
        unsafe {
            assert_eq!(write_utf8_answer("ABC", std::ptr::null_mut(), 0), -3);
            assert_eq!(write_utf8_answer("ABC", std::ptr::null_mut(), 8), -1);
            assert_eq!(write_utf8_answer("ABC", room.as_mut_ptr(), 2), -3);
            assert_eq!(write_utf8_answer("ABC", room.as_mut_ptr(), 8), 3);
        }
        assert_eq!(&room[..3], b"ABC");
        assert_eq!(room[3], 0);
    }

    #[test]
    fn a_block_never_reads_outside_its_buffer() {
        let block = block_over(vec![0u8; 8]);
        let base = block.base as *const u8;
        assert!(block.contains(base, 8));
        assert!(!block.contains(base, 9));
        assert!(!block.contains((block.base - 1) as *const u8, 1));
        // SAFETY: each entry address is inside the buffer or refused by the
        // bounds check before anything is read.
        unsafe {
            assert_eq!(block.entry::<u32>(base.cast()), Some(0));
            assert_eq!(block.entry::<u32>((block.base + 6) as *const u32), None);
            assert_eq!(block.entry::<u32>((block.base - 2) as *const u32), None);
        }
        let record = std::mem::size_of::<IP_ADAPTER_ADDRESSES_LH>();
        let small = block_over(vec![0u8; record - 1]);
        assert!(small.head().is_null());
        let full = block_over(vec![0u8; record]);
        assert_eq!(full.head() as usize, full.base);
    }

    #[test]
    fn a_wide_field_stops_at_its_terminator_or_the_block_edge() {
        let units = [0x0041u16, 0x00E4, 0, 0x0058];
        let bytes = units.iter().flat_map(|unit| unit.to_ne_bytes()).collect();
        let block = block_over(bytes);
        let start = windows::core::PWSTR(block.base as *mut u16);
        // SAFETY: every pointer below starts inside the block the test owns.
        unsafe {
            assert_eq!(read_wide(&block, start), "Aä");
            let past_terminator = windows::core::PWSTR((block.base as *mut u16).add(3));
            assert_eq!(read_wide(&block, past_terminator), "X");
            let outside = windows::core::PWSTR(block.end as *mut u16);
            assert_eq!(read_wide(&block, outside), "");
            assert_eq!(read_wide(&block, windows::core::PWSTR::null()), "");
        }
    }

    #[test]
    fn an_adapter_id_ends_at_its_nul_and_refuses_a_full_run() {
        let mut terminated = vec![0u8; 8];
        terminated[..4].copy_from_slice(b"eth0");
        let block = block_over(terminated);
        let mut item = zeroed_item();
        item.AdapterName = windows::core::PSTR(block.base as *mut u8);
        // SAFETY: the name points into the block the test owns.
        assert_eq!(
            unsafe { adapter_id(&block, &item) }.as_deref(),
            Some("eth0")
        );

        let unnamed = zeroed_item();
        assert_eq!(unsafe { adapter_id(&block, &unnamed) }.as_deref(), Some(""));

        let outside = IP_ADAPTER_ADDRESSES_LH {
            AdapterName: windows::core::PSTR(block.end as *mut u8),
            ..zeroed_item()
        };
        assert_eq!(unsafe { adapter_id(&block, &outside) }.as_deref(), Some(""));

        // A run of id bytes that leaves the block before any NUL is not an id.
        let cut = block_over(vec![b'a'; 4]);
        let long_name = IP_ADAPTER_ADDRESSES_LH {
            AdapterName: windows::core::PSTR(cut.base as *mut u8),
            ..zeroed_item()
        };
        assert_eq!(unsafe { adapter_id(&cut, &long_name) }, None);

        // Neither is a full 4096-byte run with no terminator.
        let full = block_over(vec![b'x'; ADAPTER_ID_LIMIT]);
        let unterminated = IP_ADAPTER_ADDRESSES_LH {
            AdapterName: windows::core::PSTR(full.base as *mut u8),
            ..zeroed_item()
        };
        assert_eq!(unsafe { adapter_id(&full, &unterminated) }, None);
    }

    #[test]
    fn an_ipv4_address_is_read_only_from_a_complete_socket_address() {
        fn socket_block(family: u16, bytes: [u8; 4]) -> AdapterBlock {
            let mut address: SOCKADDR_IN = unsafe { std::mem::zeroed() };
            // Writing a union field is safe; only reading one needs unsafe.
            address.sin_family = ADDRESS_FAMILY(family);
            address.sin_addr.S_un.S_addr = u32::from_ne_bytes(bytes);
            let size = std::mem::size_of::<SOCKADDR_IN>();
            let block = block_over(vec![0u8; size]);
            // SAFETY: the destination is the block's own `size`-byte buffer.
            unsafe {
                std::ptr::copy_nonoverlapping(
                    (&address as *const SOCKADDR_IN).cast::<u8>(),
                    block.base as *mut u8,
                    size,
                );
            }
            block
        }

        let block = socket_block(2, [192, 168, 1, 10]);
        let size = std::mem::size_of::<SOCKADDR_IN>();
        let complete = SOCKET_ADDRESS {
            lpSockaddr: block.base as *mut SOCKADDR,
            iSockaddrLength: size as i32,
        };
        let short = SOCKET_ADDRESS {
            iSockaddrLength: (size - 1) as i32,
            ..complete
        };
        let outside = SOCKET_ADDRESS {
            lpSockaddr: block.end as *mut SOCKADDR,
            ..complete
        };
        let absent = SOCKET_ADDRESS {
            lpSockaddr: std::ptr::null_mut(),
            ..complete
        };
        // SAFETY: the socket addresses point into the block or are refused by
        // its bounds check before the bytes are read.
        unsafe {
            assert_eq!(ipv4_bytes(&block, &complete), Some([192, 168, 1, 10]));
            assert_eq!(ipv4_bytes(&block, &short), None);
            assert_eq!(ipv4_bytes(&block, &outside), None);
            assert_eq!(ipv4_bytes(&block, &absent), None);
            assert_eq!(ipv6_bytes(&block, &complete), None);
        }
        assert_eq!(ipv4_text([192, 168, 1, 10]), "192.168.1.10");

        // A zeroed address is still a complete one; the caller decides that it
        // means "no address".
        let zero = socket_block(2, [0, 0, 0, 0]);
        let zero_socket = SOCKET_ADDRESS {
            lpSockaddr: zero.base as *mut SOCKADDR,
            iSockaddrLength: size as i32,
        };
        assert_eq!(
            unsafe { ipv4_bytes(&zero, &zero_socket) },
            Some([0, 0, 0, 0])
        );

        // Family 23 in the same layout is not an IPv4 address.
        let ipv6_family = socket_block(23, [10, 0, 0, 1]);
        let version6 = SOCKET_ADDRESS {
            lpSockaddr: ipv6_family.base as *mut SOCKADDR,
            iSockaddrLength: (std::mem::size_of::<SOCKADDR_IN6>()) as i32,
        };
        assert_eq!(unsafe { ipv4_bytes(&ipv6_family, &version6) }, None);
    }

    #[test]
    fn a_text_field_drops_the_row_and_line_breaks() {
        assert_eq!(
            clean_field("Intel(R)\tEthernet\r\nConnection".to_owned()),
            "Intel(R) Ethernet  Connection"
        );
        assert_eq!(clean_field(String::new()), "");
    }
}
