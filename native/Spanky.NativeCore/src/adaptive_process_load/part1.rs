use super::*;
use super::part2::*;

impl AdaptiveProcessLoadAccumulator {
    pub(crate) fn new(
        elapsed_seconds: f64,
        logical_processors: i32,
        foreground_pid: i32,
    ) -> Result<Self, ()> {
        if !elapsed_seconds.is_finite()
            || elapsed_seconds <= 0.0
            || logical_processors <= 0
            || foreground_pid < 0
        {
            return Err(());
        }
        Ok(Self {
            result: Reduction::default(),
            known_game_name: Vec::new(),
            elapsed_seconds,
            logical_processors,
            foreground_pid,
        })
    }

    pub(crate) fn is_empty(&self) -> bool {
        self.result.process_count == 0
    }

    pub(crate) fn push(&mut self, row: AdaptiveProcessLoadRow<'_>) -> Result<(), ()> {
        if !row_is_valid(&row) {
            return Err(());
        }
        let row_index = self.result.process_count;
        self.result.process_count += 1;
        self.result.thread_count = self.result.thread_count.saturating_add(row.thread_count);
        let (cpu_known, current_ticks) = cpu_ticks(&row);
        let previously_seen = row.previous_ticks >= 0;
        let comparable = has_comparable_counter(
            cpu_known,
            previously_seen,
            row.previous_ticks,
            current_ticks,
            self.elapsed_seconds,
            self.logical_processors,
        );
        count_comparable(&mut self.result, comparable, cpu_known && previously_seen);
        count_reuse(&mut self.result, row.status & 4 != 0);
        retain_bit(&mut self.result, row_index, cpu_known);
        if self.foreground_pid != 0 && row.pid == self.foreground_pid {
            record_foreground(&mut self.result, row.name, comparable);
        }
        self.remember_game_name(row.name);
        let target_index = target_index(row.name);
        record_target(&mut self.result, &row, target_index, comparable);
        if comparable {
            record_cpu(
                &mut self.result,
                row.name,
                current_ticks - row.previous_ticks,
                target_index,
            );
        }
        Ok(())
    }

    pub(super) fn remember_game_name(&mut self, name: &str) {
        self.known_game_name.clear();
        self.known_game_name.extend(name.encode_utf16());
        if known_game_units(&self.known_game_name) {
            self.result.game_active = true;
        }
    }

    pub(super) fn finalize(&mut self) {
        self.result.duplicate_working_set_candidates = self
            .result
            .targets
            .iter()
            .filter(|target| target.instances > 1)
            .map(|target| target.instances)
            .sum();
        self.result.representative_coverage = representative_foreground_coverage(
            self.result.comparable_count,
            self.result.process_count,
            self.result.foreground_comparable,
        );
    }

    pub(super) fn into_reduction(mut self) -> Reduction {
        self.finalize();
        self.result
    }

    pub(crate) fn write_summary(&mut self) -> Result<Vec<u8>, ()> {
        self.finalize();
        write_summary(&self.result, self.elapsed_seconds, self.logical_processors)
    }
}

pub(super) fn name_is_invalid(name: &str) -> bool {
    is_cs_whitespace_str(name) || name.contains('\r') || name.contains('\n') || name.contains('\t')
}

pub(super) fn numbers_are_invalid(row: &AdaptiveProcessLoadRow<'_>) -> bool {
    row.pid <= 0
        || row.working_set < 0
        || row.thread_count < 0
        || row.status & !7 != 0
        || row.previous_ticks < -1
        || row.status & 4 != 0 && row.previous_ticks < 0
}

pub(super) fn row_is_valid(row: &AdaptiveProcessLoadRow<'_>) -> bool {
    !name_is_invalid(row.name) && !numbers_are_invalid(row)
}

pub(super) fn cpu_ticks(row: &AdaptiveProcessLoadRow<'_>) -> (bool, i64) {
    let known = row.status & 2 != 0 && row.cpu_ticks <= i64::MAX as u64;
    (known, if known { row.cpu_ticks as i64 } else { 0 })
}

pub(super) fn count_comparable(result: &mut Reduction, comparable: bool, seen_before: bool) {
    if comparable {
        result.comparable_count += 1;
    } else if seen_before {
        result.invalid_deltas += 1;
    }
}

pub(super) fn count_reuse(result: &mut Reduction, reused: bool) {
    if reused {
        result.reused_names += 1;
    } else {
        result.native_names += 1;
    }
}

pub(super) fn retain_bit(result: &mut Reduction, row_index: usize, cpu_known: bool) {
    if row_index.is_multiple_of(8) {
        result.retained.push(0);
    }
    if cpu_known {
        result.retained[row_index / 8] |= 1 << (row_index % 8);
    }
}

pub(super) fn record_foreground(result: &mut Reduction, name: &str, comparable: bool) {
    result.foreground_found = true;
    result.foreground_comparable = comparable;
    result.foreground_process.clear();
    result.foreground_process.push_str(name);
}

pub(super) fn record_target(
    result: &mut Reduction,
    row: &AdaptiveProcessLoadRow<'_>,
    target_index: Option<usize>,
    comparable: bool,
) {
    let Some(index) = target_index else {
        return;
    };
    let first_instance = result.targets[index].instances == 0;
    let target = &mut result.targets[index];
    target.instances += 1;
    target.pid = row.pid;
    target.comparable = comparable;
    target.working_set = if first_instance { row.working_set } else { 0 };
    target.working_set_readable = first_instance && row.status & 1 != 0;
    target.memory_target = first_instance;
}

pub(super) fn record_cpu(result: &mut Reduction, name: &str, ticks_delta: i64, target_index: Option<usize>) {
    let delta = ticks_delta as f64 / 10_000_000.0;
    if delta <= 0.0 {
        return;
    }
    result.total_cpu_seconds += delta;
    if let Some(index) = target_index {
        result.targets[index].cpu_seconds += delta;
    }
    if delta > result.top_cpu_seconds {
        result.top_cpu_seconds = delta;
        result.top_process.clear();
        result.top_process.push_str(name);
    }
}

pub(super) fn target_index(name: &str) -> Option<usize> {
    TARGET_NAMES
        .iter()
        .position(|expected| ordinal_eq(name, expected))
}

pub(super) fn parse_row(line: &str) -> Option<AdaptiveProcessLoadRow<'_>> {
    let mut fields = line.split('\t');
    let name = fields.next()?;
    let pid = fields.next()?.parse::<i32>().ok()?;
    let working_set = fields.next()?.parse::<i64>().ok()?;
    let cpu_ticks = fields.next()?.parse::<u64>().ok()?;
    let thread_count = fields.next()?.parse::<i32>().ok()?;
    let status = fields.next()?.parse::<u32>().ok()?;
    let previous_ticks = fields.next()?.parse::<i64>().ok()?;
    if fields.next().is_some() {
        return None;
    }
    Some(AdaptiveProcessLoadRow {
        name,
        pid,
        working_set,
        cpu_ticks,
        thread_count,
        status,
        previous_ticks,
    })
}
