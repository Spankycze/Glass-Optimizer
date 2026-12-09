use super::*;

fn temp_root(label: &str) -> std::path::PathBuf {
    let unique = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|elapsed| elapsed.as_nanos())
        .unwrap_or_default();
    let root = std::env::temp_dir().join(format!("spanky-archive-tree-{label}-{unique}"));
    std::fs::create_dir_all(&root).unwrap();
    root
}

fn path_text(path: &std::path::Path) -> &str {
    path.to_str().unwrap()
}

#[test]
fn a_directory_is_classified_by_what_it_is() {
    let root = temp_root("state");
    let file = root.join("file.txt");
    std::fs::write(&file, b"x").unwrap();

    assert!(matches!(
        directory_state(path_text(&root)),
        DirectoryState::Readable
    ));
    // A file and a missing path both end the walk without a verdict.
    assert!(matches!(
        directory_state(path_text(&file)),
        DirectoryState::Unreadable
    ));
    assert!(matches!(
        directory_state(path_text(&root.join("missing"))),
        DirectoryState::Unreadable
    ));

    std::fs::remove_dir_all(&root).ok();
}

#[test]
fn an_empty_directory_is_valid() {
    let root = temp_root("empty");
    assert_eq!(validate(path_text(&root)), Some(VALID));
    std::fs::remove_dir_all(&root).ok();
}

#[test]
fn a_missing_root_and_a_file_root_have_no_verdict() {
    let root = temp_root("missing");
    let file = root.join("file.txt");
    std::fs::write(&file, b"x").unwrap();

    assert_eq!(validate(path_text(&root.join("missing"))), None);
    assert_eq!(validate(path_text(&file)), None);

    std::fs::remove_dir_all(&root).ok();
}

#[test]
fn a_nested_tree_is_valid() {
    let root = temp_root("nested");
    let inner = root.join("inner");
    std::fs::create_dir_all(&inner).unwrap();
    std::fs::write(inner.join("a.txt"), b"abc").unwrap();
    std::fs::write(root.join("b.txt"), b"de").unwrap();

    assert_eq!(validate(path_text(&root)), Some(VALID));

    std::fs::remove_dir_all(&root).ok();
}

#[test]
fn the_entry_tally_stops_at_its_limit() {
    let mut tally = Tally {
        entries: MAX_ENTRIES - 1,
        ..Tally::default()
    };
    assert_eq!(tally.add_entry(), None);
    assert_eq!(tally.add_entry(), Some(TOO_MANY_ENTRIES));
}

#[test]
fn the_byte_tally_stops_at_its_limit() {
    let mut tally = Tally {
        total_bytes: MAX_TOTAL_BYTES - 1,
        ..Tally::default()
    };
    assert_eq!(tally.add_bytes(1), None);
    assert_eq!(tally.add_bytes(1), Some(TOTAL_TOO_LARGE));
    // A size that cannot be added at all is the same verdict.
    let mut tally = Tally {
        total_bytes: u64::MAX,
        ..Tally::default()
    };
    assert_eq!(tally.add_bytes(1), Some(TOTAL_TOO_LARGE));
}

#[test]
fn a_reparse_point_inside_the_tree_is_rejected() {
    let root = temp_root("reparse");
    let target = root.join("target");
    std::fs::create_dir_all(&target).unwrap();
    let link = root.join("link");
    if std::os::windows::fs::symlink_dir(&target, &link).is_err() {
        // Creating a link needs developer mode or elevation; nothing to check here.
        std::fs::remove_dir_all(&root).ok();
        return;
    }

    assert_eq!(validate(path_text(&root)), Some(DIRECTORY_REJECTED));
    // A reparse point handed in as the root is its own verdict.
    assert_eq!(validate(path_text(&link)), Some(ROOT_REPARSE));

    std::fs::remove_dir_all(&root).ok();
}
