//! Bundled changelog policies. Text stays UTF-16 (including NUL and lone
//! surrogates); the managed boundary owns file I/O and UTF-8 decoding.
use crate::net_semantics::is_cs_whitespace;
use std::cmp::Ordering;

#[derive(Clone, Copy, PartialEq, Eq)]
enum Mode {
    Preview,
    Full,
    Index,
    Detail,
}

#[derive(Default)]
struct Detail {
    bullet: Option<Vec<u16>>,
    first: Option<Vec<u16>>,
}

impl Detail {
    fn line(&mut self, line: &[u16]) {
        let line = trim(line);
        if self.bullet.is_none() && line.starts_with(&[45, 32]) {
            self.bullet = Some(trim(&line[2..]).to_vec());
        }
        if self.first.is_none() && !line.is_empty() && line[0] != 35 {
            self.first = Some(line.to_vec());
        }
    }

    fn take(&mut self) -> Vec<u16> {
        self.bullet.take().or(self.first.take()).unwrap_or_default()
    }
}

struct Section {
    title: Vec<u16>,
    body: Vec<u16>,
    version: Option<[i32; 3]>,
    position: i32,
    start: i32,
    end: i32,
}

pub struct Changelog {
    mode: Mode,
    limit: usize,
    entries: Vec<Section>,
    current: Option<Section>,
    detail: Detail,
    fed: bool,
    finished: bool,
    byte_end: i32,
}

fn whitespace(u: u16) -> bool {
    char::from_u32(u as u32).is_some_and(is_cs_whitespace)
}

fn trim(mut s: &[u16]) -> &[u16] {
    while s.first().is_some_and(|&u| whitespace(u)) {
        s = &s[1..];
    }
    while s.last().is_some_and(|&u| whitespace(u)) {
        s = &s[..s.len() - 1];
    }
    s
}

fn header(line: &[u16]) -> Option<&[u16]> {
    if !line.starts_with(&[35, 32]) && !line.starts_with(&[35, 35, 32]) {
        return None;
    }
    let hashes = line.iter().take_while(|&&u| u == 35).count();
    Some(trim(&line[hashes..]))
}

// Regex \d uses UnicodeCategory.DecimalDigitNumber per UTF-16 char, NOT
// is_numeric/is_ascii_digit or scalar-value decoding. net_tables' LETTER_DIGIT
// also contains letters, so it cannot supply this narrower category. These BMP
// ranges were read from char.IsDigit on the installed .NET 11.0.0 runtime.
fn digit(u: u16) -> bool {
    matches!(u,
        0x0030..=0x0039 | 0x0660..=0x0669 | 0x06F0..=0x06F9 | 0x07C0..=0x07C9 |
        0x0966..=0x096F | 0x09E6..=0x09EF | 0x0A66..=0x0A6F | 0x0AE6..=0x0AEF |
        0x0B66..=0x0B6F | 0x0BE6..=0x0BEF | 0x0C66..=0x0C6F | 0x0CE6..=0x0CEF |
        0x0D66..=0x0D6F | 0x0DE6..=0x0DEF | 0x0E50..=0x0E59 | 0x0ED0..=0x0ED9 |
        0x0F20..=0x0F29 | 0x1040..=0x1049 | 0x1090..=0x1099 | 0x17E0..=0x17E9 |
        0x1810..=0x1819 | 0x1946..=0x194F | 0x19D0..=0x19D9 | 0x1A80..=0x1A89 |
        0x1A90..=0x1A99 | 0x1B50..=0x1B59 | 0x1BB0..=0x1BB9 | 0x1C40..=0x1C49 |
        0x1C50..=0x1C59 | 0xA620..=0xA629 | 0xA8D0..=0xA8D9 | 0xA900..=0xA909 |
        0xA9D0..=0xA9D9 | 0xA9F0..=0xA9F9 | 0xAA50..=0xAA59 | 0xABF0..=0xABF9 |
        0xFF10..=0xFF19)
}

fn version(title: &[u16]) -> Option<[i32; 3]> {
    // (?<!\d)(\d+\.\d+\.\d+)(?!\d), followed by Version.TryParse.
    // A failed TryParse of the FIRST regex match must not search for another.
    for start in 0..title.len() {
        if !digit(title[start]) || (start > 0 && digit(title[start - 1])) {
            continue;
        }
        let mut at = start;
        let mut parts = [0i32; 3];
        let mut valid = true;
        let mut matched = true;
        for (part, value) in parts.iter_mut().enumerate() {
            let begin = at;
            while at < title.len() && digit(title[at]) {
                if (48..=57).contains(&title[at]) {
                    if let Some(next) = value
                        .checked_mul(10)
                        .and_then(|n| n.checked_add((title[at] - 48) as i32))
                    {
                        *value = next;
                    } else {
                        valid = false;
                    }
                } else {
                    valid = false;
                }
                at += 1;
            }
            if at == begin {
                matched = false;
                break;
            }
            if part < 2 {
                if title.get(at) != Some(&46) {
                    matched = false;
                    break;
                }
                at += 1;
            }
        }
        if matched {
            return valid.then_some(parts);
        }
    }
    None
}

