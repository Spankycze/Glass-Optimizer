use super::*;

fn temp_path(label: &str) -> std::path::PathBuf {
    let unique = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|elapsed| elapsed.as_nanos())
        .unwrap_or_default();
    std::env::temp_dir().join(format!("spanky-log-tail-{label}-{unique}"))
}

fn lines_of_payload(payload: &[u8]) -> Vec<Vec<u8>> {
    assert_eq!(&payload[..4], &MAGIC);
    let count = u32::from_le_bytes(payload[4..8].try_into().unwrap()) as usize;
    let mut offset = 8;
    let mut lines = Vec::with_capacity(count);
    for _ in 0..count {
        let length = u32::from_le_bytes(payload[offset..offset + 4].try_into().unwrap()) as usize;
        offset += 4;
        lines.push(payload[offset..offset + length].to_vec());
        offset += length;
    }
    assert_eq!(offset, payload.len(), "payload carries no trailing bytes");
    lines
}

fn write_file(path: &std::path::Path, bytes: &[u8]) {
    std::fs::write(path, bytes).unwrap();
}

const NO_CANCEL: *const i32 = std::ptr::null();

#[test]
fn line_text_strips_only_the_carriage_return() {
    assert_eq!(line_text(b"abc\r\ndef", 0, 4), b"abc");
    assert_eq!(line_text(b"abc\ndef", 0, 3), b"abc");
    // A CRLF pair alone is one empty line: the carriage return is the ending,
    // not content.
    assert_eq!(line_text(b"\r\n", 0, 1), b"");
    assert_eq!(line_text(b"x\r\n", 1, 2), b"");
    assert_eq!(line_text(b"x", 0, 1), b"x");
}

#[test]
fn lines_of_keeps_the_last_lines_and_decides_what_an_empty_line_is() {
    let content = b"one\n\ntwo\r\nthree\n";
    let without_blanks: Vec<&[u8]> = lines_of(content, 10, false).into_iter().collect();
    assert_eq!(without_blanks, vec![&b"one"[..], b"two", b"three"]);
    let with_blanks: Vec<&[u8]> = lines_of(content, 10, true).into_iter().collect();
    assert_eq!(with_blanks, vec![&b"one"[..], b"", b"two", b"three"]);
    // The deque keeps the tail, not the head.
    let last_two: Vec<&[u8]> = lines_of(content, 2, false).into_iter().collect();
    assert_eq!(last_two, vec![&b"two"[..], b"three"]);
    // An unterminated final line still counts.
    let tail: Vec<&[u8]> = lines_of(b"a\nb", 10, false).into_iter().collect();
    assert_eq!(tail, vec![&b"a"[..], b"b"]);
}

#[test]
fn a_clipped_window_yields_the_lines_behind_its_first_newline() {
    assert_eq!(
        complete_lines(b"partial\nfirst\nsecond"),
        Some(&b"first\nsecond"[..])
    );
    // A window that ends exactly at the newline holds no complete line.
    assert_eq!(complete_lines(b"partial\n"), None);
    assert_eq!(complete_lines(b"no newline here"), None);
}

#[test]
fn encode_lines_prefixes_each_record_with_its_length() {
    let mut lines = VecDeque::new();
    lines.push_back(&b"ab"[..]);
    lines.push_back(&b""[..]);
    let payload = encode_lines(lines, 2).unwrap();
    assert_eq!(
        payload,
        b"LTL1\x02\x00\x00\x00\x02\x00\x00\x00ab\x00\x00\x00\x00"
    );
    assert_eq!(lines_of_payload(&payload), vec![b"ab".to_vec(), Vec::new()]);
}

#[test]
fn recent_lines_keep_the_tail_and_drop_blank_records() {
    let path = temp_path("tail");
    write_file(&path, b"one\r\ntwo\r\n\r\nthree\r\n");

    let payload = read_recent_lines(path.to_str().unwrap(), 2, 4096, NO_CANCEL).unwrap();
    assert_eq!(
        lines_of_payload(&payload),
        vec![b"two".to_vec(), b"three".to_vec()]
    );

    // A window larger than the file still reports every non-empty line.
    let payload = read_recent_lines(path.to_str().unwrap(), 10, 4096, NO_CANCEL).unwrap();
    assert_eq!(
        lines_of_payload(&payload),
        vec![b"one".to_vec(), b"two".to_vec(), b"three".to_vec()]
    );

    std::fs::remove_file(&path).ok();
}

