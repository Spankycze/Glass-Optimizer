//! System row producers: restore points, TCP settings, optional features,
//! memory compression and the namespace allow-list.

use std::fmt::Write as _;

use windows::core::BSTR;
use windows::Win32::System::Registry::HKEY_LOCAL_MACHINE;
use windows::Win32::System::Wmi::{IWbemClassObject, IWbemContext, WBEM_GENERIC_FLAG_TYPE};

use super::apartment::{connect, ComApartment};
use super::cells::clean;
use super::datetime::cim_datetime_to_unix_ms;
use super::queries::{
    all_rows, first_row, read_bool, read_nested, read_str, read_u32, wql_literal,
};

/// Rows `DESCRIPTION\tCREATION_UNIX_MS\n` from the `root\default` SystemRestore
/// class. The provider stores a CIM DATETIME as local wall-clock time with a
/// signed minutes offset, so it is reduced to one instant here and the caller
/// can compare it against its own clock. `-1` marks a row that could not be
/// parsed. No restore points is an empty string.
pub(crate) fn system_restore_records_tsv() -> Option<String> {
    let _apartment = ComApartment::initialize()?;
    let services = connect(r"\\.\root\default")?;
    let mut output = String::new();
    for row in all_rows(
        &services,
        "SELECT Description, CreationTime FROM SystemRestore",
    )? {
        let description = read_str(&row, "Description").unwrap_or_default();
        let created = read_str(&row, "CreationTime")
            .as_deref()
            .and_then(cim_datetime_to_unix_ms)
            .unwrap_or(-1);
        let _ = writeln!(output, "{}\t{created}", clean(&description));
    }
    Some(output)
}

/// Reads global TCP state without launching a process or changing settings.
pub(crate) fn tcp_global_state() -> Option<(i32, i32, i32)> {
    let rss_row = crate::reg_values::read_value_row(
        HKEY_LOCAL_MACHINE,
        1,
        r"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters",
        "EnableRSS",
    )?;
    let rss = match rss_row.as_str() {
        "4\t0\n" => 0,
        "4\t1\n" => 1,
        _ => return None,
    };

    let _apartment = ComApartment::initialize()?;
    let services = connect(r"\\.\root\StandardCimv2")?;
    let row = first_row(
        &services,
        "SELECT AutoTuningLevelLocal,EcnCapability FROM MSFT_NetTCPSetting WHERE SettingName='InternetCustom'",
    )?;
    let auto_tuning = read_u32(&row, "AutoTuningLevelLocal")?;
    let ecn = read_u32(&row, "EcnCapability")?;
    if auto_tuning > 4 || ecn > 1 {
        return None;
    }
    Some((rss, auto_tuning as i32, ecn as i32))
}

/// Rows `NAME\tINSTALL_STATE\n` for the optional features the feature page asks
/// about. CIM is the measured primary path; DISM API replaces the former
/// `dism.exe` process fallback when WMI is unavailable.
pub(crate) fn optional_feature_states_tsv() -> Option<String> {
    optional_feature_states_cim_tsv().or_else(crate::dism_features::optional_feature_states_tsv)
}

fn optional_feature_states_cim_tsv() -> Option<String> {
    let names = [
        "Microsoft-Hyper-V-All",
        "VirtualMachinePlatform",
        "HypervisorPlatform",
        "SMB1Protocol",
    ];
    let clauses = names
        .iter()
        .map(|name| wql_literal(name))
        .collect::<Option<Vec<_>>>()?;
    let query = format!(
        "SELECT Name, InstallState FROM Win32_OptionalFeature WHERE {}",
        clauses
            .iter()
            .map(|clause| format!("Name={clause}"))
            .collect::<Vec<_>>()
            .join(" OR ")
    );
    let _apartment = ComApartment::initialize()?;
    let services = connect(r"\\.\root\cimv2")?;
    let mut output = String::new();
    for row in all_rows(&services, &query)? {
        let name = read_str(&row, "Name").unwrap_or_default();
        let state = read_u32(&row, "InstallState").map_or(-1i64, i64::from);
        let _ = writeln!(output, "{}\t{state}", clean(&name));
    }
    Some(output)
}

/// Reads the Memory Compression switch through the static `Get` method of the
/// PS_MMAgent class, which is the only documented way to ask for it. The answer
/// is wrapped in a `CmdletOutput` object, so an envelope without that property
/// is reported as unknown rather than as off.
pub(crate) fn memory_compression_state() -> Option<bool> {
    let _apartment = ComApartment::initialize()?;
    let services = connect(r"\\.\root\Microsoft\Windows\PS_MMAgent")?;
    let path = BSTR::from("PS_MMAgent");
    let method = BSTR::from("Get");
    let mut envelope: Option<IWbemClassObject> = None;
    unsafe {
        services.ExecMethod(
            &path,
            &method,
            WBEM_GENERIC_FLAG_TYPE(0),
            None::<&IWbemContext>,
            None::<&IWbemClassObject>,
            Some(&mut envelope),
            None,
        )
    }
    .ok()?;
    read_bool(
        &read_nested(&envelope?, "CmdletOutput")?,
        "MemoryCompression",
    )
}

/// The namespaces the application is allowed to ask about; anything else stays
/// unknown so a caller cannot turn this into a generic CIM probe.
const KNOWN_NAMESPACES: [&str; 4] = [
    r"root\cimv2",
    r"root\default",
    r"root\StandardCimv2",
    r"root\Microsoft\Windows\PS_MMAgent",
];

/// Connects to a known namespace and reports whether the provider answered.
/// `None` means the name was not on the list or COM itself refused to work.
pub(crate) fn namespace_available(namespace: &str) -> Option<bool> {
    let allowed = KNOWN_NAMESPACES
        .iter()
        .find(|known| known.eq_ignore_ascii_case(namespace))?;
    let _apartment = ComApartment::initialize()?;
    Some(connect(&format!("\\\\.\\{allowed}")).is_some())
}
