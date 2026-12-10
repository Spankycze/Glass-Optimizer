use super::part1::*;

use super::*;

#[test]
fn runtime_register_ports_refuse_an_overflow() {
    assert_eq!(register_ports(0x0A00).expect("ports"), (0x0A05, 0x0A06));
    assert_eq!(register_ports(0).expect("ports"), (5, 6));
    // The address register still fits, the data register no longer does.
    let high = u16::MAX - IT87_ADDRESS_OFFSET;
    let error = register_ports(high).expect_err("must refuse");
    assert_eq!(error.kind(), io::ErrorKind::InvalidInput);
    assert_eq!(error.to_string(), "Přetečení SuperIO adresy");
    assert!(register_ports(u16::MAX).is_err());
}

#[test]
fn a_bar_must_be_stable_and_aligned_to_io_space() {
    assert!(is_plausible_bar(0x0A00, 0x0A00));
    assert!(is_plausible_bar(0x0100, 0x0100));
    // Unstable across the re-read.
    assert!(!is_plausible_bar(0x0A00, 0x0A04));
    // Below the I/O-space floor.
    assert!(!is_plausible_bar(0x00F0, 0x00F0));
    // Reserved mask bits set.
    assert!(!is_plausible_bar(0x0A01, 0x0A01));
    assert!(!is_plausible_bar(0x0A04, 0x0A04));
    assert!(!is_plausible_bar(0x1A00, 0x1A00));
}

#[test]
fn a_failed_restore_is_reported_with_its_own_message() {
    let restored = Cell::new(true);
    assert!(ensure_restored(&restored, "konfigurace").is_ok());

    restored.set(false);
    let error = ensure_restored(&restored, "konfigurace").expect_err("must refuse");
    assert_eq!(error.kind(), io::ErrorKind::Other);
    assert_eq!(error.to_string(), "konfigurace");
}

#[test]
fn the_runtime_registers_must_both_answer_for_the_chip() {
    assert!(answers_as_it87(0x90, 0x10));
    assert!(answers_as_it87(0x7F, 0x90));
    assert!(!answers_as_it87(0x90, 0x00));
    assert!(!answers_as_it87(0x7F, 0x0F));
    assert!(!answers_as_it87(0x86, 0x10));
    assert!(!answers_as_it87(0x00, 0xFF));
}
