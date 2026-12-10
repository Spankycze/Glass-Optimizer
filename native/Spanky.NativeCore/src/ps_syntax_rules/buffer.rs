use crate::net_semantics::is_cs_whitespace;

pub(super) use crate::write_utf8_buffer;

pub(super) fn parse_flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

pub(super) fn trim_cs_whitespace(text: &str) -> &str {
    text.trim_matches(is_cs_whitespace)
}
