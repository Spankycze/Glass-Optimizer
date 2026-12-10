use super::*;
use super::part2::*;

impl Default for WorkingSetCache {
    fn default() -> Self {
        Self {
            entries: [None; MEMORY_TARGET_COUNT],
            last_refresh_utc: DotNetDateTime::MIN_VALUE,
        }
    }
}

impl WorkingSetCache {
    pub(super) fn should_refresh(&self, now: DotNetDateTime) -> bool {
        self.last_refresh_utc == DotNetDateTime::MIN_VALUE
            || now < self.last_refresh_utc
            || now.ticks() as i128 - self.last_refresh_utc.ticks() as i128
                >= WORKING_SET_REFRESH_TICKS as i128
    }
}

impl AdaptiveProcessSampler {

    pub(crate) fn new(native: Arc<NativeCore>) -> io::Result<Self> {
        let history = native.create_process_cpu_history()?;
        let frequency = qpc_frequency()?;
        Ok(Self {
            native,
            history,
            frequency,
            previous_timestamp: 0,
            last_process_sample_utc: DotNetDateTime::MIN_VALUE,
            name_refresh_cycle: 0,
            working_sets: WorkingSetCache::default(),
        })
    }

    pub(crate) fn sample(
        &mut self,
        foreground_pid: i32,
        cancellation: &CancellationToken,
    ) -> io::Result<ProcessSample> {
        ensure_active(cancellation)?;
        let now = DotNetDateTime::utc_now();
        let sample_timestamp = qpc_now()?;
        let logical = i32::try_from(std::thread::available_parallelism()?.get())
            .map_err(|_| io::Error::other("Počet logických CPU se nevešel do i32"))?;
        let comparable_window = self.native.adaptive_cpu_window_comparable(
            self.previous_timestamp,
            sample_timestamp,
            self.frequency,
        )?;
        let elapsed = self.native.adaptive_cpu_window_seconds(
            self.previous_timestamp,
            sample_timestamp,
            self.frequency,
        )?;
        let refresh_names = self.next_name_refresh();
        let refresh_working_sets = self.working_sets.should_refresh(now);
        let mut snapshot_attempted = false;

        let result = (|| -> io::Result<(ProcessSample, WorkingSetCache)> {
            ensure_active(cancellation)?;
            snapshot_attempted = true;
            if let Ok((summary, preparation_id)) = self.history.summary(
                comparable_window,
                refresh_names,
                foreground_pid,
                elapsed,
                logical,
            ) {
                let mut sample = sample_from_summary(&summary, foreground_pid);
                let mut next_cache = self.working_sets.clone();
                let observed = apply_working_sets(
                    &mut sample,
                    &mut next_cache,
                    refresh_working_sets,
                    self.previous_timestamp,
                    sample_timestamp,
                    now,
                );
                sample.working_set_observed_utc = observed.then_some(now);
                ensure_active(cancellation)?;
                if self
                    .history
                    .commit(preparation_id, &summary.retained, summary.process_count)
                    .is_ok()
                {
                    return Ok((sample, next_cache));
                }
            }

            // Summary i jeho commit musí vést ke skutečnému raw fallbacku,
            // nikoli k prázdné nebo vymyšlené CPU hodnotě.
            ensure_active(cancellation)?;
            let (rows, preparation_id) =
                self.history
                    .snapshot(comparable_window, refresh_names, foreground_pid)?;
            let (mut sample, retained) = self.sample_from_rows(
                &rows,
                comparable_window,
                elapsed,
                logical,
                foreground_pid,
                cancellation,
            )?;
            let mut next_cache = self.working_sets.clone();
            let observed = apply_working_sets(
                &mut sample,
                &mut next_cache,
                refresh_working_sets,
                self.previous_timestamp,
                sample_timestamp,
                now,
            );
            sample.working_set_observed_utc = observed.then_some(now);
            ensure_active(cancellation)?;
            self.history.commit(
                preparation_id,
                &retained,
                i32::try_from(rows.len())
                    .map_err(|_| io::Error::other("Počet procesů se nevešel do i32"))?,
            )?;
            Ok((sample, next_cache))
        })();

        match result {
            Ok((sample, working_sets)) => {
                self.working_sets = working_sets;
                self.previous_timestamp = sample_timestamp;
                self.last_process_sample_utc = if comparable_window && sample.comparable_count > 0 {
                    now
                } else {
                    DotNetDateTime::MIN_VALUE
                };
                Ok(sample)
            }
            Err(error) => {
                if snapshot_attempted {
                    self.reset_after_failure(sample_timestamp);
                }
                Err(error)
            }
        }
    }

    pub(crate) fn last_process_sample_utc(&self) -> DotNetDateTime {
        self.last_process_sample_utc
    }

    pub(super) fn next_name_refresh(&mut self) -> bool {
        self.name_refresh_cycle = self.name_refresh_cycle.wrapping_add(1);
        self.name_refresh_cycle & 3 == 0
    }

    pub(super) fn reset_history(&mut self) {
        if self.history.reset().is_err() {
            // Pokud native reset selže, nahraď poškozenou instanci novou RAII
            // historií. Selže i vytvoření, další sample selže fail-closed.
            if let Ok(history) = self.native.create_process_cpu_history() {
                self.history = history;
            }
        }
    }

    pub(super) fn reset_after_failure(&mut self, sample_timestamp: i64) {
        self.reset_history();
        self.previous_timestamp = sample_timestamp;
        self.last_process_sample_utc = DotNetDateTime::MIN_VALUE;
        self.working_sets = WorkingSetCache::default();
    }
}
