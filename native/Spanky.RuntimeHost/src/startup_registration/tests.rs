//! Focused tests for the startup registration contract.
//!
//! The registration worker talks to the scheduler and the Run key, so the tests
//! pin the parts the recent commits moved: the task XML both entry points build,
//! the trusted-host gate the bridge task depends on, the ordinal search that
//! recognises an existing fan task, and the small file/registry helpers.

use super::bridge::*;
use super::fan::*;
use super::*;

fn temp_dir(label: &str) -> PathBuf {
    let unique = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|elapsed| elapsed.as_nanos())
        .unwrap_or_default();
    let root = std::env::temp_dir().join(format!("spanky-startup-{label}-{unique}"));
    fs::create_dir_all(&root).unwrap();
    root
}

fn program_files() -> PathBuf {
    std::env::var_os("ProgramFiles")
        .map(PathBuf::from)
        .expect("ProgramFiles is set on Windows")
}

fn installed_host() -> PathBuf {
    program_files()
        .join("Spankyho Optimizer")
        .join("SpankyhoOptimizer.RuntimeHost.exe")
}

#[test]
fn the_installed_host_is_the_only_trusted_bridge_source() {
    assert!(hardware_bridge::is_trusted_source_path(&installed_host()));
    // The product folder without the space is where the bridge writes its state,
    // not where the host lives; the old doubled path must stay untrusted.
    let doubled = program_files()
        .join("SpankyhoOptimizer")
        .join("Spankyho Optimizer")
        .join("SpankyhoOptimizer.RuntimeHost.exe");
    assert!(!hardware_bridge::is_trusted_source_path(&doubled));
    assert!(!hardware_bridge::is_trusted_source_path(Path::new("")));
    assert!(!hardware_bridge::is_trusted_source_path(&temp_dir(
        "untrusted"
    )));
}

#[test]
fn bridge_task_xml_requires_the_installed_host() {
    let untrusted = temp_dir("bridge-untrusted").join("SpankyhoOptimizer.RuntimeHost.exe");
    let error = build_hardware_bridge_task_xml(&untrusted).unwrap_err();
    assert_eq!(error.kind(), io::ErrorKind::InvalidInput);

    let xml = build_hardware_bridge_task_xml(&installed_host()).expect("bridge xml");
    assert!(xml.contains("<BootTrigger>"));
    assert!(xml.contains("<UserId>S-1-5-18</UserId>"));
    assert!(xml.contains("<Arguments>--hardware-telemetry-bridge</Arguments>"));
    assert!(xml.contains("StopExisting"));
    // The command is the absolute host path, XML-escaped.
    assert!(xml.contains("SpankyhoOptimizer.RuntimeHost.exe"), "{xml}");
}

#[test]
fn fan_task_xml_needs_an_executable_and_a_sid() {
    let exe = temp_dir("fan-empty").join("SpankyhoOptimizer.RuntimeHost.exe");
    assert_eq!(
        build_fan_agent_task_xml(Path::new(""), "S-1-5-21-1")
            .unwrap_err()
            .kind(),
        io::ErrorKind::InvalidInput
    );
    assert_eq!(
        build_fan_agent_task_xml(&exe, "  ").unwrap_err().kind(),
        io::ErrorKind::InvalidInput
    );
}

#[test]
fn fan_task_xml_names_the_agent_and_its_restart_policy() {
    let exe = temp_dir("fan").join("SpankyhoOptimizer.RuntimeHost.exe");
    let xml = build_fan_agent_task_xml(&exe, "S-1-5-21-1").expect("fan xml");

    // These are the markers `ensure_fan_agent_task_registered` looks for before
    // it accepts an existing task as current.
    assert!(xml.contains("LogonTrigger"));
    assert!(xml.contains("RestartOnFailure"));
    assert!(xml.contains("<Arguments>--fan-agent</Arguments>"));
    assert!(xml.contains("<UserId>S-1-5-21-1</UserId>"));
    assert!(xml.contains("<RunLevel>HighestAvailable</RunLevel>"));
    assert!(xml.contains("SpankyhoOptimizer.RuntimeHost.exe"), "{xml}");
    assert!(xml.starts_with("<?xml version=\"1.0\" encoding=\"UTF-16\"?>"));
}