#[test]
fn recent_lines_answer_an_empty_file_with_no_records() {
    let path = temp_path("empty");
    write_file(&path, b"");

    let payload = read_recent_lines(path.to_str().unwrap(), 4, 4096, NO_CANCEL).unwrap();
    assert_eq!(lines_of_payload(&payload), Vec::<Vec<u8>>::new());

    std::fs::remove_file(&path).ok();
}

#[test]
fn recent_lines_refuse_impossible_arguments() {
    let path = temp_path("arguments");
    write_file(&path, b"line\n");
    let text = path.to_str().unwrap();

    assert_eq!(read_recent_lines("", 1, 4096, NO_CANCEL), None);
    assert_eq!(read_recent_lines(text, 0, 4096, NO_CANCEL), None);
    assert_eq!(read_recent_lines(text, -1, 4096, NO_CANCEL), None);
    assert_eq!(read_recent_lines(text, 1, 0, NO_CANCEL), None);
    // One byte past the reverse-read cap, and one past the line cap.
    assert_eq!(
        read_recent_lines(text, 1, MAX_REVERSE_BYTES + 1, NO_CANCEL),
        None
    );
    assert_eq!(
        read_recent_lines(text, MAX_TAIL_LINES + 1, 4096, NO_CANCEL),
        None
    );

    std::fs::remove_file(&path).ok();
}

#[test]
fn recent_lines_stop_when_the_read_is_cancelled() {
    let path = temp_path("cancel");
    write_file(&path, b"one\ntwo\n");
    let cancel = 1i32;

    assert_eq!(
        read_recent_lines(path.to_str().unwrap(), 2, 4096, &cancel),
        None
    );

    std::fs::remove_file(&path).ok();
}

#[test]
fn recent_lines_refuse_a_window_that_cannot_hold_the_requested_lines() {
    let path = temp_path("window");
    write_file(&path, &[b'x'; 200]);

    assert_eq!(
        read_recent_lines(path.to_str().unwrap(), 16, 64, NO_CANCEL),
        None
    );

    std::fs::remove_file(&path).ok();
}

#[test]
fn tail_keeps_blank_records_and_drops_a_clipped_first_line() {
    let path = temp_path("clip");
    let mut content = vec![b'x'; 5000];
    content.push(b'\n');
    content.extend_from_slice(b"tail\n");
    write_file(&path, &content);

    let payload = read_tail(path.to_str().unwrap(), 8, 100, NO_CANCEL).unwrap();
    assert_eq!(lines_of_payload(&payload), vec![b"tail".to_vec()]);

    std::fs::remove_file(&path).ok();
}

#[test]
fn tail_reports_blank_records_inside_an_unclipped_window() {
    let path = temp_path("blank");
    write_file(&path, b"a\n\nb\n");

    let payload = read_tail(path.to_str().unwrap(), 64 * 1024, 100, NO_CANCEL).unwrap();
    assert_eq!(
        lines_of_payload(&payload),
        vec![b"a".to_vec(), Vec::new(), b"b".to_vec()]
    );

    std::fs::remove_file(&path).ok();
}

#[test]
fn tail_reports_an_empty_file_and_refuses_a_cancelled_read() {
    let path = temp_path("tail-empty");
    write_file(&path, b"");

    let payload = read_tail(path.to_str().unwrap(), 4096, 10, NO_CANCEL).unwrap();
    assert_eq!(lines_of_payload(&payload), Vec::<Vec<u8>>::new());

    write_file(&path, b"line\n");
    // A cancelled tail read answers an empty tail, which is what the managed
    // fallback already did with a cancelled request.
    let cancel = 1i32;
    let payload = read_tail(path.to_str().unwrap(), 4096, 10, &cancel).unwrap();
    assert_eq!(lines_of_payload(&payload), Vec::<Vec<u8>>::new());

    std::fs::remove_file(&path).ok();
}
