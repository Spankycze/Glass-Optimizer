use super::*;
use super::part2::*;

impl Detail {
    pub(super) fn line(&mut self, line: &[u16]) {
        let line = trim(line);
        if self.bullet.is_none() && line.starts_with(&[45, 32]) {
            self.bullet = Some(trim(&line[2..]).to_vec());
        }
        if self.first.is_none() && !line.is_empty() && line[0] != 35 {
            self.first = Some(line.to_vec());
        }
    }

    pub(super) fn take(&mut self) -> Vec<u16> {
        self.bullet.take().or(self.first.take()).unwrap_or_default()
    }
}

pub(super) fn whitespace(u: u16) -> bool {
    char::from_u32(u as u32).is_some_and(is_cs_whitespace)
}

pub(super) fn trim(mut s: &[u16]) -> &[u16] {
    while s.first().is_some_and(|&u| whitespace(u)) {
        s = &s[1..];
    }
    while s.last().is_some_and(|&u| whitespace(u)) {
        s = &s[..s.len() - 1];
    }
    s
}

pub(super) fn header(line: &[u16]) -> Option<&[u16]> {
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
pub(super) fn digit(u: u16) -> bool {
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

pub(super) fn version(title: &[u16]) -> Option<[i32; 3]> {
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
    pub(super) fn finish_section(&mut self, end: i32) {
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

    pub(super) fn line(&mut self, line: &[u16], start: i32, following: i32) {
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
