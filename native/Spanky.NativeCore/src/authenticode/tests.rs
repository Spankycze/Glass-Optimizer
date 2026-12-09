use super::metadata::{ContentKind, arguments_are_unusable, content_kind, write_signer_name};
use super::verify::wide_path;
use super::*;

#[test]
fn content_kind_covers_every_query_answer() {
    assert_eq!(content_kind(QUERY_CONTENT_CERT), ContentKind::Certificate);
    assert_eq!(
        content_kind(QUERY_CONTENT_SERIALIZED_CERT),
        ContentKind::Certificate
    );
    assert_eq!(content_kind(QUERY_CONTENT_PKCS7_SIGNED), ContentKind::Pkcs7);
    assert_eq!(
        content_kind(QUERY_CONTENT_PKCS7_SIGNED_EMBED),
        ContentKind::Pkcs7
    );
    for unsupported in [QUERY_CONTENT_PFX, 0, u32::MAX] {
        assert_eq!(content_kind(unsupported), ContentKind::Unsupported);
    }
}

#[test]
fn the_signature_name_is_written_nul_terminated_or_refused_untouched() {
    let mut buffer = [0xFFu8; 8];
    assert_eq!(
        unsafe { write_signer_name("ABC", buffer.as_mut_ptr(), buffer.len()) },
        None
    );
    assert_eq!(&buffer[..5], b"ABC\0\xFF");

    // Exactly name length + 1 still fits.
    let mut exact = [0u8; 4];
    assert_eq!(
        unsafe { write_signer_name("ABC", exact.as_mut_ptr(), 4) },
        None
    );
    assert_eq!(&exact, b"ABC\0");

    // One byte short: the answer is the code and the caller's buffer stays as it was.
    let mut small = [0xEEu8; 4];
    assert_eq!(
        unsafe { write_signer_name("ABC", small.as_mut_ptr(), 3) },
        Some(METADATA_TOO_LONG)
    );
    assert_eq!(small, [0xEEu8; 4]);
}

#[test]
fn bad_arguments_are_refused_before_any_windows_call() {
    let buffer = [0u8; 8];
    assert!(arguments_are_unusable("", buffer.as_ptr(), 8));
    assert!(arguments_are_unusable(r"C:\x.exe", std::ptr::null(), 8));
    assert!(arguments_are_unusable(r"C:\x.exe", buffer.as_ptr(), 1));
    assert!(!arguments_are_unusable(r"C:\x.exe", buffer.as_ptr(), 2));

    assert_eq!(
        unsafe { signer_metadata("", std::ptr::null_mut(), 0, std::ptr::null_mut()) },
        METADATA_BAD_ARGS
    );
    assert_eq!(
        unsafe { verify("", std::ptr::null_mut(), 0, std::ptr::null_mut()) },
        REFUSED_ARGS
    );
    assert_eq!(is_signed(""), PROBE_BAD_ARGS);
}

#[test]
fn wide_path_is_nul_terminated_utf16() {
    assert_eq!(wide_path("A"), [0x41, 0]);
    assert_eq!(wide_path("\u{2c4}"), [0x2c4, 0]);
    assert_eq!(wide_path("AB"), [0x41, 0x42, 0]);
}
