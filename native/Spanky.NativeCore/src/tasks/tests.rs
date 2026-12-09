use super::enable::*;
use super::inventory::*;
use super::runtime::*;
use super::select::*;

use super::*;

fn units(text: &str) -> Vec<u16> {
    text.encode_utf16().collect()
}

fn text_of(constant: &[u16]) -> String {
    String::from_utf16_lossy(constant)
}

#[test]
fn only_the_five_absence_codes_answer_as_absent() {
    for code in [
        WIN32_FILE_NOT_FOUND,
        WIN32_PATH_NOT_FOUND,
        SCHED_E_NOT_FOUND,
        SCHED_E_TASK_NOT_FOUND,
        SCHED_E_UNKNOWN_OBJECT,
    ] {
        assert!(is_absence(code), "{code:#x}");
    }
    // Access denied, zero and the neighbours of the known codes are refusals: a
    // destructive caller must not read them as "nothing left to clean up".
    for code in [
        0i32,
        5,
        0x8007_0005u32 as i32,
        SCHED_E_UNKNOWN_OBJECT.wrapping_add(1),
        SCHED_E_TASK_NOT_FOUND.wrapping_sub(1),
    ] {
        assert!(!is_absence(code), "{code:#x}");
    }
}

#[test]
fn the_marker_fold_folds_ascii_letters_and_nothing_else() {
    assert_eq!(fold(u16::from(b'A')), u16::from(b'a'));
    assert_eq!(fold(u16::from(b'a')), u16::from(b'a'));
    // `@` sits just before `A` and the backtick just after `Z`; neither folds.
    assert_eq!(fold(u16::from(b'@')), u16::from(b'@'));
    assert_eq!(fold(u16::from(b'`')), u16::from(b'`'));
    assert_eq!(fold(0x00C4), 0x00C4);
}

#[test]
fn a_marker_is_found_from_the_search_start_but_not_before_it() {
    let haystack = units("<Command>cmd.exe</COMMAND>");
    assert_eq!(find_marker(&haystack, &OPEN_COMMAND, 0), Some(0));
    assert_eq!(find_marker(&haystack, &units("</command>"), 0), Some(16));
    assert_eq!(find_marker(&haystack, &units("cmd.exe"), 9), Some(9));
    // Starting past the match, or past the text, has no answer.
    assert_eq!(find_marker(&haystack, &units("cmd.exe"), 10), None);
    assert_eq!(find_marker(&haystack, &units("CMD"), 14), None);
    // An empty marker is no marker at all.
    assert_eq!(find_marker(&haystack, &[], 0), None);
    assert!(contains_marker(&haystack, &units("CMD.EXE")));
    assert!(!contains_marker(&haystack, &units("powershell")));
}

#[test]
fn a_startup_trigger_yields_the_raw_command_body() {
    let boot = text_of(&BOOT_TRIGGER);
    let logon = text_of(&LOGON_TRIGGER);
    let open = text_of(&OPEN_COMMAND);
    let close = text_of(&CLOSE_COMMAND);

    let boot_xml = units(&format!(
        "<Task>{boot}><Exec>{open}C:\\x.cmd{close}</Exec></Task>"
    ));
    assert_eq!(
        startup_command(&boot_xml),
        (true, Some("C:\\x.cmd".to_owned()))
    );

    let logon_xml = units(&format!(
        "<Task>{logon}><Exec>{open}run.exe{close}</Exec></Task>"
    ));
    assert_eq!(
        startup_command(&logon_xml),
        (true, Some("run.exe".to_owned()))
    );

    // A task without either trigger has no startup command.
    let plain = units(&format!("<Task><Exec>{open}x{close}</Exec></Task>"));
    assert_eq!(startup_command(&plain), (false, None));
}

#[test]
fn a_startup_trigger_without_a_usable_body_yields_no_command() {
    let boot = text_of(&BOOT_TRIGGER);
    let open = text_of(&OPEN_COMMAND);
    let close = text_of(&CLOSE_COMMAND);

    // The trigger alone names a startup task whose command cannot be read.
    let bare = units(&format!("<Task>{boot}></Task>"));
    assert_eq!(startup_command(&bare), (true, None));

    // An opened command with no close tag is the same answer.
    let unterminated = units(&format!("<Task>{boot}><Exec>{open}C:\\x.cmd</Exec></Task>"));
    assert_eq!(startup_command(&unterminated), (true, None));

    // An empty body is not an executable either.
    let empty = units(&format!("<Task>{boot}>{open}{close}</Task>"));
    assert_eq!(startup_command(&empty), (true, None));
}

