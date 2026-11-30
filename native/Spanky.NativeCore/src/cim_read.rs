//! Read-only CIM (WMI) queries executed through the raw `IWbemServices` COM API.
//!
//! Every entry point is a pure read against a local namespace. Nothing here
//! mutates a class instance, so a failed query degrades to "unknown" instead of
//! a partial write.
use std::fmt::Write as _;
use std::thread;

use windows::core::{Interface, BSTR, GUID, PCWSTR};
use windows::Win32::System::Com::{
    CoCreateInstance, CoInitializeEx, CoInitializeSecurity, CoSetProxyBlanket, CoUninitialize,
    SAFEARRAY,
};
use windows::Win32::System::Com::{
    CLSCTX_INPROC_SERVER, COINIT_MULTITHREADED, EOAC_NONE, RPC_C_AUTHN_LEVEL_DEFAULT,
    RPC_C_IMP_LEVEL_IMPERSONATE,
};
use windows::Win32::System::Ole::{
    SafeArrayAccessData, SafeArrayGetDim, SafeArrayGetLBound, SafeArrayGetUBound,
    SafeArrayUnaccessData,
};
use windows::Win32::System::Registry::HKEY_LOCAL_MACHINE;
use windows::Win32::System::Variant::{
    VariantClear, VARIANT, VT_ARRAY, VT_BSTR, VT_NULL, VT_UNKNOWN, VT_VECTOR,
};
use windows::Win32::System::Wmi::{
    wbemFlagForwardOnly, wbemFlagReturnImmediately, IWbemClassObject, IWbemContext, IWbemLocator,
    IWbemServices, WBEM_GENERIC_FLAG_TYPE,
};

const CLSID_WBEM_LOCATOR: GUID = GUID::from_u128(0x4590_f811_1d3a_11d0_891f_00aa_004b_2e24);
const S_OK: i32 = 0;
const S_FALSE: i32 = 1;
const RPC_E_CHANGED_MODE: i32 = 0x8001_0106u32 as i32;
/// `RPC_C_AUTHN_DEFAULT` and `RPC_C_AUTHZ_NONE`; they live in the
/// `Win32_System_Rpc` feature this crate does not enable.
const RPC_C_AUTHN_DEFAULT: u32 = 0xFFFF_FFFF;
const RPC_C_AUTHZ_NONE: u32 = 0;
/// `WBEM_S_TIMEDOUT`, which `IEnumWbemClassObject::Next` reports as a success
/// code when the current window closed without another row.
const WBEM_S_TIMEDOUT: i32 = 0x40004;
/// Mirrors the enumeration options the managed probe used before this port:
/// forward-only, blocking, 2 second timeout.
const QUERY_TIMEOUT_MS: i32 = 2_000;

/// Guard that leaves the apartment initialized unless this call created it.
pub(crate) struct ComApartment {
    owned: bool,
}

impl ComApartment {
    pub(crate) fn initialize() -> Option<Self> {
        let code = unsafe { CoInitializeEx(None, COINIT_MULTITHREADED) }.0;
        let owned = match code {
            S_OK => true,
            // Already initialized by the CLR or another component; do not uninit.
            S_FALSE | RPC_E_CHANGED_MODE => false,
            _ => return None,
        };
        // WMI providers need the client token, so the process blanket must allow
        // impersonation. The blanket can only be set after the apartment is
        // initialized, and an earlier component that set it wins; a missing
        // impersonation level shows up later as WBEM_E_ACCESS_DENIED, which this
        // module reports as "unknown".
        static PROCESS_BLANKET: std::sync::Once = std::sync::Once::new();
        PROCESS_BLANKET.call_once(|| unsafe {
            _ = CoInitializeSecurity(
                None,
                -1,
                None,
                None,
                RPC_C_AUTHN_LEVEL_DEFAULT,
                RPC_C_IMP_LEVEL_IMPERSONATE,
                None,
                EOAC_NONE,
                None,
            );
        });
        Some(Self { owned })
    }
}

impl Drop for ComApartment {
    fn drop(&mut self) {
        if self.owned {
            unsafe { CoUninitialize() };
        }
    }
}

fn wide_null_terminated(value: &str) -> Vec<u16> {
    let mut buffer: Vec<u16> = value.encode_utf16().collect();
    buffer.push(0);
    buffer
}

