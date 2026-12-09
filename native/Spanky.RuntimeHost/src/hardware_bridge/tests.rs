use super::*;

fn temp_directory(name: &str) -> PathBuf {
    let directory = std::env::temp_dir()
        .join("spanky-hardware-bridge-tests")
        .join(name);
    let _ = fs::remove_dir_all(&directory);
    fs::create_dir_all(&directory).expect("temp directory");
    directory
}

fn sample(celsius: f64) -> CpuTelemetrySample {
    CpuTelemetrySample {
        celsius: Some(celsius),
        temperature_sensor: "PawnIO".to_string(),
        cpu_name: "Test CPU".to_string(),
        load_percent: Some(12.5),
        effective_clock_mhz: Some(4200.0),
        package_power_w: Some(65.0),
        motherboard_temp_c: Some(40.0),
        motherboard_sensor: Some("Nuvoton".to_string()),
    }
}

fn bridge_snapshot(celsius: f64) -> HardwareTelemetryBridgeSnapshot {
    HardwareTelemetryBridgeSnapshot::build(&sample(celsius), "17.155.0", true, 4242)
}

fn writer_for(directory: &Path) -> SnapshotWriter {
    SnapshotWriter {
        folder: directory.to_path_buf(),
        temp_path: directory.join("hardware-telemetry-bridge.json.tmp"),
        final_path: directory.join("hardware-telemetry-bridge.json"),
        ready: false,
    }
}

fn published_snapshot(directory: &Path) -> HardwareTelemetryBridgeSnapshot {
    let bytes = fs::read(directory.join("hardware-telemetry-bridge.json")).expect("read published");
    serde_json::from_slice(&bytes).expect("parse published")
}

#[test]
fn snapshot_build_drops_non_finite_measurements() {
    // build() propouští do JSON jen konečná čísla; NaN/Infinity by managed
    // čtečku shodily na nevalidní hodnoty.
    let mut sample = sample(56.4);
    sample.load_percent = Some(f64::NAN);
    sample.effective_clock_mhz = Some(f64::INFINITY);
    sample.package_power_w = Some(f64::NEG_INFINITY);
    sample.motherboard_temp_c = None;

    let bridge = HardwareTelemetryBridgeSnapshot::build(&sample, "17.155.0", true, 9);
    assert_eq!(bridge.cpu_temp_c, Some(56.4));
    assert_eq!(bridge.cpu_load_percent, None);
    assert_eq!(bridge.effective_clock_mhz, None);
    assert_eq!(bridge.package_power_w, None);
    assert_eq!(bridge.motherboard_temp_c, None);
    assert_eq!(bridge.schema_version, Some(CURRENT_SCHEMA_VERSION));
    assert_eq!(bridge.process_id, 9);
    assert!(bridge.elevated);
}

#[test]
fn snapshot_round_trips_to_the_sensor_sample() {
    assert_eq!(bridge_snapshot(56.4).to_sample(), sample(56.4));
}

#[test]
fn snapshot_uses_the_managed_json_spellings() {
    // f0e4aaa: System.Text.Json porovnává klíče case-sensitive, takže se
    // jednotka píše `EffectiveClockMHz`, ne PascalCase `…Mhz`.
    let value = serde_json::to_value(bridge_snapshot(56.4)).expect("serialize");
    for key in [
        "UpdatedUtc",
        "ProcessId",
        "Version",
        "Elevated",
        "CpuTempC",
        "CpuSensor",
        "CpuName",
        "CpuLoadPercent",
        "EffectiveClockMHz",
        "PackagePowerW",
        "SchemaVersion",
        "MotherboardTempC",
        "MotherboardSensor",
    ] {
        assert!(value.get(key).is_some(), "chybí klíč {key}: {value}");
    }
    assert!(value.get("EffectiveClockMhz").is_none(), "{value}");

    // Snapshot ze staršího hostitele bez schématu a desky se načte s None.
    let mut legacy = value.clone();
    for key in ["SchemaVersion", "MotherboardTempC", "MotherboardSensor"] {
        legacy.as_object_mut().expect("object").remove(key);
    }
    let parsed: HardwareTelemetryBridgeSnapshot =
        serde_json::from_value(legacy).expect("legacy snapshot");
    assert_eq!(parsed.schema_version, None);
    assert_eq!(parsed.motherboard_temp_c, None);
    assert_eq!(parsed.effective_clock_mhz, Some(4200.0));
}

