use super::encoding::*;
use super::*;

fn decode_via_ffi(input: &[u8]) -> (i32, String) {
    let mut out_len = 0usize;
    let first = unsafe {
        spanky_ai_journal_decode_strict_utf8(
            input.as_ptr(),
            input.len(),
            std::ptr::null_mut(),
            0,
            &mut out_len,
        )
    };
    if first == JOURNAL_DECODE_OK && out_len == 0 {
        return (JOURNAL_DECODE_OK, String::new());
    }
    if first != JOURNAL_DECODE_BUFFER_TOO_SMALL {
        return (first, String::new());
    }
    let mut buf = vec![0u8; out_len];
    let second = unsafe {
        spanky_ai_journal_decode_strict_utf8(
            input.as_ptr(),
            input.len(),
            buf.as_mut_ptr(),
            buf.len(),
            &mut out_len,
        )
    };
    let text = String::from_utf8(buf[..out_len].to_vec()).unwrap_or_default();
    (second, text)
}

#[test]
fn can_reuse_rejected_enforces_stamp_equality_monotonic_clock_and_15s_ttl() {
    let t0 = 639_000_000_000_000_000i64;
    assert_eq!(spanky_ai_journal_can_reuse_rejected(1, t0, t0), 1);
    assert_eq!(
        spanky_ai_journal_can_reuse_rejected(1, t0, t0 + REJECTED_CACHE_TTL_TICKS - 1),
        1
    );
    assert_eq!(
        spanky_ai_journal_can_reuse_rejected(1, t0, t0 + REJECTED_CACHE_TTL_TICKS),
        0
    );
    assert_eq!(spanky_ai_journal_can_reuse_rejected(1, t0, t0 - 1), 0);
    assert_eq!(spanky_ai_journal_can_reuse_rejected(0, t0, t0), 0);
    assert_eq!(spanky_ai_journal_can_reuse_rejected(2, t0, t0), -1);
}

#[test]
fn detect_journal_encoding_prefers_longest_bom_prefix() {
    assert!(matches!(
        detect_journal_encoding(&[0xFF, 0xFE, 0x00, 0x00, 0x41, 0, 0, 0]),
        (JournalEncoding::Utf32Le, 4)
    ));
    assert!(matches!(
        detect_journal_encoding(&[0xFF, 0xFE, 0x41, 0]),
        (JournalEncoding::Utf16Le, 2)
    ));
    assert!(matches!(
        detect_journal_encoding(&[0x00, 0x00, 0xFE, 0xFF]),
        (JournalEncoding::Utf32Be, 4)
    ));
    assert!(matches!(
        detect_journal_encoding(&[0xFE, 0xFF, 0x00, 0x41]),
        (JournalEncoding::Utf16Be, 2)
    ));
    assert!(matches!(
        detect_journal_encoding(&[0xEF, 0xBB, 0xBF, b'a']),
        (JournalEncoding::Utf8Bom, 3)
    ));
    assert!(matches!(
        detect_journal_encoding(&[0xEF, 0xBB, b'a']),
        (JournalEncoding::Utf8, 0)
    ));
    assert!(matches!(
        detect_journal_encoding(&[0xFF, 0xFE, 0x00]),
        (JournalEncoding::Utf16Le, 2)
    ));
    assert!(matches!(
        detect_journal_encoding(&[]),
        (JournalEncoding::Utf8, 0)
    ));
}

#[test]
fn strict_journal_decode_handles_bom_only_and_malformed_payloads() {
    assert_eq!(decode_journal_bytes_strict(&[]).as_deref(), Some(""));
    assert_eq!(
        decode_journal_bytes_strict(&[0xEF, 0xBB, 0xBF]).as_deref(),
        Some("")
    );
    assert_eq!(
        decode_journal_bytes_strict(&[0xFF, 0xFE]).as_deref(),
        Some("")
    );
    assert_eq!(
        decode_journal_bytes_strict(&[0xFF, 0xFE, 0, 0]).as_deref(),
        Some("")
    );
    assert!(decode_journal_bytes_strict(&[0xFF, 0xFE, 0x41]).is_none());
    assert!(decode_journal_bytes_strict(&[0xFF, 0xFE, 0x00, 0xD8]).is_none());
    assert!(decode_journal_bytes_strict(&[0xFF, 0xFE, 0, 0, 0x00, 0x00, 0x11, 0x00]).is_none());
    assert!(decode_journal_bytes_strict(&[0xEF, 0xBB, 0xBF, 0xFF]).is_none());
    assert_eq!(
        decode_journal_bytes_strict(b"[\"a\"]").as_deref(),
        Some("[\"a\"]")
    );
}

