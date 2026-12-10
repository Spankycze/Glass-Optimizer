use super::part2::*;

use super::*;

fn changelog(mode: Mode) -> Changelog {
    Changelog {
        mode,
        limit: 10,
        entries: Vec::new(),
        current: None,
        detail: Detail::default(),
        fed: false,
        finished: false,
        byte_end: 0,
    }
}

fn units(text: &str) -> Vec<u16> {
    text.encode_utf16().collect()
}

fn input_for(text: &[u16], line_start: i32, following: i32) -> ChangelogInput {
    ChangelogInput {
        text: text.as_ptr(),
        length: text.len() as i32,
        line_start,
        following,
    }
}

#[test]
fn a_full_feed_drops_only_the_cr_of_a_crlf_pair() {
    assert_eq!(crlf_line(&units("abc\r"), true), units("abc"));
    // The final line has no following line, so its CR stays.
    assert_eq!(crlf_line(&units("abc\r"), false), units("abc\r"));
    assert_eq!(crlf_line(&units("abc"), true), units("abc"));
    assert_eq!(crlf_line(&units(""), true), Vec::<u16>::new());
}

#[test]
fn an_index_line_drops_its_cr_and_only_the_first_line_its_bom() {
    assert_eq!(index_line(&units("line\r"), 5), units("line"));
    let first = units("\u{feff}line");
    assert_eq!(index_line(&first, 0), units("line"));
    // The BOM is kept when the line is not the first one.
    assert_eq!(index_line(&first, 12), first);
}

#[test]
fn index_offsets_must_be_contiguous_and_advance() {
    let text = units("line");
    assert!(index_offsets_are_usable(&input_for(&text, 0, 4), 0));
    assert!(!index_offsets_are_usable(&input_for(&text, 0, 4), 2));
    assert!(!index_offsets_are_usable(&input_for(&text, 4, 4), 4));
    assert!(!index_offsets_are_usable(&input_for(&text, 4, 2), 4));
}

#[test]
fn a_finished_or_replayed_feed_is_refused_before_any_parsing() {
    let text = units("line");
    let input = input_for(&text, 0, 4);

    let mut state = changelog(Mode::Preview);
    assert!(feed_request_is_usable(&state, &input));
    state.fed = true;
    assert!(feed_request_is_usable(&state, &input));
    state.finished = true;
    assert!(!feed_request_is_usable(&state, &input));

    let mut full = changelog(Mode::Full);
    full.fed = true;
    assert!(!feed_request_is_usable(&full, &input));

    let mut detail = changelog(Mode::Detail);
    detail.fed = true;
    assert!(!feed_request_is_usable(&detail, &input));

    let negative = input_for(&text, 0, 0);
    let negative = ChangelogInput {
        length: -1,
        ..negative
    };
    assert!(!feed_request_is_usable(
        &changelog(Mode::Preview),
        &negative
    ));
}

#[test]
fn the_ffi_feed_answers_one_then_refuses_a_second_full_feed() {
    let handle = spanky_changelog_create(1, 10);
    assert!(!handle.is_null());
    let text = units("# 17.301\n- popis\n");
    let input = input_for(&text, 0, 0);
    unsafe {
        assert_eq!(spanky_changelog_feed(handle, &input), 1);
        assert_eq!(spanky_changelog_feed(handle, &input), -1);
        assert_eq!(spanky_changelog_feed(std::ptr::null_mut(), &input), -1);
        spanky_changelog_destroy(handle);
    }
}
