use super::*;

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(crate) enum ValueRead {
    Absent,
    Present(bool),
    PresentOther,
    Error,
}

/// True for the units `char.IsWhiteSpace` trims for the managed parse: tab,
/// line feed, vertical tab, form feed, carriage return and space.
pub(crate) fn is_parse_padding(unit: u16) -> bool {
    matches!(unit, 9..=13 | 32)
}

/// The units without their leading and trailing padding.
pub(crate) fn trimmed_units(mut units: &[u16]) -> &[u16] {
    while let Some((&first, rest)) = units.split_first() {
        if !is_parse_padding(first) {
            break;
        }
        units = rest;
    }
    while let Some((&last, rest)) = units.split_last() {
        if !is_parse_padding(last) {
            break;
        }
        units = rest;
    }
    units
}

/// The number's sign and the digits behind it. A text without a sign is a
/// positive number, which is what the managed parse assumes.
pub(crate) fn split_sign(units: &[u16]) -> (bool, &[u16]) {
    match units.split_first() {
        Some((&unit, rest)) if unit == b'-' as u16 => (true, rest),
        Some((&unit, rest)) if unit == b'+' as u16 => (false, rest),
        _ => (false, units),
    }
}

/// The digits read as a magnitude; a unit that is not a digit, or a magnitude
/// that runs past `i64`, refuses the text.
pub(crate) fn magnitude_of(digits: &[u16]) -> Option<i64> {
    let mut magnitude = 0i64;
    for &unit in digits {
        if !(b'0' as u16..=b'9' as u16).contains(&unit) {
            return None;
        }
        magnitude = magnitude
            .checked_mul(10)?
            .checked_add((unit - b'0' as u16) as i64)?;
    }
    Some(magnitude)
}

/// The magnitude as the managed answer, or `None` when it does not fit `i32`.
/// The negative limit is one past the positive one, and exactly that magnitude
/// is `i32::MIN`, which has no positive spelling.
pub(crate) fn to_i32(negative: bool, magnitude: i64) -> Option<i32> {
    let limit = if negative {
        i32::MAX as i64 + 1
    } else {
        i32::MAX as i64
    };
    if magnitude > limit {
        return None;
    }
    if !negative {
        return Some(magnitude as i32);
    }
    if magnitude == limit {
        return Some(i32::MIN);
    }
    Some(-(magnitude as i32))
}

pub(crate) fn parse_i32_units(units: &[u16]) -> Option<i32> {
    let (negative, digits) = split_sign(trimmed_units(units));
    if digits.is_empty() {
        return None;
    }
    to_i32(negative, magnitude_of(digits)?)
}

/// What one query produced: the value's bytes, or the reason there are none.
enum ValueBytes {
    Data(Vec<u8>),
    Absent,
    /// The value asked for more room but its size is unusable, so only the type
    /// can answer.
    Unsized,
    Error,
}

/// The three registry values of one device instance, read one at a time.
pub(crate) fn read_nonzero(key: &Key, name: &[u16]) -> ValueRead {
    let mut kind = REG_VALUE_TYPE::default();
    // SAFETY: `key` is live and every buffer below is a local with the length
    // passed beside it.
    match unsafe { query_value(key, name, &mut kind) } {
        ValueBytes::Absent => ValueRead::Absent,
        ValueBytes::Error => ValueRead::Error,
        ValueBytes::Unsized => unsized_answer(kind),
        ValueBytes::Data(data) => classify_value(kind, &data),
    }
}

/// Reads one value with eight inline bytes and retries into the heap when the
/// value does not fit.
///
/// # Safety
/// `key` must be a live key handle; `name` must be NUL-terminated.
unsafe fn query_value(key: &Key, name: &[u16], kind: &mut REG_VALUE_TYPE) -> ValueBytes {
    let mut inline = [0u8; 8];
    let mut bytes = inline.len() as u32;
    let status = query_into(key, name, kind, &mut inline, &mut bytes);
    if status == ERROR_FILE_NOT_FOUND {
        return ValueBytes::Absent;
    }
    if status == ERROR_SUCCESS {
        let taken = (bytes as usize).min(inline.len());
        return ValueBytes::Data(inline[..taken].to_vec());
    }
    if status != ERROR_MORE_DATA {
        return ValueBytes::Error;
    }
    // The failed query still reported the size the value needs.
    let needed = bytes as usize;
    if needed == 0 || needed > MAX_VALUE_BYTES {
        return ValueBytes::Unsized;
    }
    let mut heap = vec![0u8; needed];
    bytes = needed as u32;
    let status = query_into(key, name, kind, &mut heap, &mut bytes);
    let taken = (bytes as usize).min(heap.len());
    heap.truncate(taken);
    match status {
        ERROR_FILE_NOT_FOUND => ValueBytes::Absent,
        ERROR_SUCCESS => ValueBytes::Data(heap),
        _ => ValueBytes::Error,
    }
}

/// One `RegQueryValueExW` into the caller's buffer.
///
/// # Safety
/// `key` must be a live key handle and `buffer` must hold `*bytes` writable
/// bytes; `name` must be NUL-terminated.
unsafe fn query_into(
    key: &Key,
    name: &[u16],
    kind: &mut REG_VALUE_TYPE,
    buffer: &mut [u8],
    bytes: &mut u32,
) -> WIN32_ERROR {
    RegQueryValueExW(
        key.0,
        PCWSTR(name.as_ptr()),
        None,
        Some(kind),
        Some(buffer.as_mut_ptr()),
        Some(bytes),
    )
}

