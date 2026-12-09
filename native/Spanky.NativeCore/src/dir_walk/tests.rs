use super::*;

/// A private directory under the system temp root, removed when the test ends.
struct TempTree {
    root: std::path::PathBuf,
}

impl TempTree {
    fn new(label: &str) -> Self {
        let unique = std::process::id();
        let root = std::env::temp_dir().join(format!("spanky-dir-walk-{label}-{unique}"));
        let _ = std::fs::remove_dir_all(&root);
        std::fs::create_dir_all(&root).expect("dočasný adresář");
        Self { root }
    }

    fn file(&self, relative: &str, bytes: &[u8]) -> std::path::PathBuf {
        let path = self.root.join(relative);
        if let Some(parent) = path.parent() {
            std::fs::create_dir_all(parent).expect("rodičovský adresář");
        }
        std::fs::write(&path, bytes).expect("soubor");
        path
    }

    fn dir(&self, relative: &str) -> std::path::PathBuf {
        let path = self.root.join(relative);
        std::fs::create_dir_all(&path).expect("adresář");
        path
    }

    fn text(&self) -> String {
        self.root.to_string_lossy().into_owned()
    }
}

impl Drop for TempTree {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.root);
    }
}

#[test]
fn every_file_and_directory_is_counted_once() {
    let tree = TempTree::new("depth");
    tree.file("a.txt", b"12345");
    tree.file("sub/b.bin", b"123");
    tree.dir("sub/deep");

    let usage = walk(&tree.text(), std::ptr::null()).expect("procházka");
    assert_eq!(usage.files, 2);
    assert_eq!(usage.bytes, 8);
    assert_eq!(usage.dirs, 2);
    assert_eq!(usage.reparse, 0);
    assert_eq!(usage.errors, 0);
    assert_eq!(usage.depth_limited, 0);
}

#[test]
fn a_file_root_counts_as_one_file_and_a_missing_root_has_no_answer() {
    let tree = TempTree::new("root");
    let file = tree.file("only.txt", b"abc");
    let usage = walk(&file.to_string_lossy(), std::ptr::null()).expect("soubor");
    assert_eq!(usage.files, 1);
    // The length of a file root is the caller's own stat, not this walk's.
    assert_eq!(usage.bytes, 0);

    let missing = tree.root.join("never-created");
    assert!(walk(&missing.to_string_lossy(), std::ptr::null()).is_none());
}

#[test]
fn a_cancelled_walk_reports_no_answer_rather_than_a_partial_total() {
    let tree = TempTree::new("cancel");
    tree.file("a.txt", b"12345");
    let flag: i32 = 1;
    assert!(walk(&tree.text(), &flag).is_none());
    // A zero flag is the ordinary walk, and a null pointer never cancels.
    let clear: i32 = 0;
    assert!(walk(&tree.text(), &clear).is_some());
    assert!(walk(&tree.text(), std::ptr::null()).is_some());
}

#[test]
fn one_reader_s_totals_add_up_in_any_order() {
    let mut total = Usage::default();
    let first = Usage {
        files: 3,
        bytes: 1024,
        dirs: 2,
        reparse: 1,
        errors: 0,
        depth_limited: 0,
    };
    let second = Usage {
        files: 1,
        bytes: 7,
        dirs: 1,
        reparse: 0,
        errors: 2,
        depth_limited: 1,
    };
    total.absorb(&first);
    total.absorb(&second);
    assert_eq!(total.files, 4);
    assert_eq!(total.bytes, 1031);
    assert_eq!(total.dirs, 3);
    assert_eq!(total.reparse, 1);
    assert_eq!(total.errors, 2);
    assert_eq!(total.depth_limited, 1);
    // Absorbing an empty answer changes nothing.
    total.absorb(&Usage::default());
    assert_eq!(total.bytes, 1031);
}

#[test]
fn the_pattern_carries_the_extended_prefix_exactly_once() {
    assert_eq!(pattern_for(r"C:\Temp"), r"\\?\C:\Temp\*");
    // A path that already carries the prefix is not prefixed twice.
    assert_eq!(pattern_for(r"\\?\C:\Temp"), r"\\?\C:\Temp\*");
    // The wildcard follows the separator as it is, so a trailing separator
    // shows up doubled rather than being trimmed.
    assert_eq!(pattern_for(r"C:\Temp\"), r"\\?\C:\Temp\\*");
}

#[test]
fn a_child_path_never_doubles_the_separator() {
    assert_eq!(join(r"C:\Temp", "sub"), r"C:\Temp\sub");
    assert_eq!(join(r"C:\Temp\", "sub"), r"C:\Temp\sub");
    assert_eq!(join("", "sub"), r"\sub");
}

#[test]
fn a_find_name_is_read_up_to_its_terminator() {
    let mut raw = [0u16; FIND_NAME_UNITS];
    for (index, unit) in "report.txt".encode_utf16().enumerate() {
        raw[index] = unit;
    }
    assert_eq!(entry_name(&raw), "report.txt");
    assert_eq!(entry_units(&raw).len(), "report.txt".encode_utf16().count());

    let mut dotted = [0u16; FIND_NAME_UNITS];
    dotted[0] = u16::from(b'.');
    assert!(is_dot_entry(&dotted));
    dotted[1] = u16::from(b'.');
    assert!(is_dot_entry(&dotted));
    dotted[2] = u16::from(b'.');
    assert!(!is_dot_entry(&dotted), "tři tečky jsou jméno, ne odkaz");

    // A name that fills the whole buffer has no terminator to stop at.
    let full = [u16::from(b'x'); FIND_NAME_UNITS];
    assert_eq!(entry_units(&full).len(), FIND_NAME_UNITS);
    assert!(!is_dot_entry(&full));
}

#[test]
fn a_path_is_encoded_with_one_terminator() {
    let units = encode("C:\\a");
    assert_eq!(units.last(), Some(&0));
    assert_eq!(
        String::from_utf16(&units[..units.len() - 1]).unwrap(),
        "C:\\a"
    );
    let pointer = as_pcwstr(&units);
    assert_eq!(pointer.0, units.as_ptr());
    assert!(!pointer.is_null());
}
