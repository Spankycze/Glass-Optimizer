//! Trusted MMDevices endpoint paths: Render/Capture prefix, GUID format (N/D/B/P) and
//! the `FxProperties` tail.

const RENDER_PREFIX: &str =
    "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\MMDevices\\Audio\\Render\\";
const CAPTURE_PREFIX: &str =
    "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\MMDevices\\Audio\\Capture\\";

fn is_ascii_hex(byte: u8) -> bool {
    byte.is_ascii_hexdigit()
}

fn is_dashed_guid(bytes: &[u8]) -> bool {
    if bytes.len() != 36 {
        return false;
    }
    bytes.iter().enumerate().all(|(idx, &b)| match idx {
        8 | 13 | 18 | 23 => b == b'-',
        _ => is_ascii_hex(b),
    })
}

/// Validates .NET `Guid.TryParse` formats N, D, B, and P.
fn is_valid_guid(segment: &str) -> bool {
    let trimmed = segment.trim();
    let bytes = trimmed.as_bytes();
    match bytes.len() {
        // Format N: 32 hex digits
        32 => bytes.iter().all(|&b| is_ascii_hex(b)),
        // Format D: xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx
        36 => is_dashed_guid(bytes),
        // Format B / P: {D} or (D)
        38 => {
            ((bytes[0] == b'{' && bytes[37] == b'}') || (bytes[0] == b'(' && bytes[37] == b')'))
                && is_dashed_guid(&bytes[1..37])
        }
        _ => false,
    }
}

pub(super) fn is_trusted_endpoint_path(path: &str) -> bool {
    if path.trim().is_empty() {
        return false;
    }
    let remaining = if path.len() >= RENDER_PREFIX.len()
        && path.is_char_boundary(RENDER_PREFIX.len())
        && path[..RENDER_PREFIX.len()].eq_ignore_ascii_case(RENDER_PREFIX)
    {
        &path[RENDER_PREFIX.len()..]
    } else if path.len() >= CAPTURE_PREFIX.len()
        && path.is_char_boundary(CAPTURE_PREFIX.len())
        && path[..CAPTURE_PREFIX.len()].eq_ignore_ascii_case(CAPTURE_PREFIX)
    {
        &path[CAPTURE_PREFIX.len()..]
    } else {
        return false;
    };

    let Some(sep) = remaining.find('\\') else {
        return false;
    };
    if sep == 0 {
        return false;
    }
    let guid_part = &remaining[..sep];
    let tail = &remaining[sep + 1..];
    tail.eq_ignore_ascii_case("FxProperties") && is_valid_guid(guid_part)
}
