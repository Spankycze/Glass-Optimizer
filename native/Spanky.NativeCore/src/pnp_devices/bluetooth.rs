pub(crate) fn is_allowed_intel_bluetooth_id(id: &str) -> bool {
    const PREFIX: &str = "USB\\VID_8087&PID_";
    if id.len() >= 256
        || !id
            .get(..PREFIX.len())
            .is_some_and(|p| p.eq_ignore_ascii_case(PREFIX))
    {
        return false;
    }
    let Some(pid) = id.get(PREFIX.len()..PREFIX.len() + 4) else {
        return false;
    };
    id.as_bytes().get(PREFIX.len() + 4) == Some(&b'\\')
        && pid.bytes().all(|b| b.is_ascii_hexdigit())
        && !id.chars().any(char::is_control)
        && !id.contains('"')
}
