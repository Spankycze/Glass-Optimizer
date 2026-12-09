/// Compares two binary-encoded startup locators:
/// `[i32 hive][i32 view][opt_str id][opt_str name][opt_str run_path][opt_str source_kind][opt_str source_id]`.
/// Abstains (`None`) on non-ASCII strings so C# `OrdinalIgnoreCase` handles Unicode folding.
pub(super) fn read_u32_le(buf: &[u8], cursor: &mut usize) -> Option<u32> {
    let end = cursor.checked_add(4)?;
    let bytes: [u8; 4] = buf.get(*cursor..end)?.try_into().ok()?;
    *cursor = end;
    Some(u32::from_le_bytes(bytes))
}

pub(super) fn read_opt_str<'a>(buf: &'a [u8], cursor: &mut usize) -> Option<Option<&'a str>> {
    let raw = read_u32_le(buf, cursor)?;
    if raw == u32::MAX {
        return Some(None);
    }
    let len = raw as usize;
    let end = cursor.checked_add(len)?;
    let slice = buf.get(*cursor..end)?;
    *cursor = end;
    Some(Some(std::str::from_utf8(slice).ok()?))
}

pub(super) fn eq_opt_ascii_ci(a: Option<&str>, b: Option<&str>) -> Option<bool> {
    match (a, b) {
        (None, None) => Some(true),
        (Some(x), Some(y)) => {
            if !x.is_ascii() || !y.is_ascii() {
                return None;
            }
            Some(x.eq_ignore_ascii_case(y))
        }
        _ => Some(false),
    }
}
