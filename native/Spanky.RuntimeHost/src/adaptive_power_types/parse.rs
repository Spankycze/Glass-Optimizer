use std::io;

use super::records::{ProcessTarget, RawProcessRow, ReducedSummary};

struct Cursor<'a> {
    bytes: &'a [u8],
    offset: usize,
}

impl<'a> Cursor<'a> {
    fn new(bytes: &'a [u8]) -> Self {
        Self { bytes, offset: 0 }
    }

    fn take(&mut self, length: usize) -> io::Result<&'a [u8]> {
        let end = self
            .offset
            .checked_add(length)
            .ok_or_else(invalid_summary)?;
        let value = self
            .bytes
            .get(self.offset..end)
            .ok_or_else(invalid_summary)?;
        self.offset = end;
        Ok(value)
    }

    fn u32(&mut self) -> io::Result<u32> {
        let bytes: [u8; 4] = self.take(4)?.try_into().map_err(|_| invalid_summary())?;
        Ok(u32::from_le_bytes(bytes))
    }

    fn i32(&mut self) -> io::Result<i32> {
        let bytes: [u8; 4] = self.take(4)?.try_into().map_err(|_| invalid_summary())?;
        Ok(i32::from_le_bytes(bytes))
    }

    fn i64(&mut self) -> io::Result<i64> {
        let bytes: [u8; 8] = self.take(8)?.try_into().map_err(|_| invalid_summary())?;
        Ok(i64::from_le_bytes(bytes))
    }

    fn f64(&mut self) -> io::Result<f64> {
        let bytes: [u8; 8] = self.take(8)?.try_into().map_err(|_| invalid_summary())?;
        Ok(f64::from_le_bytes(bytes))
    }

    fn string(&mut self) -> io::Result<String> {
        let length = self.u32()? as usize;
        let bytes = self.take(length)?;
        String::from_utf8(bytes.to_vec()).map_err(|_| invalid_summary())
    }
}

fn invalid_summary() -> io::Error {
    io::Error::new(
        io::ErrorKind::InvalidData,
        "NativeCore adaptive process summary APL2 je neplatná",
    )
}

pub(crate) fn parse_reduced_summary(bytes: &[u8]) -> io::Result<ReducedSummary> {
    let mut cursor = Cursor::new(bytes);
    if cursor.take(4)? != b"APL2" {
        return Err(invalid_summary());
    }
    let flags = cursor.u32()?;
    if flags & !15 != 0 {
        return Err(invalid_summary());
    }
    let process_count = cursor.i32()?;
    let thread_count = cursor.i32()?;
    let comparable_count = cursor.i32()?;
    let invalid_deltas = cursor.i32()?;
    let reused_names = cursor.i32()?;
    let native_names = cursor.i32()?;
    if process_count > 16 * 1024 * 1024
        || [
            thread_count,
            comparable_count,
            invalid_deltas,
            reused_names,
            native_names,
        ]
        .iter()
        .any(|value| *value < 0)
        || comparable_count > process_count
        || invalid_deltas > process_count
        || reused_names > process_count
        || native_names != process_count - reused_names
    {
        return Err(invalid_summary());
    }
    let total_percent = cursor.f64()?;
    let foreground_process = cursor.string()?;
    let top_process = cursor.string()?;
    let top_percent = cursor.f64()?;
    let duplicate_working_set_candidates = cursor.i32()?;
    let retained_length = cursor.u32()? as usize;
    if retained_length != (process_count as usize).div_ceil(8)
        || duplicate_working_set_candidates < 0
        || !total_percent.is_finite()
        || !(0.0..=100.0).contains(&total_percent)
        || !top_percent.is_finite()
        || !(0.0..=100.0).contains(&top_percent)
    {
        return Err(invalid_summary());
    }
    let retained = cursor.take(retained_length)?.to_vec();
    let mut targets = [ProcessTarget::default(); 7];
    for target in &mut targets {
        *target = ProcessTarget {
            instances: cursor.i32()?,
            pid: cursor.i32()?,
            flags: cursor.u32()?,
            working_set: cursor.i64()?,
            cpu_percent: cursor.f64()?,
        };
        let comparable = target.flags & 1 != 0;
        let cpu_present = target.flags & 4 != 0;
        if target.instances < 0
            || target.instances > process_count
            || target.flags & !7 != 0
            || target.working_set < 0
            || (target.instances == 1 && target.pid <= 0)
            || (target.instances != 1 && target.pid != 0)
            || (cpu_present
                && (target.instances != 1
                    || !comparable
                    || !target.cpu_percent.is_finite()
                    || !(0.0..=100.0).contains(&target.cpu_percent)))
            || (!cpu_present && target.instances == 1 && comparable)
        {
            return Err(invalid_summary());
        }
    }
    if cursor.offset != bytes.len() {
        return Err(invalid_summary());
    }
    Ok(ReducedSummary {
        flags,
        process_count,
        thread_count,
        comparable_count,
        total_percent,
        foreground_process,
        top_process,
        top_percent,
        retained,
        targets,
    })
}

pub(crate) fn parse_process_snapshot(text: &str) -> io::Result<Vec<RawProcessRow>> {
    let mut rows = Vec::new();
    for line in text.lines() {
        if line.is_empty() {
            continue;
        }
        let fields: Vec<&str> = line.split('\t').collect();
        if fields.len() != 7
            || fields[0].is_empty()
            || fields[0].contains('\r')
            || fields[0].contains('\n')
        {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "NativeCore process snapshot TSV je neplatná",
            ));
        }
        let parse = |value: &str| -> io::Result<u64> {
            value.parse::<u64>().map_err(|_| {
                io::Error::new(
                    io::ErrorKind::InvalidData,
                    "Neplatný čítač process snapshot",
                )
            })
        };
        let pid = fields[1].parse::<i32>().map_err(|_| {
            io::Error::new(io::ErrorKind::InvalidData, "Neplatné PID process snapshot")
        })?;
        let previous = fields[6].parse::<i64>().map_err(|_| {
            io::Error::new(io::ErrorKind::InvalidData, "Neplatné předchozí CPU okno")
        })?;
        let status = parse(fields[5])?;
        if fields[0].trim().is_empty()
            || pid <= 0
            || parse(fields[2])? > i64::MAX as u64
            || parse(fields[4])? > i32::MAX as u64
            || status > 7
            || previous < -1
            || (status & 4 != 0 && previous < 0)
        {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "Neplatný řádek process snapshot",
            ));
        }
        rows.push(RawProcessRow {
            name: fields[0].to_owned(),
            pid,
            working_set: i64::try_from(parse(fields[2])?)
                .map_err(|_| io::Error::new(io::ErrorKind::InvalidData, "Přetéká working set"))?,
            cpu_ticks: parse(fields[3])?,
            thread_count: i32::try_from(parse(fields[4])?)
                .map_err(|_| io::Error::new(io::ErrorKind::InvalidData, "Přetéká počet vláken"))?,
            status: status as u32,
            previous_cpu_ticks: previous,
        });
    }
    Ok(rows)
}