impl Changelog {
    fn finish_section(&mut self, end: i32) {
        let Some(mut section) = self.current.take() else {
            return;
        };
        match self.mode {
            Mode::Preview => {
                section.body = self.detail.take();
                let Some(version) = section.version else {
                    return;
                };
                let at = self.entries.partition_point(|e| e.version > Some(version));
                if at >= self.limit
                    || self
                        .entries
                        .get(at)
                        .is_some_and(|e| e.version == Some(version))
                {
                    return;
                }
                // Bounded top-N: its cutoff never decreases, so an evicted
                // version can never enter again. No unbounded 'seen' set.
                self.entries.insert(at, section);
                if self.entries.len() > self.limit {
                    self.entries.pop();
                }
            }
            Mode::Full => {
                section.body = trim(&section.body).to_vec();
                self.entries.push(section);
            }
            Mode::Index => {
                section.end = end;
                self.entries.push(section);
            }
            Mode::Detail => unreachable!(),
        }
    }

    fn line(&mut self, line: &[u16], start: i32, following: i32) {
        if let Some(title) = header(line) {
            self.finish_section(start);
            self.detail = Detail::default();
            self.current = Some(Section {
                title: title.to_vec(),
                body: Vec::new(),
                version: version(title),
                position: self.entries.len() as i32,
                start: following,
                end: following,
            });
        } else if let Some(section) = &mut self.current {
            match self.mode {
                Mode::Preview if section.version.is_some() => self.detail.line(line),
                Mode::Full => {
                    section.body.extend_from_slice(line);
                    // The existing Windows StringBuilder.AppendLine semantics.
                    section.body.extend_from_slice(&[13, 10]);
                }
                _ => {}
            }
        }
    }
}

/// LPWStr is borrowed for this call only; length is in UTF-16 units.
#[repr(C)]
pub struct ChangelogInput {
    text: *const u16,
    length: i32,
    line_start: i32,
    following: i32,
}

// Managed RustNativeCore.ChangelogInput mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<ChangelogInput>() == 24);

/// Borrowed result slices are valid until destroy; no NUL termination contract.
#[repr(C)]
pub struct ChangelogEntry {
    title: *const u16,
    body: *const u16,
    title_length: i32,
    body_length: i32,
    major: i32,
    minor: i32,
    build: i32,
    position: i32,
    body_start: i32,
    body_end: i32,
}

// Managed RustNativeCore.ChangelogEntry mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<ChangelogEntry>() == 48);

