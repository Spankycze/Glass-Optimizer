use super::AdaptivePowerRuntimeStatus;

#[test]
fn snapshot_keeps_the_managed_unit_spelling() {
    let managed_written = r#"{"UpdatedUtc":"2026-12-02T00:09:05.0865962Z","Mode":"Balanced","ClockMHz":356.0,"OneDriveWorkingSetMiB":12.5,"DropboxWorkingSetMiB":1.5,"SearchIndexerWorkingSetMiB":39.63,"SearchProtocolHostWorkingSetMiB":19.21,"SearchFilterHostWorkingSetMiB":4.25,"QBittorrentWorkingSetMiB":7.75}"#;
    let status: AdaptivePowerRuntimeStatus =
        serde_json::from_str(managed_written).expect("snapshot must load");
    assert_eq!(status.clock_mhz, Some(356.0));
    assert_eq!(status.one_drive_working_set_mib, Some(12.5));
    assert_eq!(status.dropbox_working_set_mib, Some(1.5));
    assert_eq!(status.search_indexer_working_set_mib, Some(39.63));
    assert_eq!(status.search_protocol_host_working_set_mib, Some(19.21));
    assert_eq!(status.search_filter_host_working_set_mib, Some(4.25));
    assert_eq!(status.q_bittorrent_working_set_mib, Some(7.75));
    let text = serde_json::to_string(&status).unwrap();
    for key in [
        "\"ClockMHz\"",
        "\"OneDriveWorkingSetMiB\"",
        "\"DropboxWorkingSetMiB\"",
        "\"SearchIndexerWorkingSetMiB\"",
        "\"SearchProtocolHostWorkingSetMiB\"",
        "\"SearchFilterHostWorkingSetMiB\"",
        "\"QBittorrentWorkingSetMiB\"",
    ] {
        assert!(text.contains(key), "host už nezapisuje {key}: {text}");
    }
}