#[test]
fn the_sid_is_xml_escaped_before_it_reaches_the_task() {
    let exe = temp_dir("fan-escape").join("SpankyhoOptimizer.RuntimeHost.exe");
    let xml = build_fan_agent_task_xml(&exe, "S-1-5-21-1&2").expect("fan xml");
    assert!(xml.contains("<UserId>S-1-5-21-1&amp;2</UserId>"), "{xml}");
}

#[test]
fn escape_xml_covers_the_five_entities() {
    assert_eq!(
        escape_xml("<a href=\"x\">&'</a>"),
        "&lt;a href=&quot;x&quot;&gt;&amp;&apos;&lt;/a&gt;"
    );
    // Text without a special character is unchanged.
    assert_eq!(escape_xml("plain text"), "plain text");
}

#[test]
fn the_existing_task_search_is_ordinal_and_case_insensitive() {
    assert!(contains_ignore_case(
        "C:\\Apps\\RuntimeHost.exe",
        "runtimehost.exe"
    ));
    assert!(contains_ignore_case("--FAN-AGENT", "--fan-agent"));
    assert!(!contains_ignore_case("--fan-agent", "--ai-agent"));
    assert!(!contains_ignore_case("short", "a longer needle"));
}

#[test]
fn a_run_command_quotes_the_executable_and_keeps_the_argument() {
    let command = run_command(
        Path::new("C:\\Program Files\\Spankyho Optimizer\\Host.exe"),
        "--fan-agent",
    );
    assert_eq!(
        command,
        "\"C:\\Program Files\\Spankyho Optimizer\\Host.exe\" --fan-agent"
    );
}

#[test]
fn the_task_xml_file_is_written_as_utf16_with_a_bom() {
    let path = temp_dir("xml").join("fan-agent-task.xml");
    write_utf16_atomic(&path, "<Task>ě</Task>").expect("write");

    let bytes = fs::read(&path).expect("read");
    assert_eq!(&bytes[..2], &[0xFF, 0xFE]);
    let units: Vec<u16> = bytes[2..]
        .as_chunks::<2>()
        .0
        .iter()
        .map(|pair| u16::from_le_bytes(*pair))
        .collect();
    assert_eq!(String::from_utf16(&units).unwrap(), "<Task>ě</Task>");
}

#[test]
fn a_failed_command_reports_stderr_before_stdout() {
    let mut result = crate::process_runner::ProcessResult {
        exit_status: None,
        stdout: "out".to_string(),
        stderr: String::new(),
        stdout_truncated: false,
        stderr_truncated: false,
        timed_out: false,
        cancelled: false,
    };
    assert_eq!(process_detail(&result), "out");

    result.stderr = "err".to_string();
    assert_eq!(process_detail(&result), "err");
}

#[test]
fn an_existing_fan_task_is_current_only_with_every_marker() {
    let exe = temp_dir("current").join("SpankyhoOptimizer.RuntimeHost.exe");
    let command = exe.display().to_string();
    let complete = format!(
        "<Task><Triggers><LogonTrigger/></Triggers><Settings><RestartOnFailure/></Settings>         <Actions><Exec><Command>{command}</Command><Arguments>--fan-agent</Arguments></Exec></Actions></Task>"
    );
    assert!(fan_task_is_current(&complete, &exe));
    // The comparison is case-insensitive, like the ordinal search it uses.
    assert!(fan_task_is_current(&complete.to_uppercase(), &exe));

    // Every marker matters: a task missing one is replaced, not trusted.
    for marker in ["--fan-agent", "RestartOnFailure", "LogonTrigger"] {
        let missing = complete.replace(marker, "");
        assert!(!fan_task_is_current(&missing, &exe), "{marker}");
    }

    // A task for a different executable is not current either.
    let other = temp_dir("other").join("SpankyhoOptimizer.RuntimeHost.exe");
    assert!(!fan_task_is_current(&complete, &other));

    // An empty read is never a current task.
    assert!(!fan_task_is_current("   ", &exe));
}

#[test]
fn only_an_elevated_host_installed_in_program_files_owns_the_bridge() {
    // An empty or uninstalled path is never a usable bridge source.
    assert!(!bridge_source_is_usable(Path::new("")));
    assert!(!bridge_source_is_usable(
        &temp_dir("bridge").join("Host.exe")
    ));

    // The trusted installed host still needs elevation, which this process may
    // or may not have; the gate must agree with it either way.
    assert_eq!(
        bridge_source_is_usable(&installed_host()),
        process::is_elevated().unwrap_or(false)
    );
}
