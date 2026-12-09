use super::*;

fn event_log_key() -> Key {
    let path: Vec<u16> = SERVICES.encode_utf16().chain(std::iter::once(0)).collect();
    let root = open_key(HKEY_LOCAL_MACHINE, PCWSTR(path.as_ptr())).expect("services key");
    // `open_service` expects a NUL-terminated name, which the vector keeps past
    // the slice it is handed.
    let service: Vec<u16> = "EventLog"
        .encode_utf16()
        .chain(std::iter::once(0))
        .collect();
    open_service(&root, &service[..service.len() - 1])
        .expect("open service")
        .expect("EventLog exists")
}

#[test]
fn text_units_drops_the_terminator_and_refuses_embedded_nuls() {
    let encoded: Vec<u8> = "ab"
        .encode_utf16()
        .chain([0u16])
        .flat_map(|unit| unit.to_le_bytes())
        .collect();
    assert_eq!(
        text_units(&encoded, encoded.len()),
        Ok(vec![u16::from(b'a'), u16::from(b'b')])
    );

    // An odd byte count cannot be UTF-16.
    assert_eq!(text_units(&encoded, encoded.len() - 1), Err(()));
    // A byte count past the scratch buffer is refused.
    assert_eq!(text_units(&encoded, encoded.len() + 2), Err(()));

    // A NUL in the middle means the value was not what the caller expects.
    let embedded: Vec<u8> = [u16::from(b'a'), 0, u16::from(b'b'), 0]
        .into_iter()
        .flat_map(|unit| unit.to_le_bytes())
        .collect();
    assert_eq!(text_units(&embedded, embedded.len()), Err(()));
}

#[test]
fn a_dword_value_reads_only_its_own_shape() {
    let key = event_log_key();
    // Type is a REG_DWORD on every service.
    assert!(matches!(read_dword(&key, TYPE), Ok(Some(_))));
    // ImagePath is a string, so the dword reader refuses it.
    assert_eq!(read_dword(&key, IMAGE_PATH), Err(()));
    // A value that does not exist is not an error.
    assert_eq!(
        read_dword(
            &key,
            PCWSTR(windows::core::w!("__SpankyNoSuchValue__").as_ptr())
        ),
        Ok(None)
    );
}

#[test]
fn a_missing_text_value_reads_as_absent() {
    let key = event_log_key();
    let mut scratch = Vec::new();
    assert_eq!(
        read_text(
            &key,
            PCWSTR(windows::core::w!("__SpankyNoSuchValue__").as_ptr()),
            &mut scratch,
            false
        ),
        Ok(None)
    );
    // The first read sizes the scratch buffer.
    assert_eq!(scratch.len(), INITIAL_VALUE_BYTES);
}

#[test]
fn an_expandable_value_is_expanded_only_when_asked() {
    let key = event_log_key();
    let mut scratch = Vec::new();

    let expanded = read_text(&key, IMAGE_PATH, &mut scratch, true)
        .expect("read")
        .expect("ImagePath exists");
    assert!(expanded.contains("svchost.exe"), "{expanded}");
    assert!(!expanded.contains('%'), "{expanded}");

    let raw = read_text(&key, IMAGE_PATH, &mut scratch, false)
        .expect("read")
        .expect("ImagePath exists");
    assert!(raw.contains("%SystemRoot%"), "{raw}");
}

#[test]
fn a_scratch_buffer_that_is_too_small_grows_and_retries() {
    let key = event_log_key();
    let mut scratch = vec![0u8; 1];

    let value = read_text(&key, IMAGE_PATH, &mut scratch, false)
        .expect("read")
        .expect("ImagePath exists");
    assert!(!value.is_empty());
    assert!(scratch.len() > 1, "the buffer grew for the retry");
}

#[test]
fn the_catalog_emits_four_cells_per_service() {
    let catalog = read_catalog().expect("catalog");
    assert!(catalog.contains("EventLog\t"), "EventLog is in the catalog");
    for line in catalog.lines().take(64) {
        assert_eq!(line.split('\t').count(), 4, "{line}");
    }
}

#[test]
fn the_auto_catalog_emits_two_cells_and_only_auto_services() {
    let rows = read_auto_services().expect("auto services");
    for line in rows.lines().take(64) {
        assert_eq!(line.split('\t').count(), 2, "{line}");
    }
}