#[test]
fn a_task_name_splits_into_the_folder_and_the_leaf() {
    assert_eq!(split_name("Task"), Some(("\\", "Task")));
    assert_eq!(split_name("\\Task"), Some(("\\", "Task")));
    assert_eq!(split_name("\\ASUS\\Agent"), Some(("\\ASUS", "Agent")));
    // The scheduler name is trimmed the way `schtasks /TN` allows it.
    assert_eq!(split_name("  \\ASUS\\Agent  "), Some(("\\ASUS", "Agent")));
    // A trailing separator names no leaf, so the whole text stays the leaf.
    assert_eq!(split_name("\\ASUS\\"), Some(("\\", "ASUS\\")));
    assert_eq!(split_name(""), None);
    assert_eq!(split_name("   "), None);
}

#[test]
fn a_managed_path_split_keeps_the_trailing_leaf_empty() {
    assert_eq!(split_managed_path("Task"), ("\\", "Task"));
    assert_eq!(split_managed_path("\\Task"), ("\\", "Task"));
    assert_eq!(split_managed_path("\\ASUS\\Agent"), ("\\ASUS", "Agent"));
    // Unlike a `/TN` name, the managed splitter never moves a trailing
    // separator into the leaf: the leaf is simply empty.
    assert_eq!(split_managed_path("\\ASUS\\"), ("\\ASUS", ""));
}

#[test]
fn a_runtime_batch_needs_exactly_the_announced_names() {
    let names = units("a\0bb\0");
    assert_eq!(
        split_names(&names, 2),
        Some(vec!["a".to_owned(), "bb".to_owned()])
    );
    // One name announced while two are carried is a size disagreement.
    assert_eq!(split_names(&names, 1), None);
    // An empty name is not a name.
    assert_eq!(split_names(&units("a\0\0"), 2), None);
    // A name without its terminator cannot be read at all.
    assert_eq!(split_names(&units("ab"), 1), None);
    // The bound is inclusive; one unit more refuses the batch.
    let longest = format!("{}\0", "x".repeat(RUNTIME_MAX_NAME_UNITS));
    assert!(split_names(&units(&longest), 1).is_some());
    let too_long = format!("{}\0", "x".repeat(RUNTIME_MAX_NAME_UNITS + 1));
    assert_eq!(split_names(&units(&too_long), 1), None);
}

#[test]
fn a_runtime_row_keeps_the_offsets_the_caller_reads() {
    let mut out = vec![0u8; RUNTIME_ROW_BYTES * 2];
    // SAFETY: the buffer holds exactly two rows, and the row written is the
    // second one.
    unsafe {
        // Rows carry HRESULTs, so a refused argument is the ERR_ form.
        write_row(out.as_mut_ptr(), 1, 0x8007_0057u32 as i32, 3, 1.5, -2.25);
        let row = out.as_ptr().add(RUNTIME_ROW_BYTES);
        assert_eq!(
            std::ptr::read_unaligned(row.cast::<i32>()),
            0x8007_0057u32 as i32
        );
        assert_eq!(std::ptr::read_unaligned(row.add(4).cast::<u32>()), 3);
        assert_eq!(std::ptr::read_unaligned(row.add(8).cast::<f64>()), 1.5);
        assert_eq!(std::ptr::read_unaligned(row.add(16).cast::<f64>()), -2.25);
        // The first row is untouched by a write to the second.
        assert_eq!(std::ptr::read_unaligned(out.as_ptr().cast::<i32>()), 0);
    }
}

#[test]
fn a_checked_enable_row_carries_the_index_the_verdict_and_the_code() {
    let mut out = vec![0u8; ENABLE_ROW_BYTES * 2];
    // SAFETY: the buffer holds exactly two rows, and the row written is the
    // second one.
    unsafe {
        write_enable_row(out.as_mut_ptr(), 1, 7, ENABLE_REFUSED, 5);
        let row = out.as_ptr().add(ENABLE_ROW_BYTES);
        assert_eq!(std::ptr::read_unaligned(row.cast::<u32>()), 7);
        assert_eq!(
            std::ptr::read_unaligned(row.add(4).cast::<u32>()),
            ENABLE_REFUSED
        );
        assert_eq!(std::ptr::read_unaligned(row.add(8).cast::<i32>()), 5);
        // The first row is untouched by a write to the second.
        assert_eq!(std::ptr::read_unaligned(out.as_ptr().cast::<u32>()), 0);
    }
}

