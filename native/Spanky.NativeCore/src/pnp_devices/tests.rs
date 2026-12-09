use super::health::*;

fn units(text: &str, capacity: usize) -> Vec<u16> {
    let mut buffer = vec![0u16; capacity];
    for (index, unit) in text.encode_utf16().enumerate() {
        assert!(index < capacity, "text je delší než buffer");
        buffer[index] = unit;
    }
    buffer
}

#[test]
fn an_instance_id_is_read_only_when_it_fits_the_row_grammar() {
    let id = r"USB\VID_046D&PID_C52B\5&2A1B3C4D&0&2";
    assert_eq!(row_safe_text(&units(id, 128)).as_deref(), Some(id));
    // No terminator, or the terminator is the first unit.
    assert_eq!(row_safe_text(&[u16::from(b'A'); 32]), None);
    assert_eq!(row_safe_text(&units("", 8)), None);
    // Any character the tab-separated row cannot carry refuses the id.
    for broken in ["A\tB", "A\rB", "A\nB"] {
        assert_eq!(row_safe_text(&units(broken, 16)), None, "{broken:?}");
    }
}

#[test]
fn a_healthy_present_device_counts_as_present_only() {
    let mut counts = HealthCounts::default();
    counts.add(true, 0).expect("čítá se");
    assert_eq!(
        (
            counts.observed,
            counts.present,
            counts.disabled,
            counts.absent,
            counts.problems
        ),
        (1, 1, 0, 0, 0)
    );
}

#[test]
fn a_disabled_device_counts_as_disabled_and_never_as_a_problem() {
    let mut counts = HealthCounts::default();
    // A disabled device that is still present.
    counts.add(true, DISABLED_PROBLEM_CODE).expect("čítá se");
    assert_eq!(
        (counts.present, counts.disabled, counts.problems),
        (1, 1, 0)
    );
    // A disabled device the present enumeration did not see.
    counts.add(false, DISABLED_PROBLEM_CODE).expect("čítá se");
    assert_eq!(
        (
            counts.observed,
            counts.present,
            counts.disabled,
            counts.absent,
            counts.problems
        ),
        (2, 1, 2, 1, 0)
    );
}

#[test]
fn any_other_problem_code_counts_against_the_present_devices() {
    let mut counts = HealthCounts::default();
    counts.add(true, 10).expect("čítá se");
    counts.add(false, 10).expect("čítá se");
    // An absent device's problem code is not a problem of the machine.
    assert_eq!(
        (
            counts.observed,
            counts.present,
            counts.disabled,
            counts.absent,
            counts.problems
        ),
        (2, 1, 0, 1, 1)
    );
}

#[test]
fn an_overflowing_count_refuses_the_whole_answer() {
    let mut counts = HealthCounts {
        observed: u32::MAX,
        ..HealthCounts::default()
    };
    assert_eq!(counts.add(true, 0), None);
}
