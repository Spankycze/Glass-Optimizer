use super::super::query::*;
use super::units;

#[test]
fn candidate_groups_are_fixed_by_identifier() {
    assert_eq!(candidate_group(&units("perf.synthetic")), 0);
    assert_eq!(candidate_group(&units("sys.inventory")), 1);
    assert_eq!(candidate_group(&units("sys.ait")), 1);
    assert_eq!(candidate_group(&units("ui.thumbcache")), 2);
    assert_eq!(candidate_group(&units("privacy.websearch")), 3);
    assert_eq!(candidate_group(&units("privacy.tips2")), 4);
    assert_eq!(candidate_group(&units("unknown.id")), -1);
    // The match is case-sensitive.
    assert_eq!(candidate_group(&units("PERF.SYNTHETIC")), -1);
}

#[test]
fn observed_processes_are_the_shell_ones() {
    assert!(observed(&units("explorer")));
    assert!(observed(&units("DWM")));
    assert!(observed(&units("WidgetService")));
    // Compatibility telemetry is matched as a substring.
    assert!(observed(&units("CompatTelRunner.exe")));
    assert!(!observed(&units("notepad")));
}

#[test]
fn the_candidate_query_refuses_the_removed_operation() {
    let group = units("sys.inventory");
    let components = units("C:\\Windows\\CompatTelRunner.exe");
    let unknown = units("unknown.id");

    // SAFETY: every pointer covers the units its length announces.
    unsafe {
        // Operation 2 was removed; it must stay a refusal, not a silent zero.
        assert_eq!(
            spanky_ai_candidate_query(2, group.as_ptr(), group.len() as u32, std::ptr::null(), 0),
            -1
        );
        assert_eq!(
            spanky_ai_candidate_query(4, group.as_ptr(), group.len() as u32, std::ptr::null(), 0),
            -1
        );

        // Operation 0: is this a known identifier?
        assert_eq!(
            spanky_ai_candidate_query(0, group.as_ptr(), group.len() as u32, std::ptr::null(), 0),
            1
        );
        assert_eq!(
            spanky_ai_candidate_query(
                0,
                unknown.as_ptr(),
                unknown.len() as u32,
                std::ptr::null(),
                0
            ),
            0
        );

        // Operation 1: the case-sensitive whitelist wins before the group rules.
        let gamedvr = units("sys.gamedvr");
        // Operation 1 always reads the component list, so it must be readable
        // even when the whitelist decides the answer.
        assert_eq!(
            spanky_ai_candidate_query(
                1,
                gamedvr.as_ptr(),
                gamedvr.len() as u32,
                components.as_ptr(),
                0
            ),
            1
        );
        assert_eq!(
            spanky_ai_candidate_query(
                1,
                group.as_ptr(),
                group.len() as u32,
                components.as_ptr(),
                components.len() as u32
            ),
            0
        );

        // Operation 3: a shell process was observed.
        let explorer = units("explorer");
        assert_eq!(
            spanky_ai_candidate_query(
                3,
                explorer.as_ptr(),
                explorer.len() as u32,
                std::ptr::null(),
                0
            ),
            1
        );
    }
}