#[no_mangle]
pub extern "C" fn spanky_changelog_create(mode: i32, limit: i32) -> *mut Changelog {
    let mode = match mode {
        0 => Mode::Preview,
        1 => Mode::Full,
        2 => Mode::Index,
        3 => Mode::Detail,
        _ => return std::ptr::null_mut(),
    };
    Box::into_raw(Box::new(Changelog {
        mode,
        limit: limit.max(1) as usize,
        entries: Vec::new(),
        current: None,
        detail: Detail::default(),
        fed: false,
        finished: false,
        byte_end: 0,
    }))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_changelog_feed(
    handle: *mut Changelog,
    input: *const ChangelogInput,
) -> i32 {
    let Some((state, input)) = (unsafe { usable_feed(handle, input) }) else {
        return -1;
    };
    let Some(text) = (unsafe { feed_text(input) }) else {
        return -1;
    };
    let accepted = match state.mode {
        Mode::Preview => feed_preview(state, text),
        Mode::Full => feed_full(state, text),
        Mode::Index => feed_index(state, input, text),
        Mode::Detail => feed_detail(state, text),
    };
    if !accepted {
        return -1;
    }
    state.fed = true;
    1
}

/// Borrowed state after every pointer, alignment and replay check.
unsafe fn usable_feed<'a>(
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
fn feed_request_is_usable(state: &Changelog, input: &ChangelogInput) -> bool {
    !(state.finished
        || input.length < 0
        || (state.fed && matches!(state.mode, Mode::Full | Mode::Detail)))
}

/// The fed buffer, or `None` when the pointer and length cannot be trusted.
unsafe fn feed_text<'a>(input: &ChangelogInput) -> Option<&'a [u16]> {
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

fn feed_preview(state: &mut Changelog, text: &[u16]) -> bool {
    state.line(text, 0, 0);
    true
}

fn feed_full(state: &mut Changelog, text: &[u16]) -> bool {
    // Replace CRLF with LF then Split('\n'), including the last empty
    // line. A standalone CR is not a separator in NewestFirst.
    let mut lines = text.split(|&u| u == 10).peekable();
    while let Some(line) = lines.next() {
        state.line(crlf_line(line, lines.peek().is_some()), 0, 0);
    }
    true
}

/// Drops the CR of a CRLF pair; the last line keeps its bytes untouched.
fn crlf_line(line: &[u16], has_next: bool) -> &[u16] {
    if has_next {
        return line.strip_suffix(&[13]).unwrap_or(line);
    }
    line
}

fn feed_index(state: &mut Changelog, input: &ChangelogInput, text: &[u16]) -> bool {
    if !index_offsets_are_usable(input, state.byte_end) {
        return false;
    }
    let line = index_line(text, input.line_start);
    state.line(line, input.line_start, input.following);
    state.byte_end = input.following;
    true
}

fn index_offsets_are_usable(input: &ChangelogInput, byte_end: i32) -> bool {
    input.line_start == byte_end && input.following > input.line_start
}

/// One framed line: trailing CR removed, BOM dropped only from the first line.
/// C# frames raw LF-delimited bytes and decodes each line using Encoding.UTF8,
/// retaining its exact invalid-byte replacement rules.
fn index_line(text: &[u16], line_start: i32) -> &[u16] {
    let line = text.strip_suffix(&[13]).unwrap_or(text);
    if line_start == 0 {
        return line.strip_prefix(&[0xFEFF]).unwrap_or(line);
    }
    line
}

fn feed_detail(state: &mut Changelog, text: &[u16]) -> bool {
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

#[cfg(test)]
mod tests {
    use super::*;

    fn changelog(mode: Mode) -> Changelog {
        Changelog {
            mode,
            limit: 10,
            entries: Vec::new(),
            current: None,
            detail: Detail::default(),
            fed: false,
            finished: false,
            byte_end: 0,
        }
    }

    fn units(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    fn input_for(text: &[u16], line_start: i32, following: i32) -> ChangelogInput {
        ChangelogInput {
            text: text.as_ptr(),
            length: text.len() as i32,
            line_start,
            following,
        }
    }

    #[test]
    fn a_full_feed_drops_only_the_cr_of_a_crlf_pair() {
        assert_eq!(crlf_line(&units("abc\r"), true), units("abc"));
        // The final line has no following line, so its CR stays.
        assert_eq!(crlf_line(&units("abc\r"), false), units("abc\r"));
        assert_eq!(crlf_line(&units("abc"), true), units("abc"));
        assert_eq!(crlf_line(&units(""), true), Vec::<u16>::new());
    }

    #[test]
    fn an_index_line_drops_its_cr_and_only_the_first_line_its_bom() {
        assert_eq!(index_line(&units("line\r"), 5), units("line"));
        let first = units("\u{feff}line");
        assert_eq!(index_line(&first, 0), units("line"));
        // The BOM is kept when the line is not the first one.
        assert_eq!(index_line(&first, 12), first);
    }

    #[test]
    fn index_offsets_must_be_contiguous_and_advance() {
        let text = units("line");
        assert!(index_offsets_are_usable(&input_for(&text, 0, 4), 0));
        assert!(!index_offsets_are_usable(&input_for(&text, 0, 4), 2));
        assert!(!index_offsets_are_usable(&input_for(&text, 4, 4), 4));
        assert!(!index_offsets_are_usable(&input_for(&text, 4, 2), 4));
    }

    #[test]
    fn a_finished_or_replayed_feed_is_refused_before_any_parsing() {
        let text = units("line");
        let input = input_for(&text, 0, 4);

        let mut state = changelog(Mode::Preview);
        assert!(feed_request_is_usable(&state, &input));
        state.fed = true;
        assert!(feed_request_is_usable(&state, &input));
        state.finished = true;
        assert!(!feed_request_is_usable(&state, &input));

        let mut full = changelog(Mode::Full);
        full.fed = true;
        assert!(!feed_request_is_usable(&full, &input));

        let mut detail = changelog(Mode::Detail);
        detail.fed = true;
        assert!(!feed_request_is_usable(&detail, &input));

        let negative = input_for(&text, 0, 0);
        let negative = ChangelogInput {
            length: -1,
            ..negative
        };
        assert!(!feed_request_is_usable(
            &changelog(Mode::Preview),
            &negative
        ));
    }

    #[test]
    fn the_ffi_feed_answers_one_then_refuses_a_second_full_feed() {
        let handle = spanky_changelog_create(1, 10);
        assert!(!handle.is_null());
        let text = units("# 17.301\n- popis\n");
        let input = input_for(&text, 0, 0);
        unsafe {
            assert_eq!(spanky_changelog_feed(handle, &input), 1);
            assert_eq!(spanky_changelog_feed(handle, &input), -1);
            assert_eq!(spanky_changelog_feed(std::ptr::null_mut(), &input), -1);
            spanky_changelog_destroy(handle);
        }
    }
}
