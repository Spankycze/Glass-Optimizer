use crate::ai_system_policy::{
    is_journal_conflict, is_passive_observation, is_structural_block_reason,
    normalize_system_image_path, service_start_allows_restore, unsupported_config_error,
    SafeWindowGate, JOURNAL_CONFLICT_CHANGED, JOURNAL_CONFLICT_CREATED,
};
use crate::ai_system_types::{AiSystemRuntimeConfig, AiSystemRuntimeItemState};
use crate::ai_system_win32::split_executable;

use super::observe::passive_observation_reason;
use super::registry::{parse_service_registry, parse_service_status_snapshot};
use super::task_xml::parse_task_xml_tags;
use super::util::invalid;
use crate::ai_system_policy::{
    Baseline, CLOUD_DISABLED, MAX_SAMPLE_SILENCE_SECONDS, SEARCH_DISABLED,
};

fn passive_row() -> AiSystemRuntimeItemState {
    AiSystemRuntimeItemState {
        kind: "service".to_string(),
        id: "wsecesvc".to_string(),
        blocked_reason: "Sledování [Multimédia]: služba neběží; dlouhodobé vzorky".to_string(),
        last_action: "none".to_string(),
        feature_observation_samples: 45,
        ..AiSystemRuntimeItemState::default()
    }
}

// Read-only inventory must not inflate the same health field the managed
// writer already hides; any real ownership or action signal must keep it.
#[test]
fn passive_feature_inventory_is_not_counted_as_a_block() {
    assert!(is_passive_observation(&passive_row()));

    for (name, mutate) in [
        ("no samples", {
            let m: fn(&mut AiSystemRuntimeItemState) = |r| r.feature_observation_samples = 0;
            m
        }),
        ("managed", |r| r.managed = true),
        ("sleeping", |r| r.sleeping = true),
        ("rollback", |r| r.rollbacks = 1),
        ("trial samples", |r| r.verification_samples = 3),
        ("task kind", |r| r.kind = "task".to_string()),
        ("action taken", |r| r.last_action = "stopped".to_string()),
        ("real veto", |r| {
            r.blocked_reason = "ImagePath není přímo v System32".to_string()
        }),
    ] {
        let mut row = passive_row();
        mutate(&mut row);
        assert!(!is_passive_observation(&row), "{name} must stay blocked");
    }
}

// The producer emits `name, ImagePath, Type, Start, Enum\Count,
// Parameters\ServiceDll`; a swapped read silently blocks every candidate.
#[test]
fn service_registry_columns_match_the_native_export() {
    let row = parse_service_registry(
        "DPS",
        b"DPS\tC:\\WINDOWS\\system32\\svchost.exe\t16\t3\t-\tC:\\WINDOWS\\system32\\dps.dll\n",
    )
    .expect("service row must parse");
    assert_eq!(row.service_type, Some(16));
    assert_eq!(row.enum_count, None);
    assert_eq!(
        row.service_dll.as_deref(),
        Some("C:\\WINDOWS\\system32\\dps.dll")
    );

    let row = parse_service_registry(
        "nvlddmkm",
        b"nvlddmkm\tSystem32\\drivers\\nvlddmkm.sys\t1\t2\t3\t-\n",
    )
    .expect("driver row must parse");
    assert_eq!(row.enum_count, Some(3));
    assert_eq!(row.service_dll, None);
}

// A single leading caret is the whole escape scheme, so a caret elsewhere
// in a path is ordinary text and must survive unchanged.
#[test]
fn service_registry_cells_keep_a_literal_caret_and_sigil() {
    let row = parse_service_registry(
        "weird",
        b"weird\t^-leading.sys\t1\t3\t-\tC:\\Windows\\System32^I\\w.dll\n",
    )
    .expect("escaped row must parse");
    assert_eq!(row.image_path.as_deref(), Some("-leading.sys"));
    assert_eq!(
        row.service_dll.as_deref(),
        Some("C:\\Windows\\System32^I\\w.dll")
    );

    let row = parse_service_registry("blank", b"blank\t~\t1\t3\t0\t-\n")
        .expect("empty image path must parse");
    assert_eq!(row.image_path.as_deref(), Some(""));

    let row = parse_service_registry("high", b"high\tC:\\x.sys\t16\t4294967295\t-\t-\n")
        .expect("unsigned Start must parse");
    assert_eq!(row.start, Some(-1));
}

