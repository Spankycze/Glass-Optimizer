use super::*;
use std::fs;
use std::path::PathBuf;
use std::time::{SystemTime, UNIX_EPOCH};

/// A find record padded exactly the way `WIN32_FIND_DATAW` pads it, so the
/// helpers see the terminating NUL and the units behind it.
fn record(name: &str) -> [u16; FIND_NAME_UNITS] {
    let mut raw = [0u16; FIND_NAME_UNITS];
    for (slot, unit) in raw.iter_mut().zip(name.encode_utf16()) {
        *slot = unit;
    }
    raw
}

fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

/// One scratch tree outside the crate, removed even when an assertion fails.
struct Tree {
    root: PathBuf,
}

impl Tree {
    fn new(tag: &str) -> Self {
        let nanos = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map(|d| d.as_nanos())
            .unwrap_or(0);
        let root = std::env::temp_dir().join(format!(
            "spanky-dir-walk-{tag}-{}-{nanos}",
            std::process::id()
        ));
        fs::create_dir_all(&root).expect("create scratch root");
        Self { root }
    }

    fn path(&self) -> String {
        self.root.to_string_lossy().into_owned()
    }

    fn dir(&self, relative: &str) -> String {
        let path = self.root.join(relative);
        fs::create_dir_all(&path).expect("create scratch dir");
        path.to_string_lossy().into_owned()
    }

    fn file(&self, relative: &str, bytes: usize) -> String {
        let path = self.root.join(relative);
        if let Some(parent) = path.parent() {
            fs::create_dir_all(parent).expect("create scratch parent");
        }
        fs::write(&path, vec![0u8; bytes]).expect("write scratch file");
        path.to_string_lossy().into_owned()
    }
}

impl Drop for Tree {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.root);
    }
}

#[test]
fn pattern_appends_the_wildcard_once_whatever_prefix_the_root_carries() {
    let windows = format!("C:{SEPARATOR}Windows");
    let expected = format!("{EXTENDED_PREFIX}C:{SEPARATOR}Windows{SEPARATOR}*");
    assert_eq!(pattern_for(&windows), expected);
    // A root that already carries the prefix must not collect a second one.
    let prefixed = format!("{EXTENDED_PREFIX}C:{SEPARATOR}Windows");
    assert_eq!(pattern_for(&prefixed), expected);
}

#[test]
fn join_never_doubles_the_separator() {
    let plain = format!("C:{SEPARATOR}Cache");
    let trailing = format!("C:{SEPARATOR}Cache{SEPARATOR}");
    let expected = format!("C:{SEPARATOR}Cache{SEPARATOR}File.bin");
    assert_eq!(join(&plain, "File.bin"), expected);
    assert_eq!(join(&trailing, "File.bin"), expected);
}

#[test]
fn entry_units_stop_at_the_terminator_and_keep_a_full_buffer() {
    assert_eq!(entry_units(&record("cache.db")), wide("cache.db"));
    // A name that fills the buffer has no NUL to stop at; every unit counts.
    let full = record(&"x".repeat(FIND_NAME_UNITS));
    assert_eq!(entry_units(&full).len(), FIND_NAME_UNITS);
}

#[test]
fn entry_name_decodes_a_padded_record_lossily() {
    assert_eq!(entry_name(&record("Öl.dll")), "Öl.dll");
    let mut lone_surrogate = [0u16; FIND_NAME_UNITS];
    lone_surrogate[0] = 0xD800;
    assert_eq!(entry_name(&lone_surrogate), "\u{FFFD}");
}

#[test]
fn only_the_two_dot_records_are_skipped() {
    assert!(is_dot_entry(&record(".")));
    assert!(is_dot_entry(&record("..")));
    // Names that merely start with a dot are real entries and must be counted.
    assert!(!is_dot_entry(&record(".cache")));
    assert!(!is_dot_entry(&record("...")));
    assert!(!is_dot_entry(&[0u16; FIND_NAME_UNITS]));
}

#[test]
fn encode_appends_one_terminator_and_borrows_the_same_units() {
    let text = format!("C:{SEPARATOR}Temp");
    let mut expected = wide(&text);
    expected.push(0);
    let units = encode(&text);
    assert_eq!(units, expected);
    assert!(!as_pcwstr(&units).is_null());
}

#[test]
fn totals_absorb_into_one_row() {
    let mut totals = Usage {
        files: 1,
        bytes: 2,
        dirs: 3,
        reparse: 4,
        errors: 5,
        depth_limited: 6,
    };
    totals.absorb(&Usage {
        files: 10,
        bytes: 20,
        dirs: 30,
        reparse: 40,
        errors: 50,
        depth_limited: 60,
    });
    assert_eq!(totals.files, 11);
    assert_eq!(totals.bytes, 22);
    assert_eq!(totals.dirs, 33);
    assert_eq!(totals.reparse, 44);
    assert_eq!(totals.errors, 55);
    assert_eq!(totals.depth_limited, 66);
}

#[test]
fn a_null_or_zero_flag_never_cancels() {
    assert!(!cancelled(std::ptr::null()));
    let idle = 0i32;
    assert!(!cancelled(&idle as *const i32));
    let stopped = 7i32;
    assert!(cancelled(&stopped as *const i32));
}

#[test]
fn the_queue_keeps_the_cancel_flag_the_caller_passed() {
    let cancel = 0i32;
    let queue = Queue::new(Vec::new(), &cancel as *const i32);
    assert_eq!(queue.cancel as *const i32, &cancel as *const i32);
    assert!(!cancelled(queue.cancel as *const i32));
}

