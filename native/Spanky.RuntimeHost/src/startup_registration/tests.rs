use super::*;

fn temp_file(name: &str) -> PathBuf {
    let directory = std::env::temp_dir().join("spanky-startup-registration-tests");
    fs::create_dir_all(&directory).expect("temp directory");
    directory.join(name)
}

fn trusted_runtime_host() -> PathBuf {
    paths::program_files_root()
        .join("Spankyho Optimizer")
        .join("SpankyhoOptimizer.RuntimeHost.exe")
}

#[test]
fn only_an_absent_task_authorizes_bridge_creation_without_readback() {
    // 28. 11.: čerstvý stroj musí úlohu vytvořit, ale neověřitelný stav nesmí
    // přepsat úlohu, kterou volající vůbec nevidí.
    assert!(TaskRegistrationVerdict::Absent.allows_creation());
    assert!(TaskRegistrationVerdict::Present.allows_creation());
    assert!(!TaskRegistrationVerdict::Unverifiable.allows_creation());
}

#[test]
fn deleted_task_retries_the_cli_only_when_read_back_proves_it_exists() {
    // 3. 12.: potvrzená nepřítomnost i neověřitelný read-back ukončí práci,
    // teprve nalezená úloha smí spustit schtasks /Delete.
    assert!(delete_needs_command_retry(TaskXmlRead::Found(
        "<Task/>".to_owned()
    )));
    assert!(!delete_needs_command_retry(TaskXmlRead::Missing));
    assert!(!delete_needs_command_retry(TaskXmlRead::Refused(
        0x8007_0005_u32 as i32
    )));
    assert!(!delete_needs_command_retry(TaskXmlRead::NoVerdict));
}

#[test]
fn fan_task_xml_satisfies_its_own_identity_check() {
    // Stejné znaky, které ověřuje ensure_fan_agent_task_registered; jinak by
    // se úloha po každém logonu zakládala znovu.
    let executable = temp_file("SpankyhoOptimizer.RuntimeHost.exe");
    let sid = "S-1-5-21-1-2-3-1001";
    let xml = build_fan_agent_task_xml(&executable, sid).expect("fan agent task XML");
    let command = executable.display().to_string();
    assert!(contains_ignore_case(&xml, &command), "{xml}");
    assert!(contains_ignore_case(&xml, "--fan-agent"), "{xml}");
    assert!(contains_ignore_case(&xml, "RestartOnFailure"), "{xml}");
    assert!(contains_ignore_case(&xml, "LogonTrigger"), "{xml}");
    assert!(xml.contains(&format!("<UserId>{sid}</UserId>")));

    assert_eq!(
        build_fan_agent_task_xml(Path::new(""), sid)
            .expect_err("empty executable")
            .kind(),
        io::ErrorKind::InvalidInput
    );
    assert_eq!(
        build_fan_agent_task_xml(&executable, "  ")
            .expect_err("blank user SID")
            .kind(),
        io::ErrorKind::InvalidInput
    );
}

#[test]
fn bridge_task_requires_the_installed_trusted_host() {
    // Bridge běží jako SYSTEM, takže XML smí vzniknout jen pro hostitele
    // z Program Files a musí nést boot trigger i SYSTEM principal.
    let xml =
        build_hardware_bridge_task_xml(&trusted_runtime_host()).expect("hardware bridge task XML");
    assert!(xml.contains("<BootTrigger>"), "{xml}");
    assert!(xml.contains("--hardware-telemetry-bridge"), "{xml}");
    assert!(xml.contains("<UserId>S-1-5-18</UserId>"), "{xml}");
    assert!(
        xml.contains("<MultipleInstancesPolicy>StopExisting"),
        "{xml}"
    );

    assert_eq!(
        build_hardware_bridge_task_xml(&temp_file("untrusted-runtime-host.exe"))
            .expect_err("untrusted host")
            .kind(),
        io::ErrorKind::InvalidInput
    );
}

#[test]
fn task_xml_is_written_as_utf16_with_a_bom() {
    // schtasks /XML očekává soubor s BOM; bez něj se úloha nenačte.
    let path = temp_file("bridge-task.xml");
    write_utf16_atomic(&path, "<Task/>").expect("UTF-16 write");
    let bytes = fs::read(&path).expect("read back");
    let _ = fs::remove_file(&path);
    assert_eq!(&bytes[..2], &[0xFF, 0xFE]);
    let expected: Vec<u8> = "<Task/>"
        .encode_utf16()
        .flat_map(u16::to_le_bytes)
        .collect();
    assert_eq!(&bytes[2..], expected.as_slice());
}

#[test]
fn missing_registration_stamp_never_matches_the_expected_value() {
    // 28. 11.: chybějící stamp je Ok(None), ne Some(""); po unwrap_or_default
    // musí být neshoda, jinak se bridge úloha nikdy nevytvoří.
    let missing = temp_file("absent-bridge-stamp");
    let _ = fs::remove_file(&missing);
    let current = hardware_bridge::read_registration(&missing).expect("missing stamp");
    assert_eq!(current, None);
    let expected =
        hardware_bridge::registration_value(&trusted_runtime_host()).expect("registration value");
    assert!(!hardware_bridge::registration_matches(
        &current.unwrap_or_default(),
        &expected
    ));
}

#[test]
fn run_values_quote_the_host_and_its_argument() {
    // Hodnota v HKCU\...\Run musí zůstat jedna uvozkovaná command line.
    let executable =
        Path::new(r"C:\Program Files\Spankyho Optimizer\SpankyhoOptimizer.RuntimeHost.exe");
    assert_eq!(
        run_command(executable, "--ai-agent"),
        "\"C:\\Program Files\\Spankyho Optimizer\\SpankyhoOptimizer.RuntimeHost.exe\" --ai-agent"
    );
}
