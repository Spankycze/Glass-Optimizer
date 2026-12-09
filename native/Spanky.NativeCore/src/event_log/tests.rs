use super::*;

fn units(text: &str, capacity: usize) -> Vec<u16> {
    let mut buffer = vec![0u16; capacity];
    for (index, unit) in text.encode_utf16().enumerate() {
        assert!(index < capacity, "text je delší než buffer");
        buffer[index] = unit;
    }
    buffer
}

#[test]
fn a_windows_error_folds_its_facility_onto_the_plain_code() {
    // The bindings hand back either the raw Win32 number or its `0x8007`
    // facility form; both have to read as the same code.
    let faceted = windows::core::Error::from_hresult(windows::core::HRESULT(0x8007_0005u32 as i32));
    assert_eq!(win32_code(&faceted), 5);
    let bare = windows::core::Error::from_hresult(windows::core::HRESULT(0x8000_4005u32 as i32));
    assert_eq!(win32_code(&bare), 0x8000_4005);
    // A folded code with nothing behind it is zero, not the facility bits.
    let empty = windows::core::Error::from_hresult(windows::core::HRESULT(0x8007_0000u32 as i32));
    assert_eq!(win32_code(&empty), 0);
}

#[test]
fn a_name_buffer_doubles_and_refuses_to_pass_its_ceiling() {
    // The API asked for nothing usable, so the buffer still doubles.
    assert_eq!(grown_name_units(0, 256), Some(512));
    assert_eq!(grown_name_units(1, 8), Some(17));
    // A request larger than the doubled buffer wins, because it is what the API
    // says the name needs.
    assert_eq!(grown_name_units(600, 256), Some(616));
    // Past the ceiling the walk takes no verdict instead of guessing a size.
    assert_eq!(grown_name_units(MAX_NAME_UNITS as u32, 4096), None);
}

#[test]
fn a_channel_name_needs_a_terminator_and_a_row_safe_text() {
    let name = "Microsoft-Windows-Kernel-Power";
    assert_eq!(channel_name(&units(name, 64)).as_deref(), Some(name));
    // A name of exactly the API's limit is still a name.
    let longest = "a".repeat(MAX_CHANNEL_UNITS);
    assert_eq!(
        channel_name(&units(&longest, 260)).as_deref(),
        Some(&*longest)
    );
    // One unit more is not a channel path this walk ever received.
    let too_long = "a".repeat(MAX_CHANNEL_UNITS + 1);
    assert_eq!(channel_name(&units(&too_long, 260)), None);
    // No terminator in the buffer, and an empty name, are both refusals.
    assert_eq!(channel_name(&[u16::from(b'a'); 8]), None);
    assert_eq!(channel_name(&units("", 8)), None);
    // A tab, a carriage return, a line feed or a NUL would break the one-cell
    // row grammar the caller parses.
    for broken in ["a\tb", "a\rb", "a\nb"] {
        assert_eq!(channel_name(&units(broken, 16)), None, "{broken:?}");
    }
}

#[test]
fn a_clear_refuses_a_name_that_cannot_be_a_channel_path() {
    // These answers never reach the log service, so no channel is touched.
    assert_eq!(clear_channel(""), NO_VERDICT);
    assert_eq!(clear_channel("Log\0Name"), NO_VERDICT);
    let long = "x".repeat(MAX_CHANNEL_UNITS + 1);
    assert_eq!(clear_channel(&long), NO_VERDICT);
}

#[test]
fn a_wide_argument_carries_one_terminator() {
    let wide = terminated_wide("Power");
    assert_eq!(wide.last(), Some(&0));
    assert_eq!(
        String::from_utf16(&wide[..wide.len() - 1]).unwrap(),
        "Power"
    );
    assert_eq!(terminated_wide(""), vec![0]);
}
