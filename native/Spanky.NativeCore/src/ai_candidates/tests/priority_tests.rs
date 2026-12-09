use super::super::priority::*;
use super::units;

#[test]
fn priority_processes_are_recognised_by_exact_name() {
    for name in [
        "SearchHost",
        "searchapp",
        "SearchUI",
        "StartMenuExperienceHost",
    ] {
        assert!(priority_search_ui(&units(name)), "{name}");
    }
    assert!(!priority_search_ui(&units("SearchHost2")));
    assert!(!priority_search_ui(&units("SearchIndexer")));

    for name in ["SearchIndexer", "searchprotocolhost", "SearchFilterHost"] {
        assert!(priority_indexer(&units(name)), "{name}");
    }
    assert!(!priority_indexer(&units("SearchHost")));
}

#[test]
fn a_priority_path_must_sit_directly_under_its_root() {
    let root = units(r"C:\Program Files");
    let path = units(r"C:\Program Files\app.exe");

    assert!(priority_path_matches(&path, &root, b"app.exe"));
    // The comparison folds case, like the rest of the module.
    assert!(priority_path_matches(
        &units(r"c:\program files\APP.EXE"),
        &root,
        b"app.exe"
    ));
    // A root that already ends in a separator still matches.
    assert!(priority_path_matches(
        &path,
        &units(r"C:\Program Files\"),
        b"app.exe"
    ));
    // Another suffix, or one more directory, is not the same path.
    assert!(!priority_path_matches(&path, &root, b"other.exe"));
    assert!(!priority_path_matches(
        &units(r"C:\Program Files\sub\app.exe"),
        &root,
        b"app.exe"
    ));
    assert!(!priority_path_matches(&path, &[], b"app.exe"));
}
