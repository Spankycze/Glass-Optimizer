use super::*;

fn units(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

/// NUL-terminated name list exactly as the batched entry points receive it.
fn names(values: &[&str]) -> Vec<u16> {
    values
        .iter()
        .flat_map(|value| value.encode_utf16().chain(std::iter::once(0)))
        .collect()
}

/// Raw scheduler answers, as the managed reader compares them.
const ERROR_FILE_NOT_FOUND: i32 = 0x8007_0002u32 as i32;
const ERROR_PATH_NOT_FOUND: i32 = 0x8007_0003u32 as i32;
const ERROR_ACCESS_DENIED: i32 = 0x8007_0005u32 as i32;
const ERROR_NOT_FOUND: i32 = 0x8007_0490u32 as i32;
const SCHED_TASK_NOT_FOUND: i32 = 0x8004_1325u32 as i32;
const SCHED_UNKNOWN_OBJECT: i32 = 0x8004_130Fu32 as i32;
const E_FAIL: i32 = 0x8000_4005u32 as i32;

#[test]
fn absence_set_matches_the_managed_read_superset() {
    // `TaskSchedulerComService.IsMissingTaskError`: a code listed on only one
    // side drops the whole batch back to the live COM reader.
    for code in [
        ERROR_FILE_NOT_FOUND,
        ERROR_PATH_NOT_FOUND,
        ERROR_NOT_FOUND,
        SCHED_TASK_NOT_FOUND,
        SCHED_UNKNOWN_OBJECT,
    ] {
        assert!(is_absence(code), "{code:#x} is an accepted absence");
    }
    // Refusals stay outside the set, so a task that could not be read is never
    // reported as missing.
    for code in [ERROR_ACCESS_DENIED, E_FAIL, 0, XML_ROW_NO_VERDICT] {
        assert!(!is_absence(code), "{code:#x} is not an absence");
    }
    assert_eq!(SCHED_E_NOT_FOUND, ERROR_NOT_FOUND);
}

#[test]
fn fold_only_folds_ascii_letters() {
    assert_eq!(fold(b'A' as u16), b'a' as u16);
    assert_eq!(fold(b'Z' as u16), b'z' as u16);
    assert_eq!(fold(b'`' as u16), b'`' as u16);
    assert_eq!(fold(b'@' as u16), b'@' as u16);
    assert_eq!(fold(0x0130), 0x0130);
}

#[test]
fn find_marker_is_case_insensitive_and_bounded() {
    let text = units("xxBootTriggerxx");
    assert_eq!(find_marker(&text, &units("boottrigger"), 0), Some(2));
    assert_eq!(find_marker(&text, &units("BootTrigger"), 3), None);
    // A marker longer than the text and an empty marker yield no match rather
    // than panicking; a start past the last offset clamps to the last one.
    assert_eq!(find_marker(&text, &units("xxBootTriggerxxx"), 0), None);
    assert_eq!(find_marker(&text, &[], 0), None);
    assert_eq!(
        find_marker(&text, &units("x"), text.len()),
        Some(text.len() - 1)
    );
    assert!(contains_marker(&text, &units("BOOT")));
    assert!(!contains_marker(&text, &units("Logon")));
}

#[test]
fn startup_command_returns_the_raw_encoded_command() {
    let boot = units(
        "<Task><Triggers><BootTrigger/></Triggers><Actions><Exec>\
         <Command>%22C:\\Tools\\a.exe%22 -x</Command></Exec></Actions></Task>",
    );
    assert_eq!(
        startup_command(&boot),
        (true, Some("%22C:\\Tools\\a.exe%22 -x".to_string()))
    );

    let logon = units("<LogonTrigger><Command>C:\\b.exe</Command>");
    assert_eq!(
        startup_command(&logon),
        (true, Some("C:\\b.exe".to_string()))
    );

    // No boot or logon trigger means no startup task, so the body is not read.
    let calendar = units("<CalendarTrigger><Command>C:\\c.exe</Command>");
    assert_eq!(startup_command(&calendar), (false, None));

    // A startup trigger without a body, or with an empty one, reports the
    // trigger but no executable, exactly as the managed reader returned null.
    assert_eq!(startup_command(&units("<BootTrigger/>")), (true, None));
    assert_eq!(
        startup_command(&units("<BootTrigger><Command></Command>")),
        (true, None)
    );
    assert_eq!(
        startup_command(&units("<BootTrigger><Command>unterminated")),
        (true, None)
    );
}

#[test]
fn split_name_addresses_the_root_and_nested_folders() {
    assert_eq!(split_name("Task"), Some(("\\", "Task")));
    assert_eq!(split_name("\\Task"), Some(("\\", "Task")));
    assert_eq!(split_name("\\ASUS\\Agent"), Some(("\\ASUS", "Agent")));
    // A trailing separator leaves the name whole instead of inventing an empty
    // leaf in the root folder.
    assert_eq!(split_name("\\ASUS\\"), Some(("\\", "ASUS\\")));
    assert_eq!(split_name("  \\ASUS\\Agent  "), Some(("\\ASUS", "Agent")));
    assert_eq!(split_name(""), None);
    assert_eq!(split_name("   "), None);
}

#[test]
fn split_managed_path_never_trims_the_name() {
    assert_eq!(split_managed_path("Task"), ("\\", "Task"));
    assert_eq!(split_managed_path("\\Task"), ("\\", "Task"));
    assert_eq!(split_managed_path("\\ASUS\\Agent"), ("\\ASUS", "Agent"));
    assert_eq!(split_managed_path("\\ASUS\\Agent\\"), ("\\ASUS\\Agent", ""));
    // The managed batch hands a padded name to the scheduler untouched.
    assert_eq!(split_managed_path(" Task"), ("\\", " Task"));
}

#[test]
fn split_names_requires_exactly_the_announced_batch() {
    let buffer = names(&["Task", "\\ASUS\\Agent"]);
    assert_eq!(
        split_names(&buffer, 2),
        Some(vec!["Task".to_string(), "\\ASUS\\Agent".to_string()])
    );

    // An empty name, a batch that ends early and a batch with a name past the
    // announced count are all argument errors instead of shorter verdicts.
    assert_eq!(split_names(&names(&[""]), 1), None);
    assert_eq!(split_names(&names(&["Task"]), 2), None);
    assert_eq!(split_names(&names(&["Task", "Extra"]), 1), None);

    // The name ceiling is inclusive; one unit more is refused.
    let longest = "x".repeat(RUNTIME_MAX_NAME_UNITS);
    assert!(split_names(&names(&[&longest]), 1).is_some());
    let too_long = "x".repeat(RUNTIME_MAX_NAME_UNITS + 1);
    assert_eq!(split_names(&names(&[&too_long]), 1), None);
}

#[test]
fn runtime_rows_writes_the_documented_row_layout() {
    let mut buffer = [0u8; RUNTIME_ROW_BYTES * 2];
    unsafe {
        write_row(buffer.as_mut_ptr(), 0, 7, 0b10, 1.5, 2.5);
        write_row(
            buffer.as_mut_ptr(),
            1,
            ERROR_FILE_NOT_FOUND,
            u32::MAX,
            -1.0,
            f64::MAX,
        );
        let first = buffer.as_ptr();
        assert_eq!(std::ptr::read_unaligned(first.cast::<i32>()), 7);
        assert_eq!(std::ptr::read_unaligned(first.add(4).cast::<u32>()), 0b10);
        assert_eq!(std::ptr::read_unaligned(first.add(8).cast::<f64>()), 1.5);
        assert_eq!(std::ptr::read_unaligned(first.add(16).cast::<f64>()), 2.5);
        let second = first.add(RUNTIME_ROW_BYTES);
        assert_eq!(
            std::ptr::read_unaligned(second.cast::<i32>()),
            ERROR_FILE_NOT_FOUND
        );
        assert_eq!(
            std::ptr::read_unaligned(second.add(16).cast::<f64>()),
            f64::MAX
        );
    }
}

#[test]
fn write_enable_row_writes_index_verdict_and_code() {
    let mut buffer = [0u8; ENABLE_ROW_BYTES * 2];
    unsafe {
        write_enable_row(buffer.as_mut_ptr(), 0, 3, ENABLE_ROLLBACK_FAILED, -1);
        write_enable_row(
            buffer.as_mut_ptr(),
            1,
            4,
            ENABLE_CANCELLED,
            ERROR_ACCESS_DENIED,
        );
        let first = buffer.as_ptr();
        assert_eq!(std::ptr::read_unaligned(first.cast::<u32>()), 3);
        assert_eq!(std::ptr::read_unaligned(first.add(4).cast::<u32>()), 6);
        assert_eq!(std::ptr::read_unaligned(first.add(8).cast::<i32>()), -1);
        let second = first.add(ENABLE_ROW_BYTES);
        assert_eq!(std::ptr::read_unaligned(second.cast::<u32>()), 4);
        assert_eq!(std::ptr::read_unaligned(second.add(4).cast::<u32>()), 5);
        assert_eq!(
            std::ptr::read_unaligned(second.add(8).cast::<i32>()),
            ERROR_ACCESS_DENIED
        );
    }
}

#[test]
fn runtime_rows_refuses_unusable_arguments_before_reaching_the_scheduler() {
    let mut out = [0u8; RUNTIME_ROW_BYTES];
    let one = names(&["Task"]);
    unsafe {
        assert_eq!(
            runtime_rows(std::ptr::null(), 0, 1, out.as_mut_ptr(), 24),
            87
        );
        assert_eq!(
            runtime_rows(one.as_ptr(), one.len() as i32, 1, std::ptr::null_mut(), 24),
            87
        );
        assert_eq!(runtime_rows(one.as_ptr(), 0, 1, out.as_mut_ptr(), 24), 87);
        assert_eq!(
            runtime_rows(one.as_ptr(), one.len() as i32, 0, out.as_mut_ptr(), 24),
            87
        );
        assert_eq!(
            runtime_rows(one.as_ptr(), one.len() as i32, 1, out.as_mut_ptr(), 23),
            87
        );
        assert_eq!(
            runtime_rows(one.as_ptr(), one.len() as i32, 1, out.as_mut_ptr(), -1),
            87
        );
        assert_eq!(
            runtime_rows(
                one.as_ptr(),
                one.len() as i32,
                RUNTIME_MAX_NAMES + 1,
                out.as_mut_ptr(),
                24
            ),
            87
        );
        // An empty name never becomes a row that looks like a verdict.
        let empty = names(&[""]);
        assert_eq!(
            runtime_rows(empty.as_ptr(), empty.len() as i32, 1, out.as_mut_ptr(), 24),
            87
        );
    }
}

#[test]
fn xml_batch_refuses_unusable_arguments_before_reaching_the_scheduler() {
    let mut out = [0u8; XML_ROW_HEADER];
    let one = names(&["Task"]);
    unsafe {
        assert_eq!(xml_batch(std::ptr::null(), 0, 1, out.as_mut_ptr(), 8), 87);
        assert_eq!(
            xml_batch(one.as_ptr(), one.len() as i32, 1, std::ptr::null_mut(), 8),
            87
        );
        assert_eq!(xml_batch(one.as_ptr(), 0, 1, out.as_mut_ptr(), 8), 87);
        assert_eq!(
            xml_batch(one.as_ptr(), one.len() as i32, 0, out.as_mut_ptr(), 8),
            87
        );
        assert_eq!(
            xml_batch(one.as_ptr(), one.len() as i32, 1, out.as_mut_ptr(), -1),
            87
        );
        assert_eq!(
            xml_batch(
                one.as_ptr(),
                one.len() as i32,
                RUNTIME_MAX_NAMES + 1,
                out.as_mut_ptr(),
                8
            ),
            87
        );
        let empty = names(&[""]);
        assert_eq!(
            xml_batch(empty.as_ptr(), empty.len() as i32, 1, out.as_mut_ptr(), 8),
            87
        );
    }
}

#[test]
fn set_enabled_checked_refuses_unusable_arguments_before_reaching_the_scheduler() {
    let mut out = [0u8; ENABLE_ROW_BYTES * 2];
    let one = names(&["Task"]);
    let wanted = [1i32];
    unsafe {
        assert_eq!(
            set_enabled_checked(
                std::ptr::null(),
                0,
                1,
                wanted.as_ptr(),
                std::ptr::null(),
                out.as_mut_ptr(),
                out.len()
            ),
            87
        );
        assert_eq!(
            set_enabled_checked(
                one.as_ptr(),
                one.len(),
                1,
                std::ptr::null(),
                std::ptr::null(),
                out.as_mut_ptr(),
                out.len()
            ),
            87
        );
        assert_eq!(
            set_enabled_checked(
                one.as_ptr(),
                one.len(),
                1,
                wanted.as_ptr(),
                std::ptr::null(),
                std::ptr::null_mut(),
                out.len()
            ),
            87
        );
        assert_eq!(
            set_enabled_checked(
                one.as_ptr(),
                one.len(),
                0,
                wanted.as_ptr(),
                std::ptr::null(),
                out.as_mut_ptr(),
                out.len()
            ),
            87
        );
        // Every row plus its rollback row has to fit, so a one-row buffer is
        // short for one name.
        assert_eq!(
            set_enabled_checked(
                one.as_ptr(),
                one.len(),
                1,
                wanted.as_ptr(),
                std::ptr::null(),
                out.as_mut_ptr(),
                ENABLE_ROW_BYTES
            ),
            87
        );
        let empty = names(&[""]);
        assert_eq!(
            set_enabled_checked(
                empty.as_ptr(),
                empty.len(),
                1,
                wanted.as_ptr(),
                std::ptr::null(),
                out.as_mut_ptr(),
                out.len()
            ),
            87
        );
    }
}

#[test]
fn single_name_entry_points_reject_null_and_blank_names() {
    let blank = units("   ")
        .iter()
        .copied()
        .chain(std::iter::once(0))
        .collect::<Vec<u16>>();
    unsafe {
        assert_eq!(register_from_xml(std::ptr::null(), std::ptr::null()), 87);
        assert_eq!(delete(std::ptr::null()), 87);
        assert_eq!(set_enabled(std::ptr::null(), true), 87);
        assert_eq!(state(std::ptr::null()), None);
        assert!(matches!(xml(std::ptr::null()), XmlOutcome::NoVerdict));

        // A blank name is an argument error before any scheduler call, so no
        // verdict is invented for it on either path.
        assert_eq!(delete(blank.as_ptr()), 87);
        assert_eq!(set_enabled(blank.as_ptr(), false), 87);
        assert_eq!(state(blank.as_ptr()), None);
        assert!(matches!(xml(blank.as_ptr()), XmlOutcome::NoVerdict));
    }
}
