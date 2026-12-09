use super::*;

/// The event-log APIs answer a Win32 code either raw or in the `0x8007` facility
/// form, so the fixtures build the same error the way each API spells it.
fn hresult(value: u32) -> windows::core::Error {
    windows::core::Error::from_hresult(windows::core::HRESULT(value as i32))
}

#[test]
fn win32_code_folds_the_facility_form_onto_the_raw_number() {
    // The enumerator reports both `ERROR_INSUFFICIENT_BUFFER` and the code that
    // ends the walk through `HRESULT_FROM_WIN32`, and the loop compares them
    // against the plain `Win32::Foundation` constants.
    assert_eq!(win32_code(&hresult(0x8007_0103)), ERROR_NO_MORE_ITEMS.0);
    assert_eq!(win32_code(&hresult(0x8007_0103)), 259);
    assert_eq!(
        win32_code(&hresult(0x8007_007A)),
        ERROR_INSUFFICIENT_BUFFER.0
    );
    assert_eq!(win32_code(&hresult(0x8007_00EA)), ERROR_MORE_DATA.0);
}

#[test]
fn win32_code_leaves_codes_outside_the_facility_alone() {
    // 0x8007_0000 is the facility mask itself and still folds to zero, so the
    // walk does not mistake it for a Win32 error with a body.
    assert_eq!(win32_code(&hresult(0x8007_0000)), 0);
    // Other facilities pass through unchanged instead of losing their top half.
    assert_eq!(win32_code(&hresult(0x8000_4005)), 0x8000_4005);
    assert_eq!(win32_code(&hresult(0x0000_0005)), 5);
    assert_eq!(win32_code(&hresult(0)), 0);
}

#[test]
fn clear_channel_refuses_names_that_cannot_be_a_channel_path() {
    // Refusal is the `-1` marker, never a code: the caller keeps its own
    // verdict for it instead of reading a refusal as an empty log.
    assert_eq!(NO_VERDICT, -1);
    assert_eq!(clear_channel(""), NO_VERDICT);
    assert_eq!(clear_channel("System\0Hidden"), NO_VERDICT);
    // The enumerator never produces a name longer than 255 units.
    let too_long = "a".repeat(MAX_CHANNEL_UNITS + 1);
    assert_eq!(clear_channel(&too_long), NO_VERDICT);
    // Units, not characters: 128 surrogate pairs are 256 UTF-16 units.
    let surrogate_pairs = "\u{1F600}".repeat(128);
    assert_eq!(surrogate_pairs.encode_utf16().count(), 256);
    assert_eq!(clear_channel(&surrogate_pairs), NO_VERDICT);
}

#[test]
fn clear_channel_asks_the_log_service_for_a_maximal_name() {
    // 255 units is the longest name the enumerator carries, so the guard lets it
    // through and the service answers with a code of its own: no channel has it.
    let maximal = format!("Spanky-{}", "x".repeat(MAX_CHANNEL_UNITS - "Spanky-".len()));
    assert_eq!(maximal.encode_utf16().count(), MAX_CHANNEL_UNITS);
    let answer = clear_channel(&maximal);
    assert_ne!(answer, NO_VERDICT);
    assert_ne!(answer, 0);
    // A refusal stays a positive answer; a negative one would collide with the
    // no-verdict marker on the caller's side.
    assert!(answer > 0, "service refusal reported {answer}");
}

#[test]
fn enumerate_channel_paths_answers_usable_channel_names() {
    // A read-only walk of the log service, exactly what the UI lists.
    let list = unsafe { enumerate_channel_paths() }.expect("channel enumeration");
    assert!(list.ends_with('\n'), "every channel is one line");
    let mut count = 0usize;
    for name in list.lines() {
        assert!(!name.is_empty(), "no blank channel");
        assert!(name.encode_utf16().count() <= MAX_CHANNEL_UNITS);
        // A tab or a line break would break the one-cell grammar of the list.
        assert!(!name.contains(['\t', '\r', '\0']));
        count += 1;
    }
    assert_eq!(count, list.matches('\n').count());
    assert!(count > 0 && count <= MAX_CHANNELS);
    // The always-present channel the maintenance page clears first.
    assert!(list.lines().any(|name| name == "System"));
}

#[test]
fn read_windows_update_errors_never_reports_more_than_the_limit() {
    // The query is read-only; an unavailable channel or publisher answers no
    // verdict, and a partial read is not reported as a smaller count.
    if let Some((count, last_error)) = unsafe { read_windows_update_errors() } {
        assert!(count <= UPDATE_EVENT_LIMIT);
        // The newest error carries its formatted message and the rest do not.
        assert_eq!(count > 0, !last_error.is_empty());
    }
}

#[test]
fn terminated_wide_appends_exactly_one_terminator() {
    assert_eq!(terminated_wide(""), vec![0]);
    assert_eq!(terminated_wide("A"), vec![0x41, 0]);
    // Text that already ends in a NUL still gains the terminator the API wants,
    // and a surrogate pair is terminated after both of its units.
    assert_eq!(terminated_wide("A\0"), vec![0x41, 0, 0]);
    assert_eq!(terminated_wide("\u{1F600}"), vec![0xD83D, 0xDE00, 0]);
}
