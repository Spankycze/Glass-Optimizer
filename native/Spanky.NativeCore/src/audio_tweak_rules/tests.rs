use super::codes::*;
use super::endpoint::*;
use super::exports::*;
use super::journal::*;

const VALID_RENDER: &str = r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{11111111-1111-1111-1111-111111111111}\FxProperties";
const VALID_CAPTURE: &str = r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture\{33333333-3333-3333-3333-333333333333}\FxProperties";

fn to_utf16z(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

#[test]
fn trusted_endpoint_path_accepts_render_and_capture_guids_and_rejects_tampered() {
    assert!(is_trusted_endpoint_path(VALID_RENDER));
    assert!(is_trusted_endpoint_path(VALID_CAPTURE));
    assert!(is_trusted_endpoint_path(
        r"software\microsoft\windows\currentversion\mmdevices\audio\render\11111111-1111-1111-1111-111111111111\fxproperties"
    ));
    assert!(is_trusted_endpoint_path(
        r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\11111111111111111111111111111111\FxProperties"
    ));
    assert!(is_trusted_endpoint_path(
        r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture\(11111111-1111-1111-1111-111111111111)\FxProperties"
    ));

    assert!(!is_trusted_endpoint_path(""));
    assert!(!is_trusted_endpoint_path(r"SOFTWARE\Unrelated\Key"));
    assert!(!is_trusted_endpoint_path(
        r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\other"
    ));
    assert!(!is_trusted_endpoint_path(
        r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{11111111-1111-1111-1111-111111111111}\FxProperties\Extra"
    ));
    assert!(!is_trusted_endpoint_path(
        r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\not-a-guid\FxProperties"
    ));

    let valid_w = to_utf16z(VALID_RENDER);
    let invalid_w = to_utf16z(r"SOFTWARE\Unrelated\Key");
    assert_eq!(spanky_audio_is_trusted_endpoint_path(valid_w.as_ptr()), 1);
    assert_eq!(spanky_audio_is_trusted_endpoint_path(invalid_w.as_ptr()), 0);
    assert_eq!(spanky_audio_is_trusted_endpoint_path(std::ptr::null()), 0);
}

#[test]
fn valid_journal_roundtrip_and_utf8_bom_handling() {
    let json = r#"[{"Path":"SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\MMDevices\\Audio\\Render\\{11111111-1111-1111-1111-111111111111}\\FxProperties","Existed":false,"Value":0},{"Path":"SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\MMDevices\\Audio\\Capture\\{33333333-3333-3333-3333-333333333333}\\FxProperties","Existed":true,"Value":9}]"#;

    let tsv = parse_journal_bytes(json.as_bytes(), false).expect("valid journal");
    let lines: Vec<&str> = tsv.lines().collect();
    assert_eq!(lines.len(), 2);
    assert_eq!(lines[0], format!("{VALID_RENDER}\t0\t0"));
    assert_eq!(lines[1], format!("{VALID_CAPTURE}\t1\t9"));

    let mut with_bom = vec![0xEF, 0xBB, 0xBF];
    with_bom.extend_from_slice(json.as_bytes());
    assert!(parse_journal_bytes(&with_bom, true).is_ok());
    assert_eq!(
        parse_journal_bytes(&with_bom, false),
        Err(JOURNAL_ERR_INVALID_JSON)
    );
}

#[test]
fn malformed_and_unsafe_journals_are_strictly_rejected() {
    let ep_escaped = VALID_RENDER.replace('\\', "\\\\");
    let valid_one = format!(r#"[{{"Path":"{ep_escaped}","Existed":false,"Value":0}}]"#);

    assert_eq!(
        parse_journal_bytes(b"[]", false),
        Err(JOURNAL_ERR_INVALID_COUNT)
    );
    assert_eq!(
        parse_journal_bytes(b"null", false),
        Err(JOURNAL_ERR_INVALID_COUNT)
    );
    assert_eq!(
        parse_journal_bytes(b"[{]", false),
        Err(JOURNAL_ERR_INVALID_JSON)
    );
    assert_eq!(
        parse_journal_bytes(format!(r#"[{{"Path":"{ep_escaped}"}}]"#).as_bytes(), false),
        Err(JOURNAL_ERR_MISSING_OR_INVALID_FIELD)
    );
    assert_eq!(
        parse_journal_bytes(
            format!(r#"[{{"Path":"{ep_escaped}","Existed":false}}]"#).as_bytes(),
            false
        ),
        Err(JOURNAL_ERR_MISSING_OR_INVALID_FIELD)
    );
    assert_eq!(
        parse_journal_bytes(
            valid_one
                .replace(r#""Existed":false"#, r#""Existed":false,"Existed":true"#)
                .as_bytes(),
            false
        ),
        Err(JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD)
    );
    assert_eq!(
        parse_journal_bytes(
            valid_one
                .replace(r#""Value":0"#, r#""Value":0,"Unknown":true"#)
                .as_bytes(),
            false
        ),
        Err(JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD)
    );
    // Duplicate endpoint path (case-insensitive)
    let dup = format!(
        r#"[{{"Path":"{ep_escaped}","Existed":false,"Value":0}},{{"Path":"{}","Existed":false,"Value":0}}]"#,
        ep_escaped.to_ascii_lowercase()
    );
    assert_eq!(
        parse_journal_bytes(dup.as_bytes(), false),
        Err(JOURNAL_ERR_UNSAFE_OR_DUPLICATE_ENDPOINT)
    );
    // Inconsistent missing original (!Existed && Value != 0)
    let inconsistent = format!(r#"[{{"Path":"{ep_escaped}","Existed":false,"Value":7}}]"#);
    assert_eq!(
        parse_journal_bytes(inconsistent.as_bytes(), false),
        Err(JOURNAL_ERR_INCONSISTENT_MISSING_ORIGINAL)
    );
    // Untrusted path
    let untrusted = r#"[{"Path":"SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\MMDevices\\Audio\\Render\\other","Existed":false,"Value":0}]"#;
    assert_eq!(
        parse_journal_bytes(untrusted.as_bytes(), false),
        Err(JOURNAL_ERR_UNSAFE_OR_DUPLICATE_ENDPOINT)
    );
    // Float value rejected
    let float_val = format!(r#"[{{"Path":"{ep_escaped}","Existed":true,"Value":1.0}}]"#);
    assert_eq!(
        parse_journal_bytes(float_val.as_bytes(), false),
        Err(JOURNAL_ERR_MISSING_OR_INVALID_FIELD)
    );
    // UTF-16 LE / BE BOM and invalid UTF-8 rejected
    assert_eq!(
        parse_journal_bytes(&[0xFF, 0xFE, b'[', 0x00], true),
        Err(JOURNAL_ERR_INVALID_UTF8)
    );
    assert_eq!(
        parse_journal_bytes(&[0xFE, 0xFF, 0x00, b'['], true),
        Err(JOURNAL_ERR_INVALID_UTF8)
    );
    assert_eq!(
        parse_journal_bytes(&[b'[', 0xFF, b']'], true),
        Err(JOURNAL_ERR_INVALID_UTF8)
    );
}

#[test]
fn journal_ffi_enforces_size_limit_and_two_step_buffer() {
    let ep_escaped = VALID_RENDER.replace('\\', "\\\\");
    let valid_one = format!(r#"[{{"Path":"{ep_escaped}","Existed":true,"Value":42}}]"#);

    // Exact 512 KiB with trailing spaces is accepted
    let mut exact_limit = valid_one.as_bytes().to_vec();
    exact_limit.resize(MAX_JOURNAL_BYTES, b' ');
    let mut status = -1;
    let need = spanky_audio_parse_journal_utf8(
        exact_limit.as_ptr(),
        exact_limit.len(),
        1,
        std::ptr::null_mut(),
        0,
        &mut status,
    );
    assert_eq!(status, JOURNAL_OK);
    assert!(need < -1);
    let mut buf = vec![0u8; (-need) as usize];
    let written = spanky_audio_parse_journal_utf8(
        exact_limit.as_ptr(),
        exact_limit.len(),
        1,
        buf.as_mut_ptr(),
        buf.len(),
        &mut status,
    );
    assert_eq!(status, JOURNAL_OK);
    assert!(written > 0);
    assert_eq!(
        std::str::from_utf8(&buf[..written as usize]).ok(),
        Some(format!("{VALID_RENDER}\t1\t42\n").as_str())
    );

    // 512 KiB + 1 is rejected with JOURNAL_ERR_OVERSIZED
    let mut status2 = -1;
    let res = spanky_audio_parse_journal_utf8(
        exact_limit.as_ptr(),
        MAX_JOURNAL_BYTES + 1,
        1,
        std::ptr::null_mut(),
        0,
        &mut status2,
    );
    assert_eq!(res, 0);
    assert_eq!(status2, JOURNAL_ERR_OVERSIZED);
}

#[test]
fn journal_text_and_document_checks_are_separate_steps() {
    let plain = b"[]";
    assert_eq!(journal_json_text(plain, true).expect("utf8"), "[]");
    let with_bom = b"\xEF\xBB\xBF[]";
    assert_eq!(journal_json_text(with_bom, true).expect("bom"), "[]");
    // The BOM stays part of the text when it is not allowed, so the JSON
    // document itself is what refuses it.
    assert_eq!(
        journal_json_text(with_bom, false).expect("utf8"),
        "\u{feff}[]"
    );
    assert_eq!(
        journal_json_text(&[0xFF, 0xFE], true),
        Err(JOURNAL_ERR_INVALID_UTF8)
    );

    assert_eq!(validate_json_document("[]"), Ok(()));
    assert_eq!(
        validate_json_document("[] tail"),
        Err(JOURNAL_ERR_INVALID_JSON)
    );
    assert_eq!(
        validate_json_document("[{\"a\":1,}]"),
        Err(JOURNAL_ERR_INVALID_JSON)
    );
}

#[test]
fn journal_rendering_is_one_tab_row_per_entry() {
    let entries = [
        JournalEntry {
            path: r"\\?\SWD\MMDEVAPI\{a}".to_string(),
            existed: true,
            value: 3,
        },
        JournalEntry {
            path: r"\\?\SWD\MMDEVAPI\{b}".to_string(),
            existed: false,
            value: 0,
        },
    ];
    assert_eq!(
        render_journal(&entries),
        "\\\\?\\SWD\\MMDEVAPI\\{a}\t1\t3\n\\\\?\\SWD\\MMDEVAPI\\{b}\t0\t0\n"
    );
    assert_eq!(render_journal(&[]), "");
}

#[test]
fn journal_shape_errors_answer_their_own_codes() {
    assert_eq!(
        parse_journal_bytes(b"[]", true),
        Err(JOURNAL_ERR_INVALID_COUNT)
    );
    assert_eq!(
        parse_journal_bytes(b"[1]", true),
        Err(JOURNAL_ERR_ENTRY_NOT_OBJECT)
    );
    let path = VALID_RENDER.replace('\\', "\\\\");
    let ok = format!(r#"[{{"Path":"{path}","Existed":true,"Value":2}}]"#);
    assert_eq!(
        parse_journal_bytes(ok.as_bytes(), true).expect("trusted path"),
        format!("{VALID_RENDER}\t1\t2\n")
    );
    let unknown = br#"[{"Path":"x","Existed":true,"Value":2,"Other":1}]"#;
    assert_eq!(
        parse_journal_bytes(unknown, true),
        Err(JOURNAL_ERR_DUPLICATE_OR_UNEXPECTED_FIELD)
    );
    let missing = br#"[{"Path":"x","Existed":true}]"#;
    assert_eq!(
        parse_journal_bytes(missing, true),
        Err(JOURNAL_ERR_MISSING_OR_INVALID_FIELD)
    );
    let inconsistent = br#"[{"Path":"x","Existed":false,"Value":1}]"#;
    assert_eq!(
        parse_journal_bytes(inconsistent, true),
        Err(JOURNAL_ERR_INCONSISTENT_MISSING_ORIGINAL)
    );
}
