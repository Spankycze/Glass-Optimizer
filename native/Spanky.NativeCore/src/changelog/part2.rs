use super::*;

/// Borrowed state after every pointer, alignment and replay check.
pub(super) unsafe fn usable_feed<'a>(
    handle: *mut Changelog,
    input: *const ChangelogInput,
) -> Option<(&'a mut Changelog, &'a ChangelogInput)> {
    if handle.is_null() || !handle.is_aligned() || input.is_null() || !input.is_aligned() {
        return None;
    }
    let state = unsafe { &mut *handle };
    let input = unsafe { &*input };
    feed_request_is_usable(state, input).then_some((state, input))
}

/// A finished handle, a negative length or a second Full/Detail feed is refused.
pub(super) fn feed_request_is_usable(state: &Changelog, input: &ChangelogInput) -> bool {
    !(state.finished
        || input.length < 0
        || (state.fed && matches!(state.mode, Mode::Full | Mode::Detail)))
}

/// The fed buffer, or `None` when the pointer and length cannot be trusted.
pub(super) unsafe fn feed_text<'a>(input: &ChangelogInput) -> Option<&'a [u16]> {
    if input.length == 0 {
        return Some(&[]);
    }
    if input.text.is_null()
        || !input.text.is_aligned()
        || input.length as usize > isize::MAX as usize / 2
    {
        return None;
    }
    Some(unsafe { std::slice::from_raw_parts(input.text, input.length as usize) })
}

pub(super) fn feed_preview(state: &mut Changelog, text: &[u16]) -> bool {
    state.line(text, 0, 0);
    true
}

pub(super) fn feed_full(state: &mut Changelog, text: &[u16]) -> bool {
    // Replace CRLF with LF then Split('\n'), including the last empty
    // line. A standalone CR is not a separator in NewestFirst.
    let mut lines = text.split(|&u| u == 10).peekable();
    while let Some(line) = lines.next() {
        state.line(crlf_line(line, lines.peek().is_some()), 0, 0);
    }
    true
}

/// Drops the CR of a CRLF pair; the last line keeps its bytes untouched.
pub(super) fn crlf_line(line: &[u16], has_next: bool) -> &[u16] {
    if has_next {
        return line.strip_suffix(&[13]).unwrap_or(line);
    }
    line
}

pub(super) fn feed_index(state: &mut Changelog, input: &ChangelogInput, text: &[u16]) -> bool {
    if !index_offsets_are_usable(input, state.byte_end) {
        return false;
    }
    let line = index_line(text, input.line_start);
    state.line(line, input.line_start, input.following);
    state.byte_end = input.following;
    true
}

pub(super) fn index_offsets_are_usable(input: &ChangelogInput, byte_end: i32) -> bool {
    input.line_start == byte_end && input.following > input.line_start
}

/// One framed line: trailing CR removed, BOM dropped only from the first line.
/// C# frames raw LF-delimited bytes and decodes each line using Encoding.UTF8,
/// retaining its exact invalid-byte replacement rules.
pub(super) fn index_line(text: &[u16], line_start: i32) -> &[u16] {
    let line = text.strip_suffix(&[13]).unwrap_or(text);
    if line_start == 0 {
        return line.strip_prefix(&[0xFEFF]).unwrap_or(line);
    }
    line
}

pub(super) fn feed_detail(state: &mut Changelog, text: &[u16]) -> bool {
    for line in text.split(|&u| u == 10) {
        state.detail.line(line);
    }
    true
}

#[no_mangle]
pub unsafe extern "C" fn spanky_changelog_finish(handle: *mut Changelog, byte_length: i32) -> i32 {
    if handle.is_null() || !handle.is_aligned() {
        return -1;
    }
    let state = &mut *handle;
    if state.finished || (state.mode == Mode::Index && byte_length != state.byte_end) {
        return -1;
    }
    if state.mode == Mode::Detail {
        state.entries.push(Section {
            title: Vec::new(),
            body: state.detail.take(),
            version: None,
            position: 0,
            start: 0,
            end: 0,
        });
    } else {
        state.finish_section(byte_length);
    }
    if matches!(state.mode, Mode::Full | Mode::Index) {
        state.entries.sort_unstable_by(|a, b| {
            let order = b.version.cmp(&a.version);
            if order == Ordering::Equal {
                a.position.cmp(&b.position)
            } else {
                order
            }
        });
    }
    state.finished = true;
    i32::try_from(state.entries.len()).unwrap_or(-1)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_changelog_get(
    handle: *const Changelog,
    index: i32,
    output: *mut ChangelogEntry,
) -> i32 {
    if handle.is_null()
        || !handle.is_aligned()
        || output.is_null()
        || !output.is_aligned()
        || index < 0
    {
        return -1;
    }
    let state = &*handle;
    if !state.finished {
        return -1;
    }
    let Some(entry) = state.entries.get(index as usize) else {
        return -1;
    };
    let (Ok(title_length), Ok(body_length)) = (
        i32::try_from(entry.title.len()),
        i32::try_from(entry.body.len()),
    ) else {
        return -1;
    };
    let [major, minor, build] = entry.version.unwrap_or([-1; 3]);
    *output = ChangelogEntry {
        title: entry.title.as_ptr(),
        body: entry.body.as_ptr(),
        title_length,
        body_length,
        major,
        minor,
        build,
        position: entry.position,
        body_start: entry.start,
        body_end: entry.end,
    };
    1
}

#[no_mangle]
pub unsafe extern "C" fn spanky_changelog_destroy(handle: *mut Changelog) {
    if !handle.is_null() && handle.is_aligned() {
        drop(Box::from_raw(handle));
    }
}
