//! Coverage for the `paths.rs` paths the recent commits touched: the hardware
//! bridge root the managed reader actually looks in, the host version that
//! `build.rs` embeds and where the staged host lands, the log-name folding and
//! the environment expansion the install-location lookup relies on.

use std::path::{Path, PathBuf};

use super::*;

fn file_name(path: &Path) -> String {
    path.file_name()
        .and_then(|name| name.to_str())
        .unwrap_or_default()
        .to_string()
}

fn parent_name(path: &Path) -> String {
    path.parent().map(file_name).unwrap_or_default()
}

#[test]
fn hardware_bridge_root_is_the_folder_the_managed_reader_reads() {
    // Managed HardwareTelemetryBridgeService hardcodes "SpankyhoOptimizer"
    // without the space while the host executable sits in "Spankyho Optimizer";
    // writing to the spaced name left the tray without fresh telemetry.
    let root = hardware_bridge_root();
    assert_eq!(file_name(&root), "HardwareBridge");
    assert_eq!(parent_name(&root), "SpankyhoOptimizer");

    assert_eq!(
        hardware_bridge_snapshot_path(),
        root.join("hardware-telemetry-bridge.json")
    );
    assert_eq!(
        hardware_bridge_registration_path(),
        root.join("current.registration")
    );
    assert_eq!(
        hardware_bridge_task_xml_path(),
        root.join("hardware-telemetry-bridge-task.xml")
    );
}

#[test]
fn version_comes_from_the_build_script_and_names_the_staged_host() {
    // 6183761 moved the version off Cargo.toml so the host always reports the
    // same version as the installer; the staged folder is keyed on it.
    let version = version();
    assert_eq!(version, env!("SPANKY_HOST_VERSION"));
    assert!(
        version
            .split('.')
            .all(|part| !part.is_empty() && part.bytes().all(|byte| byte.is_ascii_digit())),
        "{version}"
    );

    let staged = staged_runtime_host(version);
    assert_eq!(
        staged,
        local_app_data_root()
            .join("RuntimeHost")
            .join(version)
            .join("SpankyhoOptimizer.RuntimeHost.exe")
    );
    assert_eq!(file_name(&staged), "SpankyhoOptimizer.RuntimeHost.exe");
}

#[test]
fn app_roots_keep_the_documented_folder_names() {
    for root in [
        local_app_data_root(),
        program_data_root(),
        program_files_root(),
        program_files_x86_root(),
    ] {
        assert_eq!(file_name(&root), "SpankyhoOptimizer", "{root:?}");
    }
    assert_eq!(fan_agent_root(), local_app_data_root().join("FanAgent"));
    assert_eq!(
        fan_agent_file("state.json"),
        fan_agent_root().join("state.json")
    );
    assert_eq!(
        fan_profile_path(),
        local_app_data_root().join("fan-profile.json")
    );
    assert_eq!(
        ai_smart_model_path(),
        fan_agent_root().join("ai-smart-model.json")
    );
    assert_eq!(
        adaptive_power_runtime_path(),
        fan_agent_root().join("adaptive-power-runtime.json")
    );
    assert!(windows_directory().is_dir(), "windows directory");
    assert!(system32_directory().is_dir(), "system32 directory");
}

#[test]
fn log_names_are_folded_to_ascii_safe_file_stems() {
    assert_eq!(file_name(&module_log("FanAgent")), "fanagent.log");
    assert_eq!(
        file_name(&module_log("Hardware Bridge")),
        "hardware_bridge.log"
    );
    assert_eq!(file_name(&module_log("Tray-Popup_2")), "tray-popup_2.log");
    assert_eq!(file_name(&module_log(r"a\b/c:d*e")), "a_b_c_d_e.log");
    assert_eq!(parent_name(&module_log("fan")), "SpankyhoOptimizer");
}

#[test]
fn runtime_host_files_are_recognised_by_stem_alone() {
    assert!(is_runtime_host_file(Path::new(
        r"C:\Program Files\Spankyho Optimizer\SpankyhoOptimizer.RuntimeHost.exe"
    )));
    assert!(is_runtime_host_file(Path::new(
        "SPANKYHOOPTIMIZER.RUNTIMEHOST.EXE"
    )));
    assert!(!is_runtime_host_file(Path::new(
        r"C:\Program Files\Spankyho Optimizer\SpankyhoOptimizer.exe"
    )));
    assert!(!is_runtime_host_file(Path::new(
        "SpankyhoOptimizer.RuntimeHost.extra.exe"
    )));
}

#[test]
fn environment_expansion_keeps_unexpandable_text_as_it_is() {
    let expanded = expand_environment(r"%SystemRoot%\System32");
    assert!(!expanded.contains('%'), "{expanded}");
    assert!(expanded.ends_with(r"\System32"), "{expanded}");
    assert_eq!(expand_environment("no variables here"), "no variables here");
    // An unset variable is copied through untouched rather than dropped.
    assert_eq!(
        expand_environment("%SPANKY_PATH_TEST_UNSET%"),
        "%SPANKY_PATH_TEST_UNSET%"
    );
}

#[test]
fn host_and_main_executable_lookups_only_answer_with_real_names() {
    // Both lookups fall back to "nothing" instead of a half-built path, and the
    // test binary itself is never mistaken for either executable.
    let host = runtime_host_path();
    assert!(
        host.as_os_str().is_empty() || file_name(&host) == "SpankyhoOptimizer.RuntimeHost.exe",
        "{host:?}"
    );
    let main = main_executable_path();
    assert!(
        main.as_os_str().is_empty() || file_name(&main) == "SpankyhoOptimizer.exe",
        "{main:?}"
    );
    assert_eq!(
        executable_directory(),
        std::env::current_exe()
            .ok()
            .and_then(|path| path.parent().map(PathBuf::from))
            .unwrap_or_else(|| PathBuf::from("."))
    );
}