#[test]
fn strict_journal_decode_accepts_all_valid_boms_and_rejects_malformed() {
    let fixture = "[\"služba\"]";
    let utf8 = fixture.as_bytes().to_vec();
    let mut utf8_bom = vec![0xEF, 0xBB, 0xBF];
    utf8_bom.extend_from_slice(&utf8);

    let mut utf16_le = vec![0xFF, 0xFE];
    let mut utf16_be = vec![0xFE, 0xFF];
    for unit in fixture.encode_utf16() {
        utf16_le.extend_from_slice(&unit.to_le_bytes());
        utf16_be.extend_from_slice(&unit.to_be_bytes());
    }

    let mut utf32_le = vec![0xFF, 0xFE, 0, 0];
    let mut utf32_be = vec![0, 0, 0xFE, 0xFF];
    for ch in fixture.chars() {
        let cp = ch as u32;
        utf32_le.extend_from_slice(&cp.to_le_bytes());
        utf32_be.extend_from_slice(&cp.to_be_bytes());
    }

    for valid in [utf8, utf8_bom, utf16_le, utf16_be, utf32_le, utf32_be] {
        let (rc, decoded) = decode_via_ffi(&valid);
        assert_eq!(rc, JOURNAL_DECODE_OK);
        assert_eq!(decoded, fixture);
    }

    // Empty and BOM-only inputs decode cleanly to empty string.
    assert_eq!(decode_via_ffi(&[]), (JOURNAL_DECODE_OK, String::new()));
    assert_eq!(
        decode_via_ffi(&[0xEF, 0xBB, 0xBF]),
        (JOURNAL_DECODE_OK, String::new())
    );

    let malformed: &[&[u8]] = &[
        &[0x5B, 0x22, 0xC3, 0x28, 0x22, 0x5D], // utf8 invalid continuation
        &[0x5B, 0xE2, 0x82],                   // utf8 truncated
        &[0xFF, 0xFE, 0x00, 0xD8],             // utf16-le orphan surrogate
        &[0xFE, 0xFF, 0xD8, 0x00],             // utf16-be orphan surrogate
        &[0xFF, 0xFE, 0x41],                   // utf16-le odd trailing byte
        &[0xFF, 0xFE, 0, 0, 0, 0, 0x11, 0],    // utf32-le > 0x10FFFF
        &[0, 0, 0xFE, 0xFF, 0, 0x11, 0, 0],    // utf32-be > 0x10FFFF
        &[0xFF, 0xFE, 0, 0, 0x00, 0xD8, 0, 0], // utf32-le surrogate
        &[0xFF, 0xFE, 0, 0, 0x5B],             // utf32-le truncated
    ];
    for bad in malformed {
        let (rc, _) = decode_via_ffi(bad);
        assert_eq!(rc, JOURNAL_DECODE_MALFORMED_UNICODE);
    }
}

#[test]
fn safe_preset_allows_validates_and_normalizes_with_ordinal_ignore_case() {
    let excl = "sys.telemetry\ngpu.hags";
    let id_match = "SYS.TELEMETRY";
    let id_other = "net.rss";
    assert_eq!(
        unsafe {
            spanky_safe_preset_allows_utf8(
                0,
                1,
                excl.as_ptr(),
                excl.len(),
                2,
                id_match.as_ptr(),
                id_match.len(),
            )
        },
        0
    );
    assert_eq!(
        unsafe {
            spanky_safe_preset_allows_utf8(
                0,
                1,
                excl.as_ptr(),
                excl.len(),
                2,
                id_other.as_ptr(),
                id_other.len(),
            )
        },
        1
    );
    // Untrusted profile blocks everything.
    assert_eq!(
        unsafe {
            spanky_safe_preset_allows_utf8(
                1,
                1,
                excl.as_ptr(),
                excl.len(),
                2,
                id_other.as_ptr(),
                id_other.len(),
            )
        },
        0
    );

    // Validation: empty list ok, whitespace or empty item rejected.
    assert_eq!(
        unsafe { spanky_safe_preset_validate_exclusions_utf8(std::ptr::null(), 0, 0) },
        PRESET_VALIDATE_OK
    );
    assert_eq!(
        unsafe { spanky_safe_preset_validate_exclusions_utf8(excl.as_ptr(), excl.len(), 2) },
        PRESET_VALIDATE_OK
    );
    let blank_item = "sys.telemetry\n   ";
    assert_eq!(
        unsafe {
            spanky_safe_preset_validate_exclusions_utf8(blank_item.as_ptr(), blank_item.len(), 2)
        },
        PRESET_VALIDATE_INVALID_EXCLUSION
    );
    assert_eq!(
        unsafe { spanky_safe_preset_validate_exclusions_utf8(std::ptr::null(), 0, 1) },
        PRESET_VALIDATE_INVALID_EXCLUSION
    );

    // Normalization: deduplicate case-insensitively and sort by OrdinalIgnoreCase
    // (letters before '_' because uppercase ASCII 'A'..'Z' < '_').
    let raw = "z_item\n_under\na_item\nA_ITEM\nB_item";
    let mut out_len = 0usize;
    assert_eq!(
        unsafe {
            spanky_safe_preset_normalize_exclusions_utf8(
                raw.as_ptr(),
                raw.len(),
                5,
                std::ptr::null_mut(),
                0,
                &mut out_len,
            )
        },
        PRESET_NORMALIZE_BUFFER_TOO_SMALL
    );
    let mut out_buf = vec![0u8; out_len];
    assert_eq!(
        unsafe {
            spanky_safe_preset_normalize_exclusions_utf8(
                raw.as_ptr(),
                raw.len(),
                5,
                out_buf.as_mut_ptr(),
                out_buf.len(),
                &mut out_len,
            )
        },
        PRESET_NORMALIZE_OK
    );
    let normalized = std::str::from_utf8(&out_buf[..out_len]).unwrap_or("");
    assert_eq!(normalized, "a_item\nB_item\nz_item\n_under");
}
