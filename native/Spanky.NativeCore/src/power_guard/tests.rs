//! One full scheduled run per gate, including the retired shape it replaced.

use super::*;

fn units(text: &str) -> Vec<u16> {
    text.encode_utf16().collect()
}

const HOST: &str = "C:\\Program Files\\Spankyho Optimizer\\SpankyhoOptimizer.RuntimeHost.exe";
const SCRIPT: &str = "C:\\ProgramData\\SpankyhoOptimizer\\power-plan-guard.cmd";
const FLAG: &str = "--power-plan-guard";
const GUID: &str = "12345678-1234-5678-1234-567812345678";

fn owned(arguments: &str) -> Option<Option<String>> {
    owned_exec_guid(&units(HOST), &units(HOST), &units(arguments), &units(FLAG))
        .map(|answer| answer.map(|guid| String::from_utf16(&guid).unwrap()))
}

/// One full scheduled run: the mode flag plus the six values the guard reads.
fn guard_arguments(separator: &str) -> String {
    format!("{FLAG}{separator}{GUID}{separator}16{separator}5{separator}10{separator}8{separator}20")
}

#[test]
fn the_guard_payload_is_ours_and_reports_the_guid() {
    assert_eq!(owned(&guard_arguments(" ")), Some(Some(GUID.to_lowercase())));
}

#[test]
fn tabs_and_leading_spacing_are_still_the_same_run() {
    assert_eq!(
        owned(&format!("  {}", guard_arguments("\t"))),
        Some(Some(GUID.to_lowercase()))
    );
}

#[test]
fn the_mode_flag_is_matched_exactly_and_never_as_a_prefix() {
    // The managed proof is a case-sensitive pattern and only the spelling the
    // application emits is ours, so a case variant must not win the right to
    // replace the task. The host binary itself still recognises it.
    assert_eq!(owned(&guard_arguments(" ").to_uppercase()), Some(None));
    // A longer switch that only starts with the flag is a different mode.
    assert_eq!(
        owned(&format!("--power-plan-guard-x {GUID} 16 5 10 8 20")),
        Some(None)
    );
    // And a flag without the separating space has no parameters at all.
    assert_eq!(owned(&format!("{FLAG}{GUID} 16 5 10 8 20")), Some(None));
}

#[test]
fn a_foreign_command_or_the_retired_cmd_task_is_not_ours() {
    assert_eq!(
        owned_exec_guid(
            &units(SCRIPT),
            &units(HOST),
            &units(&guard_arguments(" ")),
            &units(FLAG)
        ),
        Some(None)
    );
    assert_eq!(owned("/D /S /C \"\"{SCRIPT}\""), Some(None));
    assert_eq!(owned(&format!("\"{HOST}\" {GUID} 16 5 10 8 20")), Some(None));
}

#[test]
fn shell_meta_and_a_second_command_are_not_ours() {
    assert_eq!(
        owned(&format!("{} & del x", guard_arguments(" "))),
        Some(None)
    );
    assert_eq!(
        owned(&format!("{FLAG} {} 16 5 10 8 20", GUID.replace('-', "%"))),
        Some(None)
    );
}

const CMD: &str = "C:\\WINDOWS\\system32\\cmd.exe";

/// The retired generator emitted each profile value twice, once decimal and
/// once as eight hex digits, because a batch file could not convert.
fn legacy_arguments(separator: &str, outer_quote: bool) -> String {
    let open = if outer_quote { "\"\"" } else { "\"" };
    let close = if outer_quote { "\"" } else { "" };
    format!(
        "/D{sep}/S{sep}/C{sep}{open}{SCRIPT}\" {GUID}{sep}20{sep}00000014{sep}100{sep}00000064\
         {sep}10{sep}0000000a{sep}8{sep}00000008{sep}15{sep}0000000f{close}",
        sep = separator,
    )
}

fn legacy(command: &str, arguments: &str) -> Option<Option<String>> {
    legacy_cmd_owned_guid(
        &units(command),
        &units(CMD),
        &units(arguments),
        &units(SCRIPT),
    )
    .map(|answer| answer.map(|guid| String::from_utf16(&guid).unwrap()))
}

#[test]
fn the_retired_cmd_task_is_ours_so_it_can_be_migrated() {
    // Both spellings `schtasks` produces, on both separators, and upper-case
    // switches, which `cmd.exe` also accepts as `/d`.
    assert_eq!(legacy(CMD, &legacy_arguments(" ", true)), Some(Some(GUID.to_lowercase())));
    assert_eq!(
        legacy(CMD, &legacy_arguments(" ", false)),
        Some(Some(GUID.to_lowercase()))
    );
    assert_eq!(
        legacy(CMD, &legacy_arguments("\t", true)),
        Some(Some(GUID.to_lowercase()))
    );
    assert_eq!(
        legacy(CMD, &legacy_arguments(" ", true).to_uppercase()),
        Some(Some(GUID.to_lowercase()))
    );
    // The command name is matched ignore-case too, and the surrounding quotes
    // were already removed by the managed XML reader.
    assert_eq!(
        legacy("c:\\windows\\system32\\CMD.EXE", &legacy_arguments(" ", true)),
        Some(Some(GUID.to_lowercase()))
    );
}