#[test]
fn transient_rename_denials_stay_retryable_through_the_hresult_form() {
    // 3. 12.: MoveFileExW vrací HRESULT_FROM_WIN32, takže porovnání holých 5/32/33
    // backoff nespustilo a každé přechodné odepření stálo celý 2s tick.
    for code in [
        ERROR_ACCESS_DENIED,
        ERROR_SHARING_VIOLATION,
        ERROR_LOCK_VIOLATION,
    ] {
        assert!(
            is_retryable_move_error(&io::Error::from_raw_os_error(code)),
            "0x{code:08X}"
        );
        let hresult = (0x8007_0000_u32 | code as u32) as i32;
        let error = io::Error::from_raw_os_error(hresult);
        assert_eq!(win32_error_code(&error), Some(code));
        assert!(is_retryable_move_error(&error), "0x{:08X}", hresult as u32);
    }

    // Chybějící soubor ani cizí COM status backoff nespustí.
    assert!(!is_retryable_move_error(&io::Error::from_raw_os_error(
        0x8007_0002_u32 as i32
    )));
    assert!(!is_retryable_move_error(&io::Error::from_raw_os_error(
        0x8000_4005_u32 as i32
    )));
}

#[test]
fn atomic_move_replaces_the_published_snapshot_in_place() {
    let directory = temp_directory("move-overwrite");
    let temp = directory.join("hardware-telemetry-bridge.json.tmp");
    let target = directory.join("hardware-telemetry-bridge.json");
    fs::write(&temp, b"new").expect("temp");
    fs::write(&target, b"old").expect("target");

    move_overwrite(&temp, &target).expect("replace existing");
    assert_eq!(fs::read(&target).expect("read target"), b"new");
    assert!(!temp.exists());

    // Neúspěch nese holý Win32 kód (2), ne HRESULT: podle něj se rozhoduje
    // backoff i `kind()` v logu.
    let error = move_overwrite(&directory.join("absent.tmp"), &target).expect_err("missing temp");
    assert_eq!(error.raw_os_error(), Some(2));
    assert_ne!(error.kind(), io::ErrorKind::PermissionDenied);
    let _ = fs::remove_dir_all(&directory);
}

#[test]
fn writer_publishes_atomically_and_survives_a_deleted_folder() {
    let directory = temp_directory("writer");
    let mut writer = writer_for(&directory);

    writer.write(&bridge_snapshot(56.4)).expect("first publish");
    assert!(!directory
        .join("hardware-telemetry-bridge.json.tmp")
        .exists());
    assert_eq!(published_snapshot(&directory).cpu_temp_c, Some(56.4));

    writer.write(&bridge_snapshot(61.2)).expect("replace");
    assert_eq!(published_snapshot(&directory).cpu_temp_c, Some(61.2));
    assert!(!directory
        .join("hardware-telemetry-bridge.json.tmp")
        .exists());

    // Složka zmizela mezi ticky: writer musí adresář znovu založit.
    fs::remove_dir_all(&directory).expect("drop folder");
    writer
        .write(&bridge_snapshot(58.0))
        .expect("recreate folder");
    assert_eq!(published_snapshot(&directory).cpu_temp_c, Some(58.0));
    let _ = fs::remove_dir_all(&directory);
}

#[test]
fn reader_serves_the_os_stamped_write_time_and_reloads_changes() {
    // 28. 11.: čerstvost se počítá z OS-stampované mtime, ne z UpdatedUtc.
    let directory = temp_directory("reader");
    let path = directory.join("hardware-telemetry-bridge.json");
    let reader = HardwareTelemetrySnapshotReader::new(path.clone());
    assert!(reader.read().expect("missing snapshot").is_none());
    assert_eq!(reader.last_write_utc(), None);

    // Chybějící soubor drží 200ms cache okno, než se metadata čtou znovu.
    thread::sleep(METADATA_REFRESH + Duration::from_millis(40));
    let mut writer = writer_for(&directory);
    writer.write(&bridge_snapshot(56.4)).expect("publish");
    let stamped = fs::metadata(&path)
        .expect("metadata")
        .modified()
        .expect("modified");
    let expected = DotNetDateTime::from_system_time(stamped).expect("ticks");
    assert_eq!(
        reader.read().expect("read").expect("snapshot").cpu_temp_c,
        Some(56.4)
    );
    assert_eq!(reader.last_write_utc(), Some(expected));

    // Druhá publikace mění délku JSON i mtime: cache nesmí držet starý vzorek.
    // Mezi zápisy je mezera, protože OS razítkuje čas po tikách hodin.
    let published = reader.last_write_utc();
    thread::sleep(Duration::from_millis(50));
    let mut changed = sample(61.2);
    changed.motherboard_sensor = Some("Nuvoton NCT6798D".to_string());
    writer
        .write(&HardwareTelemetryBridgeSnapshot::build(
            &changed, "17.155.0", true, 4242,
        ))
        .expect("replace");
    thread::sleep(METADATA_REFRESH + Duration::from_millis(40));
    let reloaded = reader.read().expect("reload").expect("snapshot");
    assert_eq!(reloaded.cpu_temp_c, Some(61.2));
    assert_eq!(
        reloaded.motherboard_sensor.as_deref(),
        Some("Nuvoton NCT6798D")
    );
    assert!(reader.last_write_utc() > published);

    // Poškozený JSON je InvalidData a cache se zahodí, aby další pokus četl znovu.
    fs::write(&path, b"{").expect("corrupt");
    thread::sleep(METADATA_REFRESH + Duration::from_millis(40));
    let error = reader.read().expect_err("corrupt snapshot");
    assert_eq!(error.kind(), io::ErrorKind::InvalidData);

    fs::remove_file(&path).expect("remove");
    thread::sleep(METADATA_REFRESH + Duration::from_millis(40));
    assert!(reader.read().expect("deleted snapshot").is_none());
    assert_eq!(reader.last_write_utc(), None);
    let _ = fs::remove_dir_all(&directory);
}

