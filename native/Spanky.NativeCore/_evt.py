p = 'src/event_log.rs'
s = open(p, encoding='utf-8', newline='').read()

old_grow = '''                if code == ERROR_INSUFFICIENT_BUFFER.0 || code == ERROR_MORE_DATA.0 {
                    let required = (used as usize).max(1);
                    let grown = required.saturating_add(16).max(buffer.len() * 2);
                    if grown > MAX_NAME_UNITS || grown <= buffer.len() {
                        verdict = None;
                        break;
                    }
                    buffer = vec![0u16; grown];
                    continue;
                }'''
new_grow = '''                if code == ERROR_INSUFFICIENT_BUFFER.0 || code == ERROR_MORE_DATA.0 {
                    let Some(grown) = grown_name_units(used, buffer.len()) else {
                        verdict = None;
                        break;
                    };
                    buffer = vec![0u16; grown];
                    continue;
                }'''
assert s.count(old_grow) == 1
s = s.replace(old_grow, new_grow)

old_name = '''        let Some(end) = buffer.iter().position(|&unit| unit == 0) else {
            verdict = None;
            break;
        };
        if end == 0 || end > 255 {
            verdict = None;
            break;
        }
        let name = String::from_utf16_lossy(&buffer[..end]);
        // A name carrying a tab or a line break cannot survive the one-cell
        // grammar, and the API never produces one; refusing is fail-closed.
        if name.contains(['\t', '\r', '\n', '\0']) {
            verdict = None;
            break;
        }'''
new_name = '''        let Some(name) = channel_name(&buffer) else {
            verdict = None;
            break;
        };'''
assert s.count(old_name) == 1, 'name block'
s = s.replace(old_name, new_name)

anchor = '''/// `wevtutil.exe cl <channel>` without `/bu:` is one `EvtClearLog` call'''
helpers = '''/// The next buffer size when the API asked for a larger one, or `None` when the
/// request cannot be honoured without guessing.
fn grown_name_units(required: u32, current: usize) -> Option<usize> {
    let wanted = (required as usize).max(1);
    let grown = wanted.saturating_add(16).max(current * 2);
    if grown > MAX_NAME_UNITS || grown <= current {
        return None;
    }
    Some(grown)
}

/// The channel name the API just wrote, or `None` when the buffer does not hold
/// a name this walk may report: no terminator, an impossible length, or a
/// character the one-cell row grammar cannot carry.
fn channel_name(buffer: &[u16]) -> Option<String> {
    let end = buffer.iter().position(|&unit| unit == 0)?;
    if end == 0 || end > MAX_CHANNEL_UNITS {
        return None;
    }
    let name = String::from_utf16_lossy(&buffer[..end]);
    if name.contains(['\t', '\r', '\n', '\0']) {
        return None;
    }
    Some(name)
}

''' + anchor
assert s.count(anchor) == 1
s = s.replace(anchor, helpers)
open(p, 'w', encoding='utf-8', newline='').write(s)
print('channel name steps extracted')
