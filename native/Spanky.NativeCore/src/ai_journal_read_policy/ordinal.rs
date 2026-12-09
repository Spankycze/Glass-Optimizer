use super::*;

/// Uppercase-folded UTF-16 code-unit key matching .NET `StringComparer.OrdinalIgnoreCase`.
pub(super) fn ordinal_ignore_case_key(s: &str) -> Vec<u16> {
    let mut key = Vec::with_capacity(s.len());
    for ch in s.chars() {
        if ch.is_ascii() {
            key.push(ch.to_ascii_uppercase() as u16);
        } else {
            for upper in ch.to_uppercase() {
                let mut buf = [0u16; 2];
                key.extend_from_slice(upper.encode_utf16(&mut buf));
            }
        }
    }
    key
}

pub(super) fn eq_ordinal_ignore_case(a: &str, b: &str) -> bool {
    if a.is_ascii() && b.is_ascii() {
        return a.eq_ignore_ascii_case(b);
    }
    ordinal_ignore_case_key(a) == ordinal_ignore_case_key(b)
}

pub(super) fn cmp_ordinal_ignore_case(a: &str, b: &str) -> Ordering {
    if a.is_ascii() && b.is_ascii() {
        let iter = a
            .bytes()
            .map(|x| x.to_ascii_uppercase())
            .cmp(b.bytes().map(|x| x.to_ascii_uppercase()));
        return iter;
    }
    ordinal_ignore_case_key(a).cmp(&ordinal_ignore_case_key(b))
}