#[test]
fn full_path_nul_terminates_and_returns_the_clean_absolute_path() {
    // 28. 11.: vstup bez NUL nechal GetFullPathNameW číst za buffer, stamp
    // končil garbage a bridge se ukončil hned v první iteraci.
    let source = Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("src")
        .join("hardware_bridge.rs");
    let full = full_path(&source).expect("full path");
    assert_eq!(full.display().to_string(), source.display().to_string());
    assert!(full.display().to_string().ends_with("hardware_bridge.rs"));
    assert_eq!(full_path(&full), Some(full));
}

#[test]
fn registration_value_carries_the_version_and_full_host_path() {
    let host = Path::new(env!("CARGO_MANIFEST_DIR")).join("SpankyhoOptimizer.RuntimeHost.exe");
    let value = registration_value(&host).expect("registration value");
    let (version, path) = value.split_once('|').expect("version|path");
    assert_eq!(version, current_version());
    assert_eq!(Some(PathBuf::from(path)), full_path(&host));
    assert_eq!(registration_value(Path::new("")), None);

    // CompareStringOrdinal porovnává bez ohledu na velikost písmen, ale délka
    // i obsah musí sedět, jinak bridge ukončí smyčku.
    assert!(registration_matches(&value.to_uppercase(), &value));
    assert!(!registration_matches(&format!("{value}x"), &value));
}

#[test]
fn compatibility_prefers_the_schema_and_falls_back_to_the_version_window() {
    let current = current_version();
    let mut bridge = bridge_snapshot(56.4);
    assert!(is_snapshot_compatible(&bridge, &current));

    bridge.schema_version = Some(CURRENT_SCHEMA_VERSION + 1);
    assert!(!is_snapshot_compatible(&bridge, &current));

    // Bez známého schématu rozhoduje okno: >= 15.4.594, stejný major/minor,
    // bridge <= app a nejvýš dva buildy zpět.
    bridge.schema_version = None;
    let app = Version::parse("17.200.10").expect("app version");
    let window = "17.200.10";
    for (build, expected) in [
        (app.build(), true),
        (app.build() - 2, true),
        (app.build() - 3, false),
        (app.build() + 1, false),
    ] {
        bridge.version = format!("{}.{}.{}", app.major(), app.minor(), build);
        assert_eq!(
            is_snapshot_compatible(&bridge, window),
            expected,
            "build {build}"
        );
    }
    bridge.version = format!("{}.{}.{}", app.major() + 1, app.minor(), app.build());
    assert!(!is_snapshot_compatible(&bridge, window));
    bridge.version = format!("{}.{}.{}", app.major(), app.minor() + 1, app.build());
    assert!(!is_snapshot_compatible(&bridge, window));
    bridge.version = format!("{}.{}.{}", app.major(), app.minor(), app.build());
    assert!(is_snapshot_compatible(&bridge, window));

    // Schéma 0 i nečitelná verze patří do okna, ne do bezpodmínečné shody.
    bridge.schema_version = Some(0);
    bridge.version = "15.4.594".to_string();
    assert!(!is_snapshot_compatible(&bridge, &current));
    bridge.version = "not-a-version".to_string();
    assert!(!is_snapshot_compatible(&bridge, &current));

    // Aktuální snapshot navíc vyžaduje elevaci a shodu verze bez ohledu na case.
    bridge.schema_version = Some(CURRENT_SCHEMA_VERSION);
    bridge.version = current.to_uppercase();
    assert!(is_current_version_snapshot(&bridge, &current));
    assert!(!is_current_version_snapshot(
        &bridge,
        &format!("{current}.1")
    ));
    bridge.elevated = false;
    assert!(!is_current_version_snapshot(&bridge, &current));
}