pub(crate) fn connect(namespace: &str) -> Option<IWbemServices> {
    let locator: IWbemLocator =
        match unsafe { CoCreateInstance(&CLSID_WBEM_LOCATOR, None, CLSCTX_INPROC_SERVER) } {
            Ok(locator) => locator,
            Err(_) => return None,
        };
    let path = BSTR::from(namespace);
    let empty = BSTR::new();
    let services = unsafe {
        locator.ConnectServer(
            &path,
            &empty,
            &empty,
            &empty,
            0,
            &empty,
            None::<&IWbemContext>,
        )
    }
    .ok()?;
    // A XAML/WinRT host process already owns the process blanket, and that one
    // does not allow impersonation. The connection still opens, but every
    // provider call afterwards comes back WBEM_E_ACCESS_DENIED, so the level has
    // to be set on this proxy. A console host that let us install the blanket
    // keeps working because the proxy setting matches it.
    unsafe {
        _ = CoSetProxyBlanket(
            &services,
            RPC_C_AUTHN_DEFAULT,
            RPC_C_AUTHZ_NONE,
            PCWSTR::null(),
            RPC_C_AUTHN_LEVEL_DEFAULT,
            RPC_C_IMP_LEVEL_IMPERSONATE,
            None,
            EOAC_NONE,
        );
    }
    Some(services)
}

fn first_row(services: &IWbemServices, query: &str) -> Option<IWbemClassObject> {
    let mut rows = all_rows(services, query)?;
    if rows.is_empty() {
        None
    } else {
        Some(rows.remove(0))
    }
}

/// Collects every row of a forward-only query, bounded so a hostile or broken
/// provider cannot make the native side allocate without limit. `None` is a
/// query the namespace rejected, `Some(vec![])` a query that returned nothing.
fn all_rows(services: &IWbemServices, query: &str) -> Option<Vec<IWbemClassObject>> {
    const ROW_LIMIT: usize = 512;
    /// Semi-synchronous enumeration: `ExecQuery` hands back the cursor at once
    /// and the rows arrive through `Next`. Purely blocking `ExecQuery` is what
    /// made these reads several times slower than the managed searcher they
    /// replace, which has always used this flag pair.
    const QUERY_FLAGS: i32 = wbemFlagReturnImmediately.0 | wbemFlagForwardOnly.0;
    /// A provider that needs more than one `Next` window is slow, not empty, so
    /// the loop keeps asking until this many windows have elapsed.
    const TIMEOUT_WINDOWS: u32 = 10;
    let language = BSTR::from("WQL");
    let text = BSTR::from(query);
    let Ok(enumerator) = (unsafe {
        services.ExecQuery(&language, &text, WBEM_GENERIC_FLAG_TYPE(QUERY_FLAGS), None)
    }) else {
        return None;
    };
    let mut rows = Vec::new();
    let mut timeouts = 0u32;
    while rows.len() < ROW_LIMIT {
        let mut slot: [Option<IWbemClassObject>; 1] = [None];
        let mut fetched = 0u32;
        let code = unsafe { enumerator.Next(QUERY_TIMEOUT_MS, &mut slot, &mut fetched) }.0;
        if code == WBEM_S_TIMEDOUT && fetched == 0 && timeouts < TIMEOUT_WINDOWS {
            timeouts += 1;
            continue;
        }
        if fetched != 1 || (code != S_OK && code != S_FALSE) {
            break;
        }
        if let Some(row) = std::mem::take(&mut slot[0]) {
            rows.push(row);
        }
    }
    Some(rows)
}

fn is_readable(value: &VARIANT) -> bool {
    !value.is_empty() && value.vt() != VT_NULL
}

fn read_bool(obj: &IWbemClassObject, property: &str) -> Option<bool> {
    with_value(obj, property, |value| bool::try_from(value).ok())
}

fn read_u32(obj: &IWbemClassObject, property: &str) -> Option<u32> {
    with_value(obj, property, |value| u32::try_from(value).ok())
}

fn read_str(obj: &IWbemClassObject, property: &str) -> Option<String> {
    with_value(obj, property, |value| {
        if value.vt() != VT_BSTR {
            return None;
        }
        // The union is only readable once the variant type says it holds a BSTR.
        let wide = unsafe { &value.Anonymous.Anonymous.Anonymous.bstrVal };
        let text = String::from_utf16_lossy(wide)
            .trim_end_matches('\0')
            .to_string();
        if text.is_empty() {
            None
        } else {
            Some(text)
        }
    })
}

