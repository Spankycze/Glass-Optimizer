//! UTF-8 snapshot reads used by the string-returning export wrappers.

use std::io;

const MAX_CIM_TEXT: usize = 4 * 1024 * 1024;

pub(super) fn read_utf8_snapshot(
    mut invoke: impl FnMut(*mut u8, usize) -> isize,
) -> io::Result<String> {
    let mut capacity = 16 * 1024_usize;
    let mut buffer = vec![0_u8; capacity];
    let written = invoke(buffer.as_mut_ptr(), capacity);
    if written >= 0 {
        let written = written as usize;
        if written > capacity {
            return Err(invalid_snapshot());
        }
        return decode_utf8(&buffer[..written]);
    }
    let required = invoke(std::ptr::null_mut(), 0);
    if required >= 0 || required == -1 {
        return Err(io::Error::new(
            io::ErrorKind::NotFound,
            "NativeCore snapshot unavailable",
        ));
    }
    capacity = required.unsigned_abs();
    if capacity == 0 {
        return Ok(String::new());
    }
    if capacity > MAX_CIM_TEXT {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "NativeCore snapshot exceeds the RuntimeHost limit",
        ));
    }
    buffer.resize(capacity, 0);
    let written = invoke(buffer.as_mut_ptr(), capacity);
    if written < 0 || written as usize > capacity {
        return Err(invalid_snapshot());
    }
    decode_utf8(&buffer[..written as usize])
}

fn decode_utf8(bytes: &[u8]) -> io::Result<String> {
    String::from_utf8(bytes.to_vec()).map_err(|_| {
        io::Error::new(
            io::ErrorKind::InvalidData,
            "NativeCore snapshot is not UTF-8",
        )
    })
}

fn invalid_snapshot() -> io::Error {
    io::Error::new(
        io::ErrorKind::InvalidData,
        "NativeCore snapshot changed during read",
    )
}