#[test]
fn default_config_does_not_report_false_last_error() {
    let mut config = AiSystemRuntimeConfig {
        cloud_sync_enabled: false,
        ..AiSystemRuntimeConfig::default()
    };
    assert!(
        unsupported_config_error(&config).is_empty(),
        "optional_devices_enabled=true must not fabricate LastError"
    );
    config.disable_windows_search_indexing = true;
    assert_eq!(unsupported_config_error(&config), SEARCH_DISABLED);
    config.cloud_sync_enabled = true;
    assert_eq!(unsupported_config_error(&config), CLOUD_DISABLED);
}

#[test]
fn baseline_marks_long_silence_as_stale() {
    let mut baseline = Baseline::new();
    baseline.add(1.5);
    assert!(!baseline.is_stale());
    baseline.last_sample = std::time::Instant::now()
        .checked_sub(std::time::Duration::from_secs(
            (MAX_SAMPLE_SILENCE_SECONDS + 1) as u64,
        ))
        .expect("instant subtraction within uptime");
    assert!(baseline.is_stale());
}

#[test]
fn service_status_snapshot_parses_lowercased_states() {
    let map = parse_service_status_snapshot(b"Spooler\t4\nWSearch\t1\n")
        .expect("valid snapshot must parse");
    assert_eq!(map.get("spooler"), Some(&4));
    assert_eq!(map.get("wsearch"), Some(&1));
    assert!(parse_service_status_snapshot(b"broken-line\n").is_err());
}

#[test]
fn passive_observation_reason_keeps_passive_prefix() {
    let reason = passive_observation_reason("Kamery", 1, true);
    assert!(reason.starts_with("Sledování [Kamery]: nyní neběží"));
    assert!(reason.contains("6 h bez běhu"));
    let mut row = passive_row();
    row.blocked_reason = reason;
    assert!(is_passive_observation(&row));
}

#[test]
fn split_executable_accepts_unquoted_svchost_and_rejects_ambiguous_spaces() {
    let (exe, args) =
        split_executable(r"C:\WINDOWS\System32\svchost.exe -k LocalServiceNoNetwork -p")
            .expect("unquoted svchost with args must parse");
    assert_eq!(exe, r"C:\WINDOWS\System32\svchost.exe");
    assert_eq!(args.as_deref(), Some("-k LocalServiceNoNetwork -p"));

    assert!(
        split_executable(r"C:\Program Files\Untrusted\app.exe -k x").is_none(),
        "ambiguous unquoted path with space in directory must stay rejected"
    );
}

