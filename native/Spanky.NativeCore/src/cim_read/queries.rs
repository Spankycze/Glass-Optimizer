//! Query execution and the typed property readers every row builder shares.

use windows::core::{Interface, BSTR, PCWSTR};
use windows::Win32::System::Variant::{VariantClear, VARIANT, VT_BSTR, VT_NULL, VT_UNKNOWN};
use windows::Win32::System::Wmi::{
    wbemFlagForwardOnly, wbemFlagReturnImmediately, IWbemClassObject, IWbemServices,
    WBEM_GENERIC_FLAG_TYPE,
};

use super::apartment::{S_FALSE, S_OK};

/// `WBEM_S_TIMEDOUT`, which `IEnumWbemClassObject::Next` reports as a success
/// code when the current window closed without another row.
const WBEM_S_TIMEDOUT: i32 = 0x40004;
/// Mirrors the enumeration options the managed probe used before this port:
/// forward-only, blocking, 2 second timeout.
const QUERY_TIMEOUT_MS: i32 = 2_000;

const QUERY_FAILED: i64 = -3;
pub(super) const NO_ROW: i64 = -2;
const MISSING_PROPERTY: i64 = -1;
/// The read itself did not run (COM or namespace unavailable), which the caller
/// must not confuse with a column code above.
pub(crate) const READ_UNAVAILABLE: i64 = -4;

pub(super) fn wide_null_terminated(value: &str) -> Vec<u16> {
    let mut buffer: Vec<u16> = value.encode_utf16().collect();
    buffer.push(0);
    buffer
}

pub(super) fn first_row(services: &IWbemServices, query: &str) -> Option<IWbemClassObject> {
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
pub(super) fn all_rows(services: &IWbemServices, query: &str) -> Option<Vec<IWbemClassObject>> {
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

pub(super) fn read_bool(obj: &IWbemClassObject, property: &str) -> Option<bool> {
    with_value(obj, property, |value| bool::try_from(value).ok())
}

pub(super) fn read_u32(obj: &IWbemClassObject, property: &str) -> Option<u32> {
    with_value(obj, property, |value| u32::try_from(value).ok())
}

pub(super) fn read_str(obj: &IWbemClassObject, property: &str) -> Option<String> {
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
pub(super) fn read_nested(obj: &IWbemClassObject, property: &str) -> Option<IWbemClassObject> {
    with_value(obj, property, |value| {
        if value.vt() != VT_UNKNOWN {
            return None;
        }
        let unknown = unsafe { &value.Anonymous.Anonymous.Anonymous.punkVal };
        unknown.as_ref()?.cast::<IWbemClassObject>().ok()
    })
}

/// Escapes a value for a WQL string literal, rejecting control characters so a
/// hostile adapter name cannot forge extra query clauses.
pub(crate) fn wql_literal(value: &str) -> Option<String> {
    if value.is_empty() || value.len() > 1024 || value.chars().any(|ch| (ch as u32) < 0x20) {
        return None;
    }
    Some(format!("'{}'", value.replace('\'', "''")))
}

fn query_row(services: &IWbemServices, query: &str) -> Option<Option<IWbemClassObject>> {
    match all_rows(services, query)?.into_iter().next() {
        Some(row) => Some(Some(row)),
        None => Some(None),
    }
}

/// Runs one single-property query and reduces it to the column codes above.
/// Booleans collapse to 1/0 because the managed readers compared them as
/// booleans, while numeric properties keep whatever value the provider gave.
pub(super) fn column(services: &IWbemServices, query: &str, property: &str, boolean: bool) -> i64 {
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

pub(super) fn coded_bool(row: &IWbemClassObject, property: &str) -> i64 {
    read_bool(row, property).map_or(MISSING_PROPERTY, i64::from)
}

pub(super) fn state(value: Option<bool>) -> i64 {
    match value {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    }
}