/// Reads one property, hands it to `read` and releases the variant afterwards,
/// so a BSTR returned by a provider cannot leak out of this module.
fn with_value<T>(
    obj: &IWbemClassObject,
    property: &str,
    read: impl FnOnce(&VARIANT) -> Option<T>,
) -> Option<T> {
    let name = wide_null_terminated(property);
    let mut value: VARIANT = unsafe { core::mem::zeroed() };
    if unsafe { obj.Get(PCWSTR(name.as_ptr()), 0, &mut value, None, None) }.is_err() {
        return None;
    }
    let parsed = if is_readable(&value) {
        read(&value)
    } else {
        None
    };
    unsafe { _ = VariantClear(&mut value) };
    parsed
}

/// Nested CIM objects (a cmdlet envelope, for instance) arrive as an owned
/// interface pointer. `cast` queries a second reference for us, so the variant
/// keeps its own and `VariantClear` still balances it.
fn read_nested(obj: &IWbemClassObject, property: &str) -> Option<IWbemClassObject> {
    with_value(obj, property, |value| {
        if value.vt() != VT_UNKNOWN {
            return None;
        }
        let unknown = unsafe { &value.Anonymous.Anonymous.Anonymous.punkVal };
        unknown.as_ref()?.cast::<IWbemClassObject>().ok()
    })
}

/// Keeps the tab-delimited ABI unambiguous whatever a provider decides to store.
/// `CELL_SEPARATOR` is folded too, because the managed side splits on it.
fn clean(value: &str) -> String {
    value.replace(['\t', '\r', '\n', CELL_SEPARATOR], " ")
}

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

/// `YYYYMMDDHHMMSS.mmmmmm±TTTT`, where `TTTT` is minutes ahead of UTC for `+`
/// and behind it for `-`. Every field is validated so a malformed row becomes
/// `-1` instead of a wrong instant, and the offset is subtracted because the
/// stored stamp is local wall-clock time. Sub-second precision is dropped; the
/// callers compare at minute resolution.
pub(crate) fn cim_datetime_to_unix_ms(value: &str) -> Option<i64> {
    let (stamp, rest) = value.split_once('.')?;
    if stamp.len() != 14 || !stamp.bytes().all(|byte| byte.is_ascii_digit()) {
        return None;
    }
    let digit_count = rest
        .bytes()
        .take_while(|byte| byte.is_ascii_digit())
        .count();
    if digit_count != 6 || digit_count == rest.len() {
        return None;
    }
    let sign = rest.as_bytes()[6];
    if sign != b'+' && sign != b'-' {
        return None;
    }
    let offset_digits = &rest[7..];
    if offset_digits.is_empty() || !offset_digits.bytes().all(|byte| byte.is_ascii_digit()) {
        return None;
    }
    let offset_minutes = match offset_digits.parse::<i64>() {
        Ok(value) if value <= 1_440 => value,
        _ => return None,
    };
    let number = |range: std::ops::Range<usize>| stamp[range].parse::<i64>().ok();
    let (year, month, day) = (number(0..4)?, number(4..6)?, number(6..8)?);
    let (hour, minute, second) = (number(8..10)?, number(10..12)?, number(12..14)?);
    if hour > 23 || minute > 59 || second > 60 {
        return None;
    }
    if !(1..=12).contains(&month) || day < 1 || day > days_in_month(year, month) {
        return None;
    }
    let local_seconds =
        days_from_civil(year, month, day) * 86_400 + hour * 3_600 + minute * 60 + second;
    let offset = if sign == b'+' {
        offset_minutes
    } else {
        -offset_minutes
    };
    Some((local_seconds - offset * 60) * 1_000)
}

fn days_in_month(year: i64, month: i64) -> i64 {
    match month {
        1 | 3 | 5 | 7 | 8 | 10 | 12 => 31,
        4 | 6 | 9 | 11 => 30,
        _ if year % 4 == 0 && (year % 100 != 0 || year % 400 == 0) => 29,
        _ => 28,
    }
}