#[test]
fn a_published_child_keeps_the_reader_on_the_hook() {
    let root = format!("C:{SEPARATOR}Root");
    let queue = Queue::new(vec![(root.clone(), 0)], std::ptr::null());
    let (dir, depth) = queue.take().expect("root is pending");
    assert_eq!((dir.as_str(), depth), (root.as_str(), 0));

    queue.publish(vec![(join(&root, "sub"), depth + 1)]);
    // The pending list is empty again but the child is the reader's next job.
    let (child, child_depth) = queue.take().expect("published child is pending");
    assert_eq!((child, child_depth), (join(&root, "sub"), 1));

    queue.publish(Vec::new());
    assert!(queue.take().is_none());
}

#[test]
fn abort_ends_every_reader_even_with_directories_still_pending() {
    let queue = Queue::new(
        vec![
            (format!("C:{SEPARATOR}Root"), 0),
            (format!("C:{SEPARATOR}Other"), 0),
        ],
        std::ptr::null(),
    );
    queue.abort();
    assert!(queue.take().is_none());
    assert!(queue.take().is_none());
}

#[test]
fn the_depth_limit_stops_before_any_directory_read() {
    let mut usage = Usage::default();
    let mut children = Vec::new();
    let missing = format!("C:{SEPARATOR}this-path-does-not-exist");
    expand_one(&missing, MAX_DEPTH, &mut usage, &mut children);
    assert_eq!(usage.depth_limited, 1);
    assert_eq!(usage.errors, 0);
    assert_eq!(usage.files, 0);
    assert!(children.is_empty());
}

#[test]
fn an_unreadable_directory_is_one_error_and_nothing_else() {
    let tree = Tree::new("unreadable");
    let missing = join(&tree.path(), "removed");
    let mut usage = Usage::default();
    let mut children = Vec::new();
    expand_one(&missing, 0, &mut usage, &mut children);
    assert_eq!(usage.errors, 1);
    assert_eq!(usage.files, 0);
    assert_eq!(usage.dirs, 0);
    assert_eq!(usage.bytes, 0);
    assert!(children.is_empty());
}

#[test]
fn expansion_counts_files_and_hands_back_children_one_level_deeper() {
    let tree = Tree::new("expand");
    tree.file("top.bin", 2);
    tree.dir("inner");
    let mut usage = Usage::default();
    let mut children = Vec::new();
    expand_one(&tree.path(), 0, &mut usage, &mut children);
    // `.` and `..` are records of the enumeration, not entries of the tree.
    assert_eq!(usage.files, 1);
    assert_eq!(usage.bytes, 2);
    assert_eq!(usage.dirs, 1);
    assert_eq!(usage.errors, 0);
    assert_eq!(children, vec![(join(&tree.path(), "inner"), 1)]);
}

#[test]
fn an_empty_root_reports_no_entries() {
    let tree = Tree::new("empty");
    let usage = walk(&tree.path(), std::ptr::null()).expect("root exists");
    assert_eq!(usage.files, 0);
    assert_eq!(usage.bytes, 0);
    assert_eq!(usage.dirs, 0);
    assert_eq!(usage.errors, 0);
    assert_eq!(usage.depth_limited, 0);
}

#[test]
fn a_small_tree_is_summed_in_one_pass() {
    let tree = Tree::new("small");
    tree.file("a.txt", 10);
    tree.file("b.bin", 4096);
    tree.dir("sub");
    tree.file("sub/c.log", 7);
    let usage = walk(&tree.path(), std::ptr::null()).expect("root exists");
    assert_eq!(usage.files, 3);
    assert_eq!(usage.bytes, 10 + 4096 + 7);
    assert_eq!(usage.dirs, 1);
    assert_eq!(usage.reparse, 0);
    assert_eq!(usage.errors, 0);
    assert_eq!(usage.depth_limited, 0);
}

#[test]
fn a_wide_tree_is_summed_across_readers_without_double_counting() {
    let tree = Tree::new("wide");
    let branches = WALK_WORKERS as u64 + 2;
    for index in 0..branches {
        let dir = format!("d{index}");
        tree.file(&format!("{dir}/first.bin"), 10);
        tree.file(&format!("{dir}/nested/second.bin"), 20);
    }
    let usage = walk(&tree.path(), std::ptr::null()).expect("root exists");
    assert_eq!(usage.files, branches * 2);
    assert_eq!(usage.bytes, branches * 30);
    assert_eq!(usage.dirs, branches * 2);
    assert_eq!(usage.errors, 0);
    assert_eq!(usage.depth_limited, 0);
}

#[test]
fn a_file_root_is_counted_without_being_enumerated() {
    let tree = Tree::new("file-root");
    let path = tree.file("one.bin", 32);
    let usage = walk(&path, std::ptr::null()).expect("file exists");
    // The root is its own record only: one file, and no length is read for it.
    assert_eq!(usage.files, 1);
    assert_eq!(usage.bytes, 0);
    assert_eq!(usage.dirs, 0);
}

#[test]
fn a_missing_root_reports_nothing_so_the_caller_keeps_its_own_answer() {
    let tree = Tree::new("missing-root");
    assert!(walk(&join(&tree.path(), "removed"), std::ptr::null()).is_none());
    assert!(walk("", std::ptr::null()).is_none());
}

#[test]
fn a_cancelled_walk_reports_nothing() {
    let tree = Tree::new("cancel");
    tree.file("a.bin", 1);
    let cancel = 1i32;
    assert!(walk(&tree.path(), &cancel as *const i32).is_none());
}