#[test]
fn safe_window_gate_applies_hysteresis_and_post_game_hold() {
    let mut gate = SafeWindowGate::default();
    let t0 = std::time::Instant::now();

    // First quiet sample allows managed continuation, but requires 2 samples to open discovery.
    let v1 = gate.evaluate_at(true, true, 12.0, false, true, t0);
    assert!(v1.allow_managed_continue);
    assert!(!v1.allow_new_discovery);

    let v2 = gate.evaluate_at(
        true,
        true,
        14.0,
        false,
        true,
        t0 + std::time::Duration::from_secs(15),
    );
    assert!(v2.allow_managed_continue);
    assert!(v2.allow_new_discovery);

    // Hysteresis band (18..=24%): blocks new discovery, keeps running trial alive.
    let v3 = gate.evaluate_at(
        true,
        true,
        21.5,
        false,
        true,
        t0 + std::time::Duration::from_secs(30),
    );
    assert!(v3.allow_managed_continue);
    assert!(!v3.allow_new_discovery);

    // Single spike >24% (<35%) does not immediately flap running trial; second consecutive exits.
    let v4 = gate.evaluate_at(
        true,
        true,
        28.0,
        false,
        true,
        t0 + std::time::Duration::from_secs(45),
    );
    assert!(v4.allow_managed_continue);
    let v5 = gate.evaluate_at(
        true,
        true,
        29.0,
        false,
        true,
        t0 + std::time::Duration::from_secs(60),
    );
    assert!(!v5.allow_managed_continue);
    assert!(!v5.allow_new_discovery);

    // Re-arm quiet window, then verify hard spike (>=35%) exits immediately.
    gate.evaluate_at(
        true,
        true,
        10.0,
        false,
        true,
        t0 + std::time::Duration::from_secs(75),
    );
    let armed = gate.evaluate_at(
        true,
        true,
        10.0,
        false,
        true,
        t0 + std::time::Duration::from_secs(90),
    );
    assert!(armed.allow_new_discovery);
    let hard = gate.evaluate_at(
        true,
        true,
        36.0,
        false,
        true,
        t0 + std::time::Duration::from_secs(105),
    );
    assert!(!hard.allow_managed_continue);

    // Game active immediately blocks; post-game hold blocks new discovery for 45s.
    let game = gate.evaluate_at(
        true,
        true,
        8.0,
        true,
        true,
        t0 + std::time::Duration::from_secs(120),
    );
    assert!(!game.allow_managed_continue);
    assert!(!game.allow_new_discovery);
    gate.evaluate_at(
        true,
        true,
        8.0,
        false,
        true,
        t0 + std::time::Duration::from_secs(125),
    );
    let post_game_hold = gate.evaluate_at(
        true,
        true,
        8.0,
        false,
        true,
        t0 + std::time::Duration::from_secs(140),
    );
    assert!(post_game_hold.allow_managed_continue);
    assert!(!post_game_hold.allow_new_discovery);
    let post_game_clear = gate.evaluate_at(
        true,
        true,
        8.0,
        false,
        true,
        t0 + std::time::Duration::from_secs(175),
    );
    assert!(post_game_clear.allow_new_discovery);
}

#[test]
fn block_reason_distinguishes_structural_from_transient() {
    assert!(is_structural_block_reason("task není registrovaný"));
    assert!(is_structural_block_reason("task není povolený"));
    assert!(is_structural_block_reason(
        "služba není v Automatic/Demand stavu"
    ));
    assert!(is_structural_block_reason("Native snapshot nemá verdikt"));
    assert!(is_structural_block_reason(
        "ImagePath není přímo v System32"
    ));
    assert!(is_structural_block_reason(
        "služba má aktivní nebo neznámé dependenty"
    ));
    assert!(!is_structural_block_reason(
        "služba není běžící a nemá měřitelný kandidátský benefit"
    ));
    assert!(!is_structural_block_reason("task právě běží"));
}

#[test]
fn journal_conflict_detection_matches_only_revision_conflicts() {
    assert!(is_journal_conflict(&invalid(JOURNAL_CONFLICT_CHANGED)));
    assert!(is_journal_conflict(&invalid(JOURNAL_CONFLICT_CREATED)));
    assert!(!is_journal_conflict(&std::io::Error::new(
        std::io::ErrorKind::PermissionDenied,
        JOURNAL_CONFLICT_CHANGED,
    )));
    assert!(!is_journal_conflict(&invalid("jiná chyba zápisu")));
}

#[test]
fn normalize_system_image_path_expands_systemroot_and_relative_system32() {
    let win = std::path::Path::new(r"C:\Windows");
    assert_eq!(
        normalize_system_image_path(r"\SystemRoot\System32\drivers\flpydisk.sys", win),
        r"C:\Windows\System32\drivers\flpydisk.sys"
    );
    assert_eq!(
        normalize_system_image_path(r"system32\DRIVERS\serial.sys", win),
        r"C:\Windows\System32\DRIVERS\serial.sys"
    );
    assert_eq!(
        normalize_system_image_path(r"C:\Windows\System32\svchost.exe", win),
        r"C:\Windows\System32\svchost.exe"
    );
}

