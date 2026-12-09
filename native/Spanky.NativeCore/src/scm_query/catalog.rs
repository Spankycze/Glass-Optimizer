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
    crate::write_text_query(&text, buffer, capacity)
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
