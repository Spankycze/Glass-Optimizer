use super::part2::*;

use super::*;

#[test]
fn a_widened_buffer_only_grows_and_only_inside_its_bound() {
    let mut names = vec![0u16; 4];
    assert_eq!(grow_names(&mut names, 9), Some(()));
    assert_eq!(names.len(), 10);
    // A request the buffer already covers is not an answer to grow it.
    assert_eq!(grow_names(&mut names, 2), None);
    assert_eq!(
        grow_names(&mut names, MAX_NAME_UNITS as u32 + 1),
        None,
        "past the bound"
    );
}

#[test]
fn a_reported_name_needs_its_terminator_inside_the_buffer() {
    let mut names = vec![0u16; 8];
    names[..3].copy_from_slice(&[0x41, 0x42, 0x43]);
    assert_eq!(checked_name_length(&names, 3), Some(3));
    // No units, no room for the terminator, or a name that runs on.
    assert_eq!(checked_name_length(&names, 0), None);
    assert_eq!(checked_name_length(&names, 8), None);
    names[3] = 0x44;
    assert_eq!(checked_name_length(&names, 3), None);
}

#[test]
fn a_key_that_is_missing_is_not_a_key_that_fails() {
    assert!(missing_key(ERROR_FILE_NOT_FOUND.0));
    assert!(missing_key(ERROR_PATH_NOT_FOUND.0));
    assert!(!missing_key(ERROR_SUCCESS.0));
    assert!(!missing_key(5));
}

#[test]
fn a_shell_path_becomes_terminated_utf16() {
    assert_eq!(wide(""), vec![0]);
    let path = wide(r"*\shellex");
    assert_eq!(path.last(), Some(&0));
    assert_eq!(
        String::from_utf16(&path[..path.len() - 1]).unwrap(),
        r"*\shellex"
    );
}

#[test]
fn the_acceptance_rule_is_the_prefix_and_nothing_else() {
    assert_eq!(accepts_clsid("{A}"), Some("{A}".to_owned()));
    assert_eq!(accepts_clsid("{"), Some("{".to_owned()));
    assert_eq!(accepts_clsid("A}"), None);
    assert_eq!(accepts_clsid(""), None);
    // The padding is the caller's step, not the rule's.
    assert_eq!(unpadded_handler_text("  {A}  "), "{A}");
    assert_eq!(unpadded_handler_text(""), "");
}

#[test]
fn only_a_braced_text_is_a_clsid_entry() {
    let clsid = "{645FF040-5081-101B-9F08-00AA002F954E}";
    assert_eq!(
        normalized_clsid(&format!("  {clsid} ")),
        Some(clsid.to_owned())
    );
    // A bare name is not a handler; the caller skips it rather than refusing.
    assert_eq!(normalized_clsid("Some.Name"), None);
    assert_eq!(normalized_clsid("   "), None);
    // The check is on the first trimmed character only, as the shell means it.
    assert_eq!(normalized_clsid("{half"), Some("{half".to_owned()));
}

#[test]
fn a_handler_without_a_blocked_list_is_enabled() {
    let mut scratch = Vec::new();
    assert_eq!(
        handler_enabled(None, "{645FF040-5081-101B-9F08-00AA002F954E}", &mut scratch),
        Some(true)
    );
}
