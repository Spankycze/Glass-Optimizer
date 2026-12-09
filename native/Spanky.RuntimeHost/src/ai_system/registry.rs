use std::collections::{HashMap, HashSet};
use std::io;

use crate::ai_system_win32::ServiceRegistryRow;

use super::util::invalid;

pub(super) fn read_utf8_snapshot(
    mut read: impl FnMut(*mut u8, usize) -> isize,
    maximum: usize,
) -> io::Result<Vec<u8>> {
    let mut capacity = 4096_usize;
    for _ in 0..2 {
        if capacity == 0 || capacity > maximum {
            return Err(invalid("Native snapshot překročil povolenou velikost"));
        }
        let mut buffer = vec![0_u8; capacity];
        let written = read(buffer.as_mut_ptr(), capacity);
        if written < -1 {
            capacity = written.unsigned_abs();
            continue;
        }
        if written < 0 {
            return Err(invalid("Native snapshot nemá verdikt"));
        }
        let length =
            usize::try_from(written).map_err(|_| invalid("Native snapshot má chybnou délku"))?;
        if length > capacity {
            return Err(invalid("Native snapshot překročil buffer"));
        }
        let text = std::str::from_utf8(&buffer[..length])
            .map_err(|error| invalid(format!("Native snapshot není UTF-8: {error}")))?;
        return Ok(text.as_bytes().to_vec());
    }
    Err(invalid("Native snapshot se nevešel do dvou pokusů"))
}

pub(super) fn parse_service_registry(
    expected_name: &str,
    payload: &[u8],
) -> io::Result<ServiceRegistryRow> {
    let text = std::str::from_utf8(payload)
        .map_err(|error| invalid(format!("Service registry payload není UTF-8: {error}")))?;
    if !text.ends_with('\n') || text.bytes().filter(|byte| *byte == b'\n').count() != 1 {
        return Err(invalid("Service registry payload nemá přesně jeden řádek"));
    }
    let cells: Vec<&str> = text[..text.len() - 1].split('\t').collect();
    if cells.len() != 6 || cells[0] != expected_name {
        return Err(invalid("Service registry payload má neplatnou identitu"));
    }
    Ok(ServiceRegistryRow {
        name: cells[0].to_string(),
        image_path: decode_registry_cell(cells[1])?,
        service_type: decode_registry_number(cells[2])?,
        // Registry DWORDs are unsigned, so a value above 2^31 is legal content
        // rather than a malformed row. Reading `Start` straight into an i32
        // refused it and lost the whole row, so the number is parsed as the
        // producer wrote it and then reinterpreted the way Win32 hands a
        // DWORD to a caller expecting a signed LONG.
        start: decode_registry_number::<u32>(cells[3])?.map(|value| value as i32),
        enum_count: decode_registry_number(cells[4])?,
        service_dll: decode_registry_cell(cells[5])?,
    })
}

pub(super) fn decode_registry_cell(cell: &str) -> io::Result<Option<String>> {
    if cell == "-" {
        return Ok(None);
    }
    if cell == "~" {
        return Ok(Some(String::new()));
    }
    // This export marks an escaped value with exactly one leading caret and
    // otherwise writes the text as it is, because the producer already folds
    // tab, CR and LF into spaces. Treating a caret anywhere else as an escape
    // code rejected every path that legitimately contains one and, worse,
    // rewrote a literal "^I" inside a real ImagePath into a tab.
    if let Some(rest) = cell.strip_prefix('^') {
        if rest.is_empty() {
            return Err(invalid("Service registry payload má osamělý escape"));
        }
        return Ok(Some(rest.to_string()));
    }
    if cell.contains(['\t', '\r', '\n']) {
        return Err(invalid("Service registry payload má nestištěný znak"));
    }
    Ok(Some(cell.to_string()))
}

pub(super) fn decode_registry_number<T: std::str::FromStr>(cell: &str) -> io::Result<Option<T>> {
    if cell == "-" {
        return Ok(None);
    }
    cell.parse::<T>()
        .map(Some)
        .map_err(|_| invalid("Service registry payload má neplatné číslo"))
}

pub(super) fn parse_service_dependents(payload: &[u8]) -> io::Result<Vec<u32>> {
    let text = std::str::from_utf8(payload)
        .map_err(|error| invalid(format!("Service dependents payload není UTF-8: {error}")))?;
    if text.is_empty() {
        return Ok(Vec::new());
    }
    if !text.ends_with('\n') {
        return Err(invalid("Service dependents payload nemá ukončení řádku"));
    }
    let mut seen = HashSet::new();
    let mut states = Vec::new();
    for line in text.lines() {
        let Some((name, state)) = line.rsplit_once('\t') else {
            return Err(invalid("Service dependents payload má neplatný řádek"));
        };
        if name.is_empty()
            || name.contains(['\r', '\n', '\t'])
            || !seen.insert(name.to_ascii_lowercase())
        {
            return Err(invalid(
                "Service dependents payload má duplicitní nebo neplatný název",
            ));
        }
        let state = state
            .parse::<u32>()
            .map_err(|_| invalid("Service dependents payload má neplatný stav"))?;
        if !(1..=7).contains(&state) {
            return Err(invalid("Service dependents payload má neznámý stav"));
        }
        states.push(state);
    }
    Ok(states)
}

pub(super) fn parse_service_status_snapshot(payload: &[u8]) -> io::Result<HashMap<String, u32>> {
    let text = std::str::from_utf8(payload)
        .map_err(|error| invalid(format!("Service status snapshot není UTF-8: {error}")))?;
    let mut map = HashMap::new();
    for line in text.lines() {
        if line.is_empty() {
            continue;
        }
        let Some((name, state_text)) = line.split_once('\t') else {
            return Err(invalid("Service status snapshot má poškozený řádek"));
        };
        let state = state_text
            .parse::<u32>()
            .map_err(|_| invalid("Service status snapshot má neplatný stav"))?;
        map.insert(name.to_ascii_lowercase(), state);
    }
    Ok(map)
}
