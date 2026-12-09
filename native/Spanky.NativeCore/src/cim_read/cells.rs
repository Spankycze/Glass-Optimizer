//! Cell encoding for the tab-delimited ABI.
//!
//! One CIM property can hold a single value or a provider-owned array, so both
//! shapes are reduced here to the string list the managed caller built from it,
//! and every value is folded so a stored separator cannot break the ABI.

use windows::core::{BSTR, PCWSTR};
use windows::Win32::System::Com::SAFEARRAY;
use windows::Win32::System::Ole::{
    SafeArrayAccessData, SafeArrayGetDim, SafeArrayGetLBound, SafeArrayGetUBound,
    SafeArrayUnaccessData,
};
use windows::Win32::System::Variant::{
    VariantClear, VARIANT, VT_ARRAY, VT_BSTR, VT_NULL, VT_VECTOR,
};
use windows::Win32::System::Wmi::IWbemClassObject;

use super::queries::wide_null_terminated;

/// Separates the several values one CIM property can hold inside a single TSV
/// cell. It is a control character, so `clean` folds any that a provider stored
/// into a value instead.
const CELL_SEPARATOR: char = '\u{1f}';
/// Above this many values in one property the answer is treated as broken; the
/// callers only ever map driver option lists, which are a few dozen entries.
const CELL_LIMIT: usize = 4096;

/// Keeps the tab-delimited ABI unambiguous whatever a provider decides to store.
/// `CELL_SEPARATOR` is folded too, because the managed side splits on it.
pub(super) fn clean(value: &str) -> String {
    value.replace(['\t', '\r', '\n', CELL_SEPARATOR], " ")
}

pub(super) fn join_cells(values: &[String]) -> String {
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
pub(super) fn read_cells(obj: &IWbemClassObject, property: &str) -> Option<Vec<String>> {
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