#[test]
fn service_restore_allows_interrupted_stop_with_original_start_but_rejects_external_disable() {
    // Přerušený ServiceStop u AUTO_START (2) služby: Start zůstal 2, služba je STOPPED.
    assert!(service_start_allows_restore(2, 2, 3));
    // Normální kandidátní stav (DEMAND_START = 3).
    assert!(service_start_allows_restore(3, 2, 3));
    // Cizí změna na DISABLED (4) zůstává striktně odmítnuta.
    assert!(!service_start_allows_restore(4, 2, 3));
}

const TASK_XML: &str = "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n  <Triggers>\n    <TimeTrigger>\n      <StartBoundary>2024-01-01T00:00:00</StartBoundary>\n    </TimeTrigger>\n  </Triggers>\n</Task>";

#[test]
fn task_xml_scan_records_names_parents_and_offsets() {
    let tags = parse_task_xml_tags(TASK_XML).expect("the definition is well formed");
    let names: Vec<&str> = tags.iter().map(|tag| tag.name.as_str()).collect();
    assert_eq!(names, ["Task", "Triggers", "TimeTrigger", "StartBoundary"]);
    assert_eq!(tags[0].parent, None);
    assert_eq!(tags[1].parent, Some(0));
    assert_eq!(tags[3].parent, Some(2));
    assert_eq!(
        &TASK_XML[tags[3].content_start..tags[3].close_start],
        "2024-01-01T00:00:00"
    );
}

#[test]
fn task_xml_scan_strips_the_namespace_prefix_and_marks_self_closing_tags() {
    let xml = "<p:Task><p:Triggers/><p:Settings a=\"&gt;\" b='x'></p:Settings></p:Task>";
    let tags = parse_task_xml_tags(xml).expect("prefixed tags are accepted");
    assert_eq!(tags[0].name, "Task");
    assert_eq!(tags[1].name, "Triggers");
    // A self-closing tag closes where its content starts.
    assert_eq!(tags[1].close_start, tags[1].content_start);
    assert_eq!(tags[2].name, "Settings");
    assert_eq!(tags[2].parent, Some(0));
}

#[test]
fn task_xml_scan_refuses_declarations_and_stray_processing_instructions() {
    assert_eq!(
        parse_task_xml_tags("<!DOCTYPE Task><Task></Task>").unwrap_err(),
        "DTD, komentáře a deklarace nejsou povoleny"
    );
    assert!(parse_task_xml_tags("<Task><?pi?></Task>").is_ok());
    assert_eq!(
        parse_task_xml_tags("<Task></Task><?pi?>").unwrap_err(),
        "XML processing instruction mimo hlavičku"
    );
    assert_eq!(
        parse_task_xml_tags("<?xml version=\"1.0\"").unwrap_err(),
        "neplatná XML deklarace"
    );
}

#[test]
fn task_xml_scan_refuses_malformed_structure() {
    assert_eq!(
        parse_task_xml_tags("<Task>").unwrap_err(),
        "XML není kompletní"
    );
    assert_eq!(
        parse_task_xml_tags("<Task></Task><Task></Task>").unwrap_err(),
        "XML má více root elementů"
    );
    assert_eq!(
        parse_task_xml_tags("<Task></Other>").unwrap_err(),
        "XML tagy nejsou správně vnořené"
    );
    assert_eq!(
        parse_task_xml_tags("</Task>").unwrap_err(),
        "XML tag nemá odpovídající otevření"
    );
    assert_eq!(
        parse_task_xml_tags("<Task").unwrap_err(),
        "nedokončený XML tag"
    );
    assert_eq!(parse_task_xml_tags("< >").unwrap_err(), "neplatný XML tag");
    assert_eq!(
        parse_task_xml_tags("<Task a=<b>></Task>").unwrap_err(),
        "neplatný znak v XML atributu"
    );
    assert_eq!(
        parse_task_xml_tags("<Task></Task >").unwrap_err(),
        "neplatný uzavírací XML tag"
    );
    assert_eq!(parse_task_xml_tags("").unwrap_err(), "XML není kompletní");
}
