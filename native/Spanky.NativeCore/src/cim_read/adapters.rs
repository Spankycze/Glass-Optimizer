use super::*;

use std::fmt::Write as _;
use std::thread;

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
    pub(crate) const QUERY: &str =
        "SELECT Name, ComponentID FROM MSFT_NetAdapterBindingSettingData \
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

fn state(value: Option<bool>) -> i64 {
    match value {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    }
}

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