fn runtime_names(names: &[&str]) -> Vec<u16> {
    names
        .iter()
        .flat_map(|name| name.encode_utf16().chain(std::iter::once(0)))
        .collect()
}

fn row_status(row: &[u8]) -> i32 {
    i32::from_le_bytes(row[..4].try_into().unwrap())
}

#[test]
fn runtime_rows_refuse_unusable_arguments() {
    let names = runtime_names(&["Task"]);
    let units = names.len() as i32;
    let mut out = vec![0u8; RUNTIME_ROW_BYTES];
    let capacity = RUNTIME_ROW_BYTES as i32;

    // SAFETY: every pointer either is null or covers one row of storage.
    unsafe {
        assert_eq!(
            runtime_rows(std::ptr::null(), units, 1, out.as_mut_ptr(), capacity),
            87
        );
        assert_eq!(
            runtime_rows(names.as_ptr(), units, 1, std::ptr::null_mut(), capacity),
            87
        );
        assert_eq!(
            runtime_rows(names.as_ptr(), units, 0, out.as_mut_ptr(), capacity),
            87
        );
        assert_eq!(
            runtime_rows(names.as_ptr(), 0, 1, out.as_mut_ptr(), capacity),
            87
        );
        assert_eq!(
            runtime_rows(
                names.as_ptr(),
                units,
                RUNTIME_MAX_NAMES + 1,
                out.as_mut_ptr(),
                capacity
            ),
            87
        );
        // A negative capacity, and one row short of the announced batch.
        assert_eq!(
            runtime_rows(names.as_ptr(), units, 1, out.as_mut_ptr(), -1),
            87
        );
        assert_eq!(
            runtime_rows(names.as_ptr(), units, 1, out.as_mut_ptr(), 1),
            87
        );
    }
}

#[test]
fn a_blank_name_reports_the_invalid_argument_hresult() {
    let names = runtime_names(&["   "]);
    let mut out = vec![0u8; RUNTIME_ROW_BYTES];

    // SAFETY: the list carries exactly one terminated name and `out` one row.
    let rc = unsafe {
        runtime_rows(
            names.as_ptr(),
            names.len() as i32,
            1,
            out.as_mut_ptr(),
            RUNTIME_ROW_BYTES as i32,
        )
    };
    assert_eq!(rc, 0);
    assert_eq!(row_status(&out), 0x8007_0057_u32 as i32);
    assert_eq!(&out[4..], &[0u8; 20]);
}

#[test]
fn a_missing_task_is_a_row_carrying_its_hresult() {
    let names = runtime_names(&["__SpankyNoSuchTask42__"]);
    let mut out = vec![0u8; RUNTIME_ROW_BYTES];

    // SAFETY: the list carries exactly one terminated name and `out` one row.
    let rc = unsafe {
        runtime_rows(
            names.as_ptr(),
            names.len() as i32,
            1,
            out.as_mut_ptr(),
            RUNTIME_ROW_BYTES as i32,
        )
    };
    assert_eq!(rc, 0);
    let status = row_status(&out);
    assert!(
        status < 0,
        "a missing task reports an HRESULT, got {status:#x}"
    );
    assert_eq!(&out[4..], &[0u8; 20]);
}

#[test]
fn two_names_in_one_folder_each_get_their_own_row() {
    let names = runtime_names(&["__SpankyNoSuchTaskA__", "__SpankyNoSuchTaskB__"]);
    let mut out = vec![0u8; RUNTIME_ROW_BYTES * 2];

    // SAFETY: the list carries two terminated names and `out` two rows.
    let rc = unsafe {
        runtime_rows(
            names.as_ptr(),
            names.len() as i32,
            2,
            out.as_mut_ptr(),
            (RUNTIME_ROW_BYTES * 2) as i32,
        )
    };
    assert_eq!(rc, 0);
    // The root folder is opened once and both lookups report their own HRESULT.
    assert!(row_status(&out[..RUNTIME_ROW_BYTES]) < 0);
    assert!(row_status(&out[RUNTIME_ROW_BYTES..]) < 0);
}