#[test]
fn only_the_script_run_first_counts_as_our_retired_task() {
    // A different vendor's script through the same cmd.exe.
    assert_eq!(
        legacy(CMD, &legacy_arguments(" ", true).replace(SCRIPT, "C:\\Other\\task.cmd")),
        Some(None)
    );
    // Our path merely mentioned later, while the shell runs something else:
    // a path in the argument position is not an executed command.
    assert_eq!(
        legacy(
            CMD,
            &format!("/D /S /C \"C:\\Other\\task.cmd\" \"{}\"", SCRIPT)
        ),
        Some(None)
    );
    // Not cmd.exe at all, and no switch run.
    assert_eq!(legacy(HOST, &legacy_arguments(" ", true)), Some(None));
    assert_eq!(legacy(CMD, &format!("\"{SCRIPT}\" {GUID} 20")), Some(None));
}

#[test]
fn the_retired_payload_stays_a_scalar_run() {
    // A second shell command, or any expansion, is not our generated run.
    assert_eq!(
        legacy(CMD, &format!("{} & del x", legacy_arguments(" ", true))),
        Some(None)
    );
    // Free-form text where a decimal or hexadecimal scalar belongs.
    assert_eq!(
        legacy(CMD, &legacy_arguments(" ", true).replace("00000014", "0x14")),
        Some(None)
    );
    // The retired generator emitted at most ten values after the GUID.
    assert_eq!(
        legacy(CMD, &format!("{} 16", legacy_arguments(" ", true))),
        Some(None)
    );
    // Nothing after the script, and an unbalanced outer quote.
    assert_eq!(legacy(CMD, "/D /S /C \"\""), Some(None));
    assert_eq!(
        legacy(CMD, &legacy_arguments(" ", true).replacen('"', "", 1)),
        Some(None)
    );
}

#[test]
fn an_identity_text_this_file_cannot_fold_declines() {
    // The scanned XML may hold anything, but a trusted path or script outside
    // ASCII is not this rule's to compare: the managed caller keeps it.
    assert_eq!(
        legacy_cmd_owned_guid(&units(CMD), &units("C:\\Ű:\\cmd.exe"), &[], &units(SCRIPT)),
        None
    );
    assert_eq!(
        legacy_cmd_owned_guid(
            &units(CMD),
            &units(CMD),
            &units(&legacy_arguments(" ", true)),
            &units("C:\\ProgramData\\Ű\\power-plan-guard.cmd")
        ),
        None
    );
    assert_eq!(
        legacy_cmd_owned_guid(&units(CMD), &units(CMD), &units(""), &[]),
        None
    );
}

#[test]
fn the_host_and_retired_proofs_do_not_answer_for_each_other() {
    // The host proof rejects the CMD task, and the retired proof rejects the
    // host task: widening one must not silently widen the other.
    assert_eq!(owned(&guard_arguments(" ")), Some(Some(GUID.to_lowercase())));
    assert_eq!(
        legacy(CMD, &guard_arguments(" ")),
        Some(None)
    );
    assert_eq!(
        legacy_cmd_owned_guid(
            &units(HOST),
            &units(HOST),
            &units(&guard_arguments(" ")),
            &units(FLAG)
        ),
        Some(None)
    );
}

#[test]
fn the_parameter_run_is_exactly_six_values() {
    assert_eq!(owned(FLAG), Some(None));
    assert_eq!(
        owned(&format!("{FLAG} {GUID} 16 5 10 8")),
        Some(None),
        "a missing profile value is not a guard run"
    );
    assert_eq!(
        owned(&format!("{FLAG} {GUID} 16 5 10 8 20 25")),
        Some(None),
        "an extra parameter is somebody else's command"
    );
}

#[test]
fn parameters_beyond_the_contract_must_be_decimal() {
    // The CMD guard passed hexadecimal duplicates of every value; the native
    // contract states each value once, so hex letters are no longer ours.
    assert_eq!(owned(&format!("{FLAG} {GUID} 16 5 10 8 20")), Some(Some(GUID.to_lowercase())));
    assert_eq!(owned(&format!("{FLAG} {GUID} 1f 5 10 8 20")), Some(None));
    assert_eq!(owned(&format!("{FLAG} {GUID} 16 5 10 8 -20")), Some(None));
    assert_eq!(owned(&format!("{FLAG} {GUID} 16 5 10 8 \"\"")), Some(None));
}

#[test]
fn a_guid_shape_that_is_not_a_guid_is_not_ours() {
    assert_eq!(owned(&format!("{FLAG} not-a-guid 16 5 10 8 20")), Some(None));
    assert_eq!(owned(&format!("{FLAG} {GUID}x 16 5 10 8 20")), Some(None));
}