/// A value whose reported size is unusable still counts as present for the two
/// string kinds, which is what the managed reader answers.
pub(crate) fn unsized_answer(kind: REG_VALUE_TYPE) -> ValueRead {
    if matches!(kind.0, 1 | 2) {
        ValueRead::PresentOther
    } else {
        ValueRead::Error
    }
}

/// The value's answer from its registry type and its bytes.
pub(crate) fn classify_value(kind: REG_VALUE_TYPE, data: &[u8]) -> ValueRead {
    match kind.0 {
        4 if data.len() == 4 => {
            ValueRead::Present(u32::from_le_bytes(data.try_into().unwrap_or([0; 4])) != 0)
        }
        11 if data.len() == 8 => {
            let value = i64::from_le_bytes(data.try_into().unwrap_or([0; 8]));
            if !(i32::MIN as i64..=i32::MAX as i64).contains(&value) {
                ValueRead::PresentOther
            } else {
                ValueRead::Present(value != 0)
            }
        }
        1 | 2 if data.len().is_multiple_of(2) => {
            let mut units: Vec<u16> = data
                .as_chunks::<2>()
                .0
                .iter()
                .map(|pair| u16::from_le_bytes(*pair))
                .collect();
            if units.last() == Some(&0) {
                units.pop();
            }
            parse_i32_units(&units)
                .map(|value| ValueRead::Present(value != 0))
                .unwrap_or(ValueRead::PresentOther)
        }
        4 | 11 => ValueRead::Error,
        _ => ValueRead::PresentOther,
    }
}

/// What one device instance's three values add up to: whether any of them is
/// present at all, and whether any of them is non-zero.
#[derive(Clone, Copy, Default)]
pub(crate) struct InstanceCounts {
    pub(crate) any: bool,
    pub(crate) enabled: bool,
}

/// The sweep's totals: devices that carry any value, and how many of those have
/// at least one value that is not zero.
#[derive(Default)]
pub(crate) struct Totals {
    pub(crate) devices: u32,
    pub(crate) enabled: u32,
}

impl Totals {
    pub(crate) fn add(&mut self, instance: InstanceCounts) {
        if !instance.any {
            return;
        }
        self.devices += 1;
        if instance.enabled {
            self.enabled += 1;
        }
    }
}

/// One instance's values as one aggregate. `None` refuses the answer: a value
/// that exists but cannot be read makes the count untrustworthy.
fn instance_counts(parameters: &Key) -> Option<InstanceCounts> {
    let mut counts = InstanceCounts::default();
    for value_name in VALUE_NAMES {
        let name = wide_small::<64>(value_name)?;
        match read_nonzero(parameters, &name) {
            ValueRead::Absent => {}
            ValueRead::Present(false) | ValueRead::PresentOther => counts.any = true,
            ValueRead::Present(true) => {
                counts.any = true;
                counts.enabled = true;
            }
            ValueRead::Error => return None,
        }
    }
    Some(counts)
}

/// One root of the sweep: `Some(None)` when this Windows does not carry the root,
/// which is not a failure, and `None` when the run has to refuse the answer.
fn open_count_root(root: &str) -> Option<Option<Key>> {
    let path = wide_small::<128>(root)?;
    match open(HKEY_LOCAL_MACHINE, &path) {
        Ok(key) => Some(Some(key)),
        Err(error) if is_not_found(error) => Some(None),
        Err(_) => None,
    }
}

/// A key the enumeration just listed; one that vanished in between is skipped.
fn open_listed(parent: &Key, subkey_nul: &[u16]) -> Option<Option<Key>> {
    match open(parent.0, subkey_nul) {
        Ok(key) => Some(Some(key)),
        Err(error) if is_not_found(error) => Some(None),
        Err(_) => None,
    }
}

/// The `Device Parameters` path of one instance. A path that cannot fit the fixed
/// buffer refuses the whole answer; an empty instance name has nothing to open.
pub(crate) fn device_parameters_path(instance_nul: &[u16]) -> Option<Option<([u16; 600], usize)>> {
    let count = instance_nul.len().saturating_sub(1);
    if count + SUFFIX.len() > 600 {
        return None;
    }
    Some(build_device_parameters_path(instance_nul))
}

/// The three values of one instance, counted when the key can be read at all.
/// A key that is absent or refused only means this instance has nothing to add.
fn count_instance(device_key: &Key, totals: &mut Totals) -> Option<()> {
    enum_subkeys(device_key.0, |instance| {
        let Some(path) = device_parameters_path(instance)? else {
            return Some(());
        };
        let (path, length) = path;
        let Ok(parameters) = open(device_key.0, &path[..length]) else {
            return Some(());
        };
        let Some(counts) = instance_counts(&parameters) else {
            return Some(());
        };
        totals.add(counts);
        Some(())
    })
}

pub(crate) fn counts() -> Option<(u32, u32)> {
    let mut totals = Totals::default();
    for root in ROOTS {
        let Some(root_key) = open_count_root(root)? else {
            continue;
        };
        enum_subkeys(root_key.0, |device| {
            let Some(device_key) = open_listed(&root_key, device)? else {
                return Some(());
            };
            count_instance(&device_key, &mut totals)
        })?;
    }
    Some((totals.devices, totals.enabled))
}
