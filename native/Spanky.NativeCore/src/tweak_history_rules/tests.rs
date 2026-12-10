use super::*;

fn to_utf16z(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

#[test]
fn repr_c_struct_sizes_match_abi() {
    assert_eq!(std::mem::size_of::<TweakBatchSortKey>(), 16);
    assert_eq!(std::mem::size_of::<TweakBatchRestoreSummary>(), 16);
    assert_eq!(std::mem::size_of::<OverviewCacheProbe>(), 48);
}

#[test]
fn clamp_limit_and_retention_cap() {
    assert_eq!(spanky_tweak_history_clamp_limit(-5), 1);
    assert_eq!(spanky_tweak_history_clamp_limit(0), 1);
    assert_eq!(spanky_tweak_history_clamp_limit(4), 4);
    assert_eq!(spanky_tweak_history_clamp_limit(120), 120);

    assert_eq!(spanky_tweak_history_retention_keep_count(0, 120), 0);
    assert_eq!(spanky_tweak_history_retention_keep_count(-3, 120), 0);
    assert_eq!(spanky_tweak_history_retention_keep_count(50, 120), 50);
    assert_eq!(spanky_tweak_history_retention_keep_count(120, 120), 120);
    assert_eq!(spanky_tweak_history_retention_keep_count(121, 120), 120);
    assert_eq!(spanky_tweak_history_retention_keep_count(200, 0), 120);
    assert_eq!(spanky_tweak_history_retention_keep_count(200, 40), 40);
}

#[test]
fn synthetic_item_classification() {
    let smoke = to_utf16z("SMOKE");
    let system = to_utf16z("system");
    let smoke_id = to_utf16z("Smoke.Test.1");
    let real_id = to_utf16z("sys.rdp");
    let short_id = to_utf16z("smoke");
    let unicode_sec = to_utf16z("smoké");

    unsafe {
        assert_eq!(
            spanky_tweak_history_is_synthetic_item(smoke.as_ptr(), real_id.as_ptr()),
            1
        );
        assert_eq!(
            spanky_tweak_history_is_synthetic_item(system.as_ptr(), smoke_id.as_ptr()),
            1
        );
        assert_eq!(
            spanky_tweak_history_is_synthetic_item(system.as_ptr(), real_id.as_ptr()),
            0
        );
        assert_eq!(
            spanky_tweak_history_is_synthetic_item(system.as_ptr(), short_id.as_ptr()),
            0
        );
        assert_eq!(
            spanky_tweak_history_is_synthetic_item(unicode_sec.as_ptr(), real_id.as_ptr()),
            -1
        );
        assert_eq!(
            spanky_tweak_history_is_synthetic_item(std::ptr::null(), real_id.as_ptr()),
            -1
        );
    }
}

#[test]
fn effective_state_projection() {
    // Not restored -> Applied
    assert_eq!(spanky_tweak_history_effective_state(0, 0, 1, 0), 0);
    assert_eq!(spanky_tweak_history_effective_state(0, 0, 0, 1), 1);
    // Item restored -> Previous
    assert_eq!(spanky_tweak_history_effective_state(0, 1, 1, 0), 1);
    assert_eq!(spanky_tweak_history_effective_state(0, 1, 0, 1), 0);
    // Batch restored -> Previous
    assert_eq!(spanky_tweak_history_effective_state(1, 0, 1, 0), 1);
    assert_eq!(spanky_tweak_history_effective_state(1, 1, 0, 1), 0);
}

#[test]
fn restore_summary_partial_complete_failed_and_empty() {
    let mut summary = TweakBatchRestoreSummary {
        item_count: 0,
        restored_count: 0,
        failed_count: 0,
        completely_restored: 0,
        _reserved: [0; 3],
    };
    unsafe {
        // Partial
        let partial = [1u8, 0u8, 1u8];
        assert_eq!(
            spanky_tweak_history_summarize_restore(
                partial.as_ptr(),
                partial.len(),
                &mut summary
            ),
            1
        );
        assert_eq!(summary.item_count, 3);
        assert_eq!(summary.restored_count, 2);
        assert_eq!(summary.failed_count, 1);
        assert_eq!(summary.completely_restored, 0);

        // Complete
        let complete = [1u8, 1u8, 1u8];
        assert_eq!(
            spanky_tweak_history_summarize_restore(
                complete.as_ptr(),
                complete.len(),
                &mut summary
            ),
            1
        );
        assert_eq!(summary.completely_restored, 1);
        assert_eq!(summary.restored_count, 3);
        assert_eq!(summary.failed_count, 0);

        // Empty
        assert_eq!(
            spanky_tweak_history_summarize_restore(std::ptr::null(), 0, &mut summary),
            1
        );
        assert_eq!(summary.completely_restored, 1);
        assert_eq!(summary.item_count, 0);

        // Invalid pointers
        assert_eq!(
            spanky_tweak_history_summarize_restore(partial.as_ptr(), 3, std::ptr::null_mut()),
            -1
        );
        assert_eq!(
            spanky_tweak_history_summarize_restore(std::ptr::null(), 3, &mut summary),
            -1
        );
    }
}

#[test]
fn order_batches_desc_is_stable_and_caps_before_sorting() {
    let keys = [
        TweakBatchSortKey {
            original_index: 0,
            _reserved: 0,
            utc_ticks: 100,
        },
        TweakBatchSortKey {
            original_index: 1,
            _reserved: 0,
            utc_ticks: 300,
        },
        TweakBatchSortKey {
            original_index: 2,
            _reserved: 0,
            utc_ticks: 300,
        },
        TweakBatchSortKey {
            original_index: 3,
            _reserved: 0,
            utc_ticks: 999,
        },
    ];
    let mut out = [0i32; 4];
    unsafe {
        // Cap to 3 BEFORE sorting: index 3 (ticks=999) is excluded, matching all.Take(3).OrderByDescending(...)
        let n = spanky_tweak_history_order_batches_desc(
            keys.as_ptr(),
            keys.len(),
            3,
            out.as_mut_ptr(),
            out.len(),
        );
        assert_eq!(n, 3);
        assert_eq!(&out[..3], &[1, 2, 0]);

        // All 4
        let n4 = spanky_tweak_history_order_batches_desc(
            keys.as_ptr(),
            keys.len(),
            120,
            out.as_mut_ptr(),
            out.len(),
        );
        assert_eq!(n4, 4);
        assert_eq!(&out[..4], &[3, 1, 2, 0]);

        // Insufficient output capacity
        assert_eq!(
            spanky_tweak_history_order_batches_desc(
                keys.as_ptr(),
                keys.len(),
                4,
                out.as_mut_ptr(),
                2,
            ),
            -1
        );
    }
}

#[test]
fn overview_cache_reuse_rules() {
    let base = OverviewCacheProbe {
        observed_write_utc_ticks: 42,
        cached_overview_write_utc_ticks: 42,
        cached_list_write_utc_ticks: 42,
        requested_max_recent: 4,
        cached_max_recent: 4,
        requested_max_batches: 120,
        cached_max_batches: 120,
        has_overview_cache: 1,
        has_list_cache: 1,
        _reserved: [0; 6],
    };
    unsafe {
        assert_eq!(spanky_tweak_history_can_reuse_overview_cache(&base), 1);
        assert_eq!(
            spanky_tweak_history_can_reuse_overview_cache(&OverviewCacheProbe {
                requested_max_recent: 5,
                ..base
            }),
            0
        );
        assert_eq!(
            spanky_tweak_history_can_reuse_overview_cache(&OverviewCacheProbe {
                observed_write_utc_ticks: 43,
                ..base
            }),
            0
        );
        assert_eq!(
            spanky_tweak_history_can_reuse_overview_cache(&OverviewCacheProbe {
                has_overview_cache: 0,
                ..base
            }),
            0
        );
        assert_eq!(
            spanky_tweak_history_can_reuse_overview_cache(std::ptr::null()),
            -1
        );
    }
}