#[test]
fn a_host_path_or_flag_outside_ascii_declines_instead_of_answering() {
    assert_eq!(
        owned_exec_guid(
            &units("C:\\ProgramData\u{a0}\\RuntimeHost.exe"),
            &units("C:\\ProgramData\u{a0}\\RuntimeHost.exe"),
            &units(&guard_arguments(" ")),
            &units(FLAG)
        ),
        None
    );
    assert_eq!(
        owned_exec_guid(&units(HOST), &units(HOST), &units(&guard_arguments(" ")), &units("--guard\u{a0}")),
        None
    );
}

#[test]
fn success_needs_a_complete_record_and_the_expected_guid() {
    let line = format!("[24.11.2026 07:00:00] OK guid={GUID} repaired=2 attempt=1");
    assert!(status_line_is_successful(
        &units(&line),
        &units(GUID.to_uppercase().as_str()),
        true
    ));
    assert!(!status_line_is_successful(
        &units(&line),
        &units(GUID),
        false
    ));
    assert!(!status_line_is_successful(
        &units(&line),
        &units("00000000-0000-0000-0000-000000000000"),
        true
    ));
}

#[test]
fn a_partial_or_retailored_line_is_not_success() {
    let ok = format!("[x] OK guid={GUID} repaired=2 attempt=1");
    assert!(status_line_is_successful(&units(&ok), &units(GUID), true));
    for tail in [
        " repaired=2 attempt=1 ",
        " repaired=01234567890 attempt=1",
        " repaired=2 attempt=4",
        " repaired=2 attempt=0",
        " repaired= attempt=1",
        " repaired=2 attempts=1",
    ] {
        let line = format!("[x] OK guid={GUID}{tail}");
        assert!(
            !status_line_is_successful(&units(&line), &units(GUID), true),
            "tail {tail:?}"
        );
    }
}

#[test]
fn the_stamp_window_is_one_hundred_units_and_stops_at_the_bracket() {
    let stamp = "a".repeat(100);
    let line = format!("[{stamp}] OK guid={GUID} repaired=1 attempt=3");
    assert!(status_line_is_successful(&units(&line), &units(GUID), true));
    let line = format!("[{}a] OK guid={GUID} repaired=1 attempt=3", "a".repeat(100));
    assert!(!status_line_is_successful(
        &units(&line),
        &units(GUID),
        true
    ));
    let line = format!("[a\nb] OK guid={GUID} repaired=1 attempt=3");
    assert!(!status_line_is_successful(
        &units(&line),
        &units(GUID),
        true
    ));
}

#[test]
fn a_blank_line_or_a_non_canonical_expectation_answers_no() {
    assert!(!status_line_is_successful(
        &units("\u{a0}"),
        &units(GUID),
        true
    ));
    assert!(!status_line_is_successful(
        &units("x"),
        &units("{12345678-1234-5678-1234-567812345678}"),
        true
    ));
}

#[test]
fn the_bcd_read_back_finds_the_setting_only_as_a_line_head() {
    let text = "Some Latin text\r\n    disabledynamictick   Yes\r\nother\r\n";
    assert_eq!(
        setting_line_present(&units(text), &units("DisabledynamicTick")),
        Some(true)
    );
    let text = "identifier {current}\r\nother\r\n";
    assert_eq!(
        setting_line_present(&units(text), &units("current")),
        Some(false)
    );
    // A value-less line still ends in spacing, so the rule reads it as
    // present; the managed regex has no stricter requirement.
    let text = "description  x\r\n";
    assert_eq!(
        setting_line_present(&units(text), &units("description")),
        Some(true)
    );
    let text = "description\r\n";
    assert_eq!(
        setting_line_present(&units(text), &units("description")),
        Some(true)
    );
    let text = "description";
    assert_eq!(
        setting_line_present(&units(text), &units("description")),
        Some(false)
    );
}

#[test]
fn the_bcd_spacing_is_the_one_set_trim_and_regex_share() {
    // Measured unit by unit over the basic plane: `\s` is
    // `[\f\n\r\t\v\x85\p{Z}]`, so U+205F (Zs), U+2028 (Zl) and U+2029 (Zp)
    // all space the name off, exactly as `char.IsWhiteSpace` does.
    for sep in ['\u{205f}', '\u{2028}', '\u{2029}', '\u{a0}', '\u{1680}'] {
        let text = format!("\u{3000}useplatformclock{sep}\r\nYes");
        assert_eq!(
            setting_line_present(&units(&text), &units("useplatformclock")),
            Some(true),
            "separator {:X}",
            sep as u32
        );
    }
    let text = "\u{3000}useplatformclock\u{200b}\r\nYes";
    assert_eq!(
        setting_line_present(&units(text), &units("useplatformclock")),
        Some(false)
    );
}

#[test]
fn a_non_ascii_setting_name_declines() {
    assert_eq!(
        setting_line_present(&units("x\r\n"), &units("p\u{159}\u{00ed}kaz")),
        None
    );
}

#[test]
fn an_empty_setting_name_is_not_an_answer() {
    assert_eq!(setting_line_present(&units("  x\r\n"), &[]), None);
}
