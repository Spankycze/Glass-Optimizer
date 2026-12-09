use crate::{service_catalog, write_text};

/// Returns service rows; null/zero capacity sizes and `-1` means inconclusive.
///
/// # Safety
/// A non-null, nonzero-capacity buffer must be writable for its stated length.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_service_catalog_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let text = match std::panic::catch_unwind(service_catalog::read_catalog) {
        Ok(Some(text)) => text,
        _ => return -1,
    };
    let bytes = text.as_bytes();
    let Some(required) = bytes.len().checked_add(1) else {
        return -1;
    };
    if required > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity == 0 {
        return required as isize;
    }
    if capacity < required {
        return -(required as isize);
    }
    // SAFETY: the caller guarantees `capacity` writable bytes at `buffer`, and
    // the branch above proves that `required`, including the terminator, fits.
    unsafe {
        std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
        *buffer.add(bytes.len()) = 0;
    }
    bytes.len() as isize
}

/// Returns raw `name\timagePath\n` rows for services whose registry `Start` is 2.
///
/// `-1` means no complete verdict; another negative value is the exact required
/// buffer size including its terminator. Image paths stay unexpanded so the
/// managed caller can apply the same filters and expansion as before.
///
/// # Safety
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_auto_service_rows_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        // SAFETY: the caller satisfies the pointer and buffer contract above.
        let Some(text) = service_catalog::read_auto_services() else {
            return -1;
        };
        unsafe { write_text(&text, buffer, capacity) }
    })
    .unwrap_or(-1)
}
