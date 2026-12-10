use super::part1::*;
use super::part2::*;

#[test]
fn resource_name_matches_ascii_case_insensitively() {
    assert!(resource_name("ms-resource:AppName"));
    assert!(resource_name("MS-RESOURCE:DisplayName"));
    assert!(!resource_name("ms-resource"));
    assert!(!resource_name("Spankyho Optimizer"));
    assert!(!resource_name(""));
}

#[test]
fn resolve_explicit_logo_picks_highest_scoring_variant() {
    let dir = std::env::temp_dir().join(format!(
        "spanky_appx_logo_test_{}",
        std::process::id()
    ));
    let assets = dir.join("Assets");
    let _ = std::fs::remove_dir_all(&dir);
    std::fs::create_dir_all(&assets).expect("create temp assets dir");
    let scale100 = assets.join("Logo.scale-100.png");
    let target48 = assets.join("Logo.targetsize-48_altform-unplated.png");
    let contrast = assets.join("Logo.targetsize-48_altform-unplated_contrast-white.png");
    std::fs::write(&scale100, b"a").expect("write scale100");
    std::fs::write(&target48, b"b").expect("write target48");
    std::fs::write(&contrast, b"c").expect("write contrast");

    let resolved = resolve_explicit_logo(&dir.to_string_lossy(), "Assets/Logo.png");
    let _ = std::fs::remove_dir_all(&dir);

    assert_eq!(resolved, Some(target48.to_string_lossy().into_owned()));
}
