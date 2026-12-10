use super::part1::*;
use super::part2::*;
use super::*;

fn text(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

fn ready() -> RecommendedInput {
    RecommendedInput {
        windows_build: 19_045,
        keep_features: 0,
        loaded: 1,
        supported: 1,
        tested: 1,
        recommended: 1,
        advanced: 0,
        excluded: 0,
        has_gpu: 1,
        has_network: 1,
        has_storage: 1,
        is_laptop: 0,
        has_printer: 0,
        has_bluetooth: 0,
        has_camera: 0,
        has_touch: 0,
    }
}

fn decide(input: &RecommendedInput, id: &str, group: &str, section: &str) -> (u32, u32, u32) {
    let result = evaluate(input, &text(id), &text(group), &text(section));
    (result.reason, result.tier, result.eligible)
}

#[test]
fn gates_follow_the_original_order() {
    let mut input = ready();
    input.loaded = 0;
    input.supported = 0;
    assert_eq!(
        decide(&input, "sys.mouse", "", ""),
        (NOT_LOADED, BLOCKED_TIER, 0)
    );
    input.loaded = 1;
    assert_eq!(
        decide(&input, "sys.mouse", "", ""),
        (UNSUPPORTED, BLOCKED_TIER, 0)
    );
}

#[test]
fn manual_and_excluded_gates_keep_their_tiers() {
    let mut input = ready();
    input.recommended = 0;
    assert_eq!(
        decide(&input, "sys.mouse", "", ""),
        (MANUAL, MANUAL_TIER, 0)
    );
    input.recommended = 1;
    input.advanced = 1;
    assert_eq!(
        decide(&input, "sys.mouse", "", ""),
        (MANUAL, MANUAL_TIER, 0)
    );
    input.advanced = 0;
    input.excluded = 1;
    assert_eq!(
        decide(&input, "sys.mouse", "", ""),
        (EXCLUDED, CUSTOM_TIER, 0)
    );
}

#[test]
fn missing_gpu_blocks_hags_and_hardware_acceleration() {
    let mut input = ready();
    input.has_gpu = 0;
    assert_eq!(
        decide(&input, "gpu.hags", "", ""),
        (NO_GPU, PROTECTED_TIER, 0)
    );
    assert_eq!(
        decide(&input, "video.hwaccel", "", ""),
        (NO_GPU, PROTECTED_TIER, 0)
    );
    input.has_gpu = 1;
    input.windows_build = 19_000;
    assert_eq!(
        decide(&input, "gpu.hags", "", ""),
        (HAGS_BUILD, BLOCKED_TIER, 0)
    );
    input.windows_build = 19_041;
    assert_eq!(decide(&input, "gpu.hags", "", "").0, HAGS);
}

#[test]
fn storage_and_network_guards_need_capacity() {
    let mut input = ready();
    input.has_storage = 0;
    assert_eq!(
        decide(&input, "storage.trim", "", ""),
        (NO_STORAGE, PROTECTED_TIER, 0)
    );
    let mut input = ready();
    input.has_network = 0;
    assert_eq!(
        decide(&input, "net.rss", "", "network"),
        (NO_NETWORK, PROTECTED_TIER, 0)
    );
    // The section match is ordinal, not case-insensitive.
    assert_eq!(decide(&input, "net.rss", "", "Network").0, GENERAL);
}

#[test]
fn laptop_power_tweaks_are_protected() {
    let mut input = ready();
    input.is_laptop = 1;
    for id in ["sys.powerthrottle", "sys.hibernation", "sys.faststartup"] {
        assert_eq!(
            decide(&input, id, "", ""),
            (LAPTOP_POWER, PROTECTED_TIER, 0)
        );
    }
    input.is_laptop = 0;
    assert_eq!(decide(&input, "sys.hibernation", "", "").0, GENERAL);
}

#[test]
fn kept_feature_blocks_matching_tweak_and_group() {
    let mut input = ready();
    input.keep_features = 1;
    assert_eq!(
        decide(&input, "sys.spooler", "", ""),
        (USED_FEATURE, PROTECTED_TIER, 0)
    );
    // Needles stay case-sensitive on id; only the group key is not.
    assert_eq!(decide(&input, "sys.SPOOLER", "", "").0, GENERAL);
    assert_eq!(
        decide(&input, "sys.custom", "PRINTER", ""),
        (USED_FEATURE, PROTECTED_TIER, 0)
    );
    assert_eq!(decide(&input, "sys.custom", "", "").0, GENERAL);
    // Camera is the sixth rule, so its reason carries its index.
    input.keep_features = 1 << 5;
    assert_eq!(decide(&input, "svc.stisvc", "", "").0, USED_FEATURE + 5);
}

#[test]
fn detected_hardware_auto_protects() {
    let mut input = ready();
    input.has_printer = 1;
    assert_eq!(
        decide(&input, "svc.spooler", "", ""),
        (DETECTED_PRINTER, AUTO_PROTECTED_TIER, 0)
    );
    input.has_printer = 0;
    input.has_bluetooth = 1;
    assert_eq!(decide(&input, "svc.bthserv", "", "").0, DETECTED_BLUETOOTH);
    input.has_bluetooth = 0;
    input.has_camera = 1;
    assert_eq!(decide(&input, "sys.camera", "", "").0, DETECTED_CAMERA);
    input.has_camera = 0;
    input.has_touch = 1;
    assert_eq!(decide(&input, "sys.pen", "", "").0, DETECTED_TOUCH);
    input.has_touch = 0;
    input.is_laptop = 1;
    assert_eq!(decide(&input, "svc.power", "", "").0, DETECTED_BATTERY);
}

#[test]
fn evidence_rows_keep_their_priority() {
    let mut input = ready();
    input.has_printer = 1;
    input.has_bluetooth = 1;
    assert_eq!(decide(&input, "svc.spooler", "", "").0, DETECTED_PRINTER);
    // A tweak the present hardware does not mention stays untouched.
    assert_eq!(decide(&input, "sys.mouse", "", "").0, GENERAL);
}

#[test]
fn late_rows_keep_the_original_priority() {
    let mut input = ready();
    input.is_laptop = 1;
    assert_eq!(
        late_protection(&input, &text("sys.powerthrottle")).map(|row| row.reason),
        Some(LAPTOP_HEAT)
    );
    input.is_laptop = 0;
    input.has_bluetooth = 1;
    assert_eq!(
        late_protection(&input, &text("svc.bthserv")).map(|row| row.reason),
        Some(BLUETOOTH_PRESENT)
    );
    assert!(late_protection(&input, &text("sys.mouse")).is_none());
}

#[test]
fn base_reason_keeps_its_priority() {
    let input = ready();
    assert_eq!(
        decide(&input, "mem.compression", "", ""),
        (MEMORY_COMPRESSION, SAFE_TIER, 1)
    );
    assert_eq!(decide(&input, "gpu.hags", "", ""), (HAGS, SAFE_TIER, 1));
    assert_eq!(decide(&input, "storage.trim", "", ""), (TRIM, SAFE_TIER, 1));
    assert_eq!(
        decide(&input, "net.rss", "", "network"),
        (NETWORK, SAFE_TIER, 1)
    );
    assert_eq!(decide(&input, "sys.mouse", "", ""), (GENERAL, SAFE_TIER, 1));
}

#[test]
fn untested_tweaks_need_revalidation() {
    let mut input = ready();
    input.tested = 0;
    assert_eq!(
        decide(&input, "sys.mouse", "", ""),
        (VERSION_MESSAGE, REVALIDATE_TIER, 1)
    );
    // The untested marker outranks the laptop hint.
    input.is_laptop = 1;
    assert_eq!(decide(&input, "sys.mouse", "", "").0, VERSION_MESSAGE);
    input.tested = 1;
    assert_eq!(
        decide(&input, "sys.mouse", "", ""),
        (GENERAL_LAPTOP, SAFE_TIER, 1)
    );
    // A named reason still outranks the untested marker.
    assert_eq!(
        decide(&input, "mem.compression", "", "").0,
        MEMORY_COMPRESSION
    );
}

#[test]
fn evaluate_entry_validates_evidence() {
    let input = ready();
    let id = text("sys.mouse");
    let mut output = RecommendedDecision::default();
    let call = |input: &RecommendedInput, output: *mut RecommendedDecision| unsafe {
        spanky_recommended_evaluate(
            input,
            id.as_ptr(),
            id.len() as i32,
            std::ptr::null(),
            0,
            std::ptr::null(),
            0,
            output,
        )
    };
    assert_eq!(call(&input, &mut output), 1);
    assert_eq!(output.reason, GENERAL);
    assert_eq!(output.eligible, 1);
    assert_eq!(call(&input, std::ptr::null_mut()), -1);

    let mut bad_flag = ready();
    bad_flag.advanced = 2;
    assert_eq!(call(&bad_flag, &mut output), -1);
    let mut bad_mask = ready();
    bad_mask.keep_features = 1 << USED_RULES.len();
    assert_eq!(call(&bad_mask, &mut output), -1);
    let mut null_id = ready();
    null_id.loaded = 0;
    assert_eq!(
        call(&null_id, &mut output),
        1,
        "unloaded evidence still yields a decision"
    );
}

#[test]
fn profile_mask_requires_every_entry() {
    let call = |entries: *const RecommendedText, count: i32, mask: *mut u32| unsafe {
        spanky_recommended_profile(0, entries, count, mask)
    };
    let printer = text("printer");
    let camera = text("camera");
    let entries = [
        RecommendedText {
            value: printer.as_ptr(),
            length: printer.len() as i32,
        },
        RecommendedText {
            value: camera.as_ptr(),
            length: camera.len() as i32,
        },
    ];
    let mut mask = 0;
    assert_eq!(call(entries.as_ptr(), 2, &mut mask), 0);
    assert_eq!(mask, (1 << 0) | (1 << 5));
    assert_eq!(call(std::ptr::null(), 0, &mut mask), 0);
    assert_eq!(mask, 0);

    let blank = text("  ");
    let whitespace = [RecommendedText {
        value: blank.as_ptr(),
        length: 2,
    }];
    assert_eq!(call(whitespace.as_ptr(), 1, &mut mask), 1);
    assert_eq!(mask, 0);

    let unknown = text("unknown");
    let unmapped = [
        RecommendedText {
            value: unknown.as_ptr(),
            length: unknown.len() as i32,
        },
        RecommendedText {
            value: std::ptr::null(),
            length: -1,
        },
    ];
    assert_eq!(call(unmapped.as_ptr(), 2, &mut mask), 1);
}

#[test]
fn profile_entry_codes_stop_at_the_first_doubt() {
    let call = |untrusted: u8, entries: *const RecommendedText, count: i32, mask: *mut u32| unsafe {
        spanky_recommended_profile(untrusted, entries, count, mask)
    };
    let printer = text("printer");
    let unknown = text("unknown");
    let entries = [
        RecommendedText {
            value: printer.as_ptr(),
            length: printer.len() as i32,
        },
        RecommendedText {
            value: unknown.as_ptr(),
            length: unknown.len() as i32,
        },
    ];
    let mut mask = 0;
    assert_eq!(call(0, entries.as_ptr(), 1, &mut mask), 0);
    assert_eq!(mask, 1);
    // Unmapped text contributes nothing but does not stop the scan.
    assert_eq!(call(0, entries.as_ptr(), 2, &mut mask), 0);
    assert_eq!(mask, 1);
    // A blank entry is a stop code, so no partial mask may be published.
    let blank = text("  ");
    let stop = [
        RecommendedText {
            value: printer.as_ptr(),
            length: printer.len() as i32,
        },
        RecommendedText {
            value: blank.as_ptr(),
            length: blank.len() as i32,
        },
    ];
    assert_eq!(call(0, stop.as_ptr(), 2, &mut mask), 1);
    assert_eq!(mask, 0);
    // Untrusted or default evidence asks the caller to stop reading.
    assert_eq!(call(1, entries.as_ptr(), 2, &mut mask), 1);
    assert_eq!(call(0, entries.as_ptr(), -1, &mut mask), 1);
    assert_eq!(mask, 0);
    // Bad counts, pointers and an unusable output are invalid evidence.
    assert_eq!(call(2, entries.as_ptr(), 2, &mut mask), -1);
    assert_eq!(call(0, std::ptr::null(), 0, &mut mask), 0);
    assert_eq!(call(0, std::ptr::null(), 1, &mut mask), -1);
    assert_eq!(call(0, entries.as_ptr(), -2, &mut mask), -1);
    assert_eq!(call(0, entries.as_ptr(), 1, std::ptr::null_mut()), -1);
}

#[test]
fn profile_entries_accumulate_rule_bits() {
    let printer = text("printer");
    let printer_again = text("printer");
    let camera = text("camera");
    let entries = [
        RecommendedText {
            value: printer.as_ptr(),
            length: printer.len() as i32,
        },
        RecommendedText {
            value: printer_again.as_ptr(),
            length: printer_again.len() as i32,
        },
        RecommendedText {
            value: camera.as_ptr(),
            length: camera.len() as i32,
        },
    ];
    let mut mask = 0;
    let result = unsafe { spanky_recommended_profile(0, entries.as_ptr(), 3, &mut mask) };
    assert_eq!(result, 0);
    // Repeats are idempotent; camera is rule six.
    assert_eq!(mask, (1 << 0) | (1 << 5));
}

#[test]
fn profile_helpers_classify_blank_entries_and_rule_bits() {
    assert!(is_blank(&text("  \t")));
    assert!(is_blank(&[]));
    assert!(!is_blank(&text("printer")));
    assert_eq!(rule_bits(&text("printer")), 1);
    assert_eq!(rule_bits(&text("hyperv")), 1 << 12);
    assert_eq!(rule_bits(&text("sys.mouse")), 0);
}