/// Days between 1970-01-01 and the given civil date (Howard Hinnant's algorithm).
fn days_from_civil(year: i64, month: i64, day: i64) -> i64 {
    let shifted_year = if month <= 2 { year - 1 } else { year };
    let era = if shifted_year >= 0 {
        shifted_year
    } else {
        shifted_year - 399
    } / 400;
    let year_of_era = shifted_year - era * 400;
    let shifted_month = month + if month > 2 { -3 } else { 9 };
    let day_of_year = (153 * shifted_month + 2) / 5 + day - 1;
    let day_of_era = year_of_era * 365 + year_of_era / 4 - year_of_era / 100 + day_of_year;
    era * 146_097 + day_of_era - 719_468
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

/// Escapes a value for a WQL string literal, rejecting control characters so a
/// hostile adapter name cannot forge extra query clauses.
pub(crate) fn wql_literal(value: &str) -> Option<String> {
    if value.is_empty() || value.len() > 1024 || value.chars().any(|ch| (ch as u32) < 0x20) {
        return None;
    }
    Some(format!("'{}'", value.replace('\'', "''")))
}

/// Builds `FULLDUPLEX\tRSS\tQUEUES\tRSC\n` for one adapter. `-1` means the
/// property could not be read, so the caller keeps its previous value.
/// `None` means the CIM namespace itself was unreachable.
pub(crate) fn net_adapter_cim_tsv(description: &str, name: &str) -> Option<String> {
    let description = wql_literal(description)?;
    let name = wql_literal(name)?;
    let _apartment = ComApartment::initialize()?;
    let services = connect(r"\\.\root\StandardCimv2")?;
    let adapter_query =
        format!("SELECT FullDuplex FROM MSFT_NetAdapter WHERE InterfaceDescription={description}");
    let duplex = first_row(&services, &adapter_query).and_then(|row| read_bool(&row, "FullDuplex"));
    let rss_query = format!(
        "SELECT Enabled,NumberOfReceiveQueues FROM MSFT_NetAdapterRssSettingData WHERE Name={name}"
    );
    let row = first_row(&services, &rss_query);
    let rss = row.as_ref().and_then(|row| read_bool(row, "Enabled"));
    let queues = row
        .as_ref()
        .and_then(|row| read_u32(row, "NumberOfReceiveQueues"));
    let rsc_query =
        format!("SELECT IPv4Enabled FROM MSFT_NetAdapterRscSettingData WHERE Name={name}");
    let rsc = first_row(&services, &rsc_query).and_then(|row| read_bool(&row, "IPv4Enabled"));
    let mut output = String::with_capacity(32);
    let _ = writeln!(
        output,
        "{}\t{}\t{}\t{}",
        state(duplex),
        state(rss),
        queues.map_or(-1i64, i64::from),
        state(rsc)
    );
    Some(output)
}

/// Rows `NAME\tCOMPONENT_ID\n` for the two network components the binding
/// repair cares about, already narrowed to the disabled ones. The query is
/// fixed here so no caller can widen it into a full binding enumeration.
pub(crate) fn disabled_binding_rows_tsv() -> Option<String> {
    const QUERY: &str = "SELECT Name, ComponentID FROM MSFT_NetAdapterBindingSettingData \
                         WHERE (ComponentID = 'ms_tcpip6' OR ComponentID = 'ms_pacer') \
                         AND Enabled = FALSE";
    let _apartment = ComApartment::initialize()?;
    let services = connect(r"\\.\root\StandardCimv2")?;
    let mut output = String::new();
    for row in all_rows(&services, QUERY)? {
        let name = read_str(&row, "Name").unwrap_or_default();
        let component = read_str(&row, "ComponentID").unwrap_or_default();
        let _ = writeln!(output, "{}\t{}", clean(&name), clean(&component));
    }
    Some(output)
}

/// One row `MEDIA_CONNECT\tRSS\tRSC_IPV4\tRSC_IPV6\tSELECTIVE_SUSPEND` for a
/// single adapter, each column from its own CIM class. `-3` is a query the
/// provider rejected, `-2` a class that returned no row for this adapter and
/// `-1` a row whose property the provider did not fill in, so the caller can
/// keep the three answers apart instead of guessing.
pub(crate) fn nic_link_settings_tsv(name: &str) -> Option<String> {
    let name = wql_literal(name)?;
    let media_query = format!("SELECT MediaConnectState FROM MSFT_NetAdapter WHERE Name={name}");
    let rss_query = format!("SELECT Enabled FROM MSFT_NetAdapterRssSettingData WHERE Name={name}");
    let rsc_query = format!(
        "SELECT IPv4Enabled, IPv6Enabled FROM MSFT_NetAdapterRscSettingData WHERE Name={name}"
    );
    let suspend_query = format!(
        "SELECT SelectiveSuspend FROM MSFT_NetAdapterPowerManagementSettingData WHERE Name={name}"
    );
    let (media, rss, rsc4, rsc6, suspend) = thread::scope(|scope| {
        // Dvě nezávislé cesty drží počet spojení nízko; IWbemServices se nesdílí.
        let worker = scope.spawn(|| {
            let _apartment = ComApartment::initialize()?;
            let services = connect(r"\\.\root\StandardCimv2")?;
            let rss = column(&services, &rss_query, "Enabled", true);
            let suspend = column(&services, &suspend_query, "SelectiveSuspend", false);
            Some((rss, suspend))
        });
        let _apartment = ComApartment::initialize()?;
        let services = connect(r"\\.\root\StandardCimv2")?;
        let media = column(&services, &media_query, "MediaConnectState", false);
        let rsc = first_row(&services, &rsc_query);
        let (rsc4, rsc6) = match &rsc {
            Some(row) => (
                coded_bool(row, "IPv4Enabled"),
                coded_bool(row, "IPv6Enabled"),
            ),
            None => (NO_ROW, NO_ROW),
        };
        let (rss, suspend) = worker.join().ok().flatten()?;
        Some((media, rss, rsc4, rsc6, suspend))
    })?;
    let mut output = String::with_capacity(32);
    let _ = writeln!(output, "{media}\t{rss}\t{rsc4}\t{rsc6}\t{suspend}");
    Some(output)
}

/// Reads only `MediaConnectState` for one adapter. The link wait polls this
/// after an adapter restart, so it must not pay for the three capability
/// classes that [`nic_link_settings_tsv`] reads alongside it.
/// [`READ_UNAVAILABLE`] means the read did not run at all.
pub(crate) fn nic_media_connect_state(name: &str) -> i64 {
    let Some(name) = wql_literal(name) else {
        return READ_UNAVAILABLE;
    };
    let Some(_apartment) = ComApartment::initialize() else {
        return READ_UNAVAILABLE;
    };
    let Some(services) = connect(r"\\.\root\StandardCimv2") else {
        return READ_UNAVAILABLE;
    };
    column(
        &services,
        &format!("SELECT MediaConnectState FROM MSFT_NetAdapter WHERE Name={name}"),
        "MediaConnectState",
        false,
    )
}

const QUERY_FAILED: i64 = -3;
const NO_ROW: i64 = -2;
const MISSING_PROPERTY: i64 = -1;
/// The read itself did not run (COM or namespace unavailable), which the caller
/// must not confuse with a column code above.
pub(crate) const READ_UNAVAILABLE: i64 = -4;

fn query_row(services: &IWbemServices, query: &str) -> Option<Option<IWbemClassObject>> {
    match all_rows(services, query)?.into_iter().next() {
        Some(row) => Some(Some(row)),
        None => Some(None),
    }
}

/// Runs one single-property query and reduces it to the column codes above.
/// Booleans collapse to 1/0 because the managed readers compared them as
/// booleans, while numeric properties keep whatever value the provider gave.
fn column(services: &IWbemServices, query: &str, property: &str, boolean: bool) -> i64 {
    match query_row(services, query) {
        Some(Some(row)) => {
            if boolean {
                coded_bool(&row, property)
            } else {
                read_u32(&row, property).map_or(MISSING_PROPERTY, i64::from)
            }
        }
        Some(None) => NO_ROW,
        None => QUERY_FAILED,
    }
}

fn coded_bool(row: &IWbemClassObject, property: &str) -> i64 {
    read_bool(row, property).map_or(MISSING_PROPERTY, i64::from)
}

fn state(value: Option<bool>) -> i64 {
    match value {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    }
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

/// Separates the several values one CIM property can hold inside a single TSV
/// cell. It is a control character, so `clean` folds any that a provider stored
/// into a value instead.
const CELL_SEPARATOR: char = '\u{1f}';
/// Above this many values in one property the answer is treated as broken; the
/// callers only ever map driver option lists, which are a few dozen entries.
const CELL_LIMIT: usize = 4096;

/// Rows `PATH\tDISPLAY_NAME\tDISPLAY_VALUE\tREGISTRY_KEYWORD\tREGISTRY_VALUES\t
/// VALID_DISPLAY_VALUES\tVALID_REGISTRY_VALUES\n` for the advanced properties of
/// one adapter. A property the provider did not fill in is an empty cell and an
/// empty cell is an empty value list, which is what the managed reader made of
/// the same answer.
///
/// `None` means the read cannot be trusted and the caller must refuse it: the
/// query was rejected, a row arrived without the instance path the mutating
/// path needs, or a value came in a shape this module would have to drop.
pub(crate) fn nic_advanced_properties_tsv(name: &str) -> Option<String> {
    let name = wql_literal(name)?;
    let _apartment = ComApartment::initialize()?;
    let services = connect(r"\\.\root\StandardCimv2")?;
    let query = format!(
        "SELECT __PATH, DisplayName, DisplayValue, RegistryKeyword, RegistryValue, \
         ValidDisplayValues, ValidRegistryValues \
         FROM MSFT_NetAdapterAdvancedPropertySettingData WHERE Name={name}"
    );
    let mut output = String::new();
    for row in all_rows(&services, &query)? {
        let path = read_str(&row, "__PATH")?;
        let values = [
            read_cells(&row, "RegistryValue")?,
            read_cells(&row, "ValidDisplayValues")?,
            read_cells(&row, "ValidRegistryValues")?,
        ];
        let _ = writeln!(
            output,
            "{}\t{}\t{}\t{}\t{}\t{}\t{}",
            clean(&path),
            clean(&read_str(&row, "DisplayName").unwrap_or_default()),
            clean(&read_str(&row, "DisplayValue").unwrap_or_default()),
            clean(&read_str(&row, "RegistryKeyword").unwrap_or_default()),
            join_cells(&values[0]),
            join_cells(&values[1]),
            join_cells(&values[2])
        );
    }
    Some(output)
}

fn join_cells(values: &[String]) -> String {
    let mut text = String::new();
    for (index, value) in values.iter().enumerate() {
        if index > 0 {
            text.push(CELL_SEPARATOR);
        }
        text.push_str(&clean(value));
    }
    text
}

/// One property reduced to the list of strings the managed caller built from
/// it: an unreadable or NULL answer is an empty list, a single value is a
/// one-item list and a string array keeps every element in provider order.
/// `None` is a representation that would lose values if it were guessed at.
fn read_cells(obj: &IWbemClassObject, property: &str) -> Option<Vec<String>> {
    let name = wide_null_terminated(property);
    let mut value: VARIANT = unsafe { core::mem::zeroed() };
    if unsafe { obj.Get(PCWSTR(name.as_ptr()), 0, &mut value, None, None) }.is_err() {
        return Some(Vec::new());
    }
    let parsed = decode_cells(&value);
    unsafe { _ = VariantClear(&mut value) };
    parsed
}

fn decode_cells(value: &VARIANT) -> Option<Vec<String>> {
    let variant_type = value.vt();
    if value.is_empty() || variant_type == VT_NULL {
        return Some(Vec::new());
    }
    if variant_type == VT_BSTR {
        let text =
            String::from_utf16_lossy(unsafe { &value.Anonymous.Anonymous.Anonymous.bstrVal })
                .trim_end_matches('\0')
                .to_string();
        return Some(if text.is_empty() {
            Vec::new()
        } else {
            vec![text]
        });
    }
    let is_array = (variant_type.0 & (VT_ARRAY.0 | VT_VECTOR.0)) != 0;
    if !is_array || (variant_type.0 & 0x0FFF) != VT_BSTR.0 {
        return None;
    }
    let array = unsafe { value.Anonymous.Anonymous.Anonymous.parray };
    if array.is_null() {
        return Some(Vec::new());
    }
    read_bstr_array(array)
}

/// Every element of a provider-owned BSTR array. The strings stay owned by the
/// array, so they are copied out and never released here.
fn read_bstr_array(array: *mut SAFEARRAY) -> Option<Vec<String>> {
    unsafe {
        if SafeArrayGetDim(array) != 1 {
            return None;
        }
        let lower = SafeArrayGetLBound(array, 1).ok()?;
        let upper = SafeArrayGetUBound(array, 1).ok()?;
        if upper < lower {
            return Some(Vec::new());
        }
        let count = (upper - lower + 1) as usize;
        if count > CELL_LIMIT {
            return None;
        }
        let mut data: *mut core::ffi::c_void = std::ptr::null_mut();
        SafeArrayAccessData(array, &mut data).ok()?;
        let first = data.cast::<*mut u16>();
        let mut items = Vec::with_capacity(count);
        for index in 0..count {
            items.push(borrowed_bstr_text(*first.add(index)));
        }
        if SafeArrayUnaccessData(array).is_err() {
            return None;
        }
        Some(items)
    }
}

/// Reads a BSTR the caller does not own. `BSTR::from_raw` takes ownership, so
/// the value is handed to `Display` and then forgotten instead of dropped.
fn borrowed_bstr_text(raw: *mut u16) -> String {
    if raw.is_null() {
        return String::new();
    }
    let borrowed = unsafe { BSTR::from_raw(raw) };
    let text = borrowed.to_string();
    std::mem::forget(borrowed);
    text
}
