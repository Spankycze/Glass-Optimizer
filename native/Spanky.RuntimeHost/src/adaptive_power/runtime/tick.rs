use super::foreground::*;
use super::metrics::*;
use super::*;

impl AdaptivePowerRuntimeService {
    #[expect(
        clippy::too_many_arguments,
        reason = "Vstupy odpovídají jednomu FanAgent ticku."
    )]
    pub(crate) fn tick(
        &mut self,
        telemetry: &CpuTelemetrySample,
        fan_rpms: Option<[i32; lianli_hid::PHYSICAL_FAN_CHANNELS]>,
        auto65_enabled: bool,
        ai_smart_enabled: bool,
        smoothness_allows_experiment: bool,
        ai_decision: &AiSmartRuntimeDecision,
        cancellation: &CancellationToken,
    ) -> io::Result<()> {
        cancellation
            .run(|| ())
            .map_err(|_| io::Error::new(io::ErrorKind::Interrupted, Cancelled))?;
        let previous_cpu_load_known = self.cpu_load_known;
        self.cpu_load_known = false;
        self.current_config = None;

        let snapshot_now = DotNetDateTime::utc_now();
        let user_input_idle = self.user_input_idle();
        let scan_interval = self.native.adaptive_scan_interval(
            self.workload.ordinal(),
            self.game_active,
            telemetry.load_percent,
            self.workload == AiWorkloadClass::Idle && user_input_idle,
        )?;
        let foreground = foreground_identity(&self.native);
        let had_process_baseline = self.last_process_sample_utc != DotNetDateTime::MIN_VALUE;
        let reuse = self.native.adaptive_can_reuse(
            self.last_process_sample_utc.ticks(),
            snapshot_now.ticks(),
            i64::from(scan_interval) * TICKS_PER_SECOND,
            self.cached_process_sample.foreground_pid,
            foreground.process_id,
            self.last_sampled_foreground.window != 0,
            self.last_sampled_foreground.window,
            foreground.window,
        )?;
        let process_sample = if reuse {
            self.sample_metrics.cache_reuses = self.sample_metrics.cache_reuses.saturating_add(1);
            self.cached_process_sample.clone()
        } else {
            let sample =
                self.sample_process_load(foreground.process_id, snapshot_now, cancellation)?;
            let after = foreground_identity(&self.native);
            if !self
                .native
                .adaptive_same_foreground(
                    foreground.window,
                    foreground.process_id,
                    after.window,
                    after.process_id,
                )
                .unwrap_or(false)
            {
                self.last_sampled_foreground = ForegroundIdentity::default();
                self.workload = AiWorkloadClass::Unknown;
                return Ok(());
            }
            self.last_sampled_foreground = foreground;
            sample
        };
        self.cached_process_sample = process_sample.clone();

        if !had_process_baseline {
            if let Some(stabilizer) = self.stabilizer.as_mut() {
                let _ = stabilizer.reset();
            }
        }
        let selected = self.native.select_cpu_load(
            telemetry.load_percent,
            process_sample.total_percent,
            process_sample.representative_coverage,
        )?;
        let (cpu_load_known, raw_load, current_source) = match selected {
            Some((raw, source)) => (true, raw, source),
            None => (false, 0.0, AiCpuLoadSource::Unknown),
        };
        if cpu_load_known {
            self.smoothed_load = self.native.smooth_cpu_load(
                self.smoothed_load,
                raw_load,
                self.load_initialized,
                self.last_cpu_load_source,
                current_source,
            )?;
            self.load_initialized = true;
        } else {
            self.load_initialized = false;
            if let Some(stabilizer) = self.stabilizer.as_mut() {
                let _ = stabilizer.reset();
            }
        }
        self.last_cpu_load_source = current_source;
        let load = if cpu_load_known {
            self.smoothed_load.clamp(0.0, 100.0)
        } else {
            f64::NAN
        };
        if !cpu_load_known {
            self.last_blocker = "CPU evidence unavailable".to_owned();
        } else if process_sample.top_process.trim().is_empty() {
            self.last_blocker = "none".to_owned();
        } else if !reuse || !previous_cpu_load_known {
            self.last_blocker = format!(
                "{} {:.1}%",
                process_sample.top_process, process_sample.top_percent
            );
        }

        let hardware_cpu_trusted = telemetry
            .load_percent
            .is_some_and(|value| self.native.cpu_load_valid(value).unwrap_or(false));
        let real_idle = hardware_cpu_trusted
            && cpu_load_known
            && self
                .native
                .adaptive_idle_is_real(load, user_input_idle)
                .unwrap_or(false);
        let observed_workload = if cpu_load_known {
            self.native.classify_workload(
                process_sample.game_active,
                real_idle,
                Some(&process_sample.foreground_process),
                Some(&process_sample.top_process),
                process_sample.top_percent,
                load,
            )?
        } else {
            AiWorkloadClass::Unknown
        };
        let workload = if cpu_load_known {
            self.stabilizer
                .as_mut()
                .and_then(|stabilizer| {
                    stabilizer
                        .update_distinct(
                            observed_workload.ordinal(),
                            self.last_process_sample_utc.ticks(),
                        )
                        .ok()
                })
                .and_then(|snapshot| AiWorkloadClass::from_ordinal(snapshot.stable))
                .unwrap_or(AiWorkloadClass::Unknown)
        } else {
            AiWorkloadClass::Unknown
        };

        self.game_active = process_sample.game_active;
        self.real_idle = real_idle;
        if cpu_load_known {
            self.load_percent = load;
        }
        self.cpu_load_known = cpu_load_known;
        self.workload = workload;

        let config = load_config().sanitize();
        let power_managed = config.enabled && config.power_plan_enabled;
        self.current_config = Some(config);
        if !power_managed {
            let now = DotNetDateTime::utc_now();
            if self.native.power_wall_clock_due(
                now.ticks(),
                self.last_disabled_restore_utc.ticks(),
                STATUS_RETRY_TICKS,
                self.was_power_managed,
            )? {
                restore_all(&self.native, cancellation)?;
                self.last_disabled_restore_utc = now;
            }
            self.was_power_managed = false;
            self.power_state = PowerModeState::default();
            self.mode = RuntimeMode::Unknown;
            self.last_apply_stamp = 0;
            self.last_mode_transition_utc = DotNetDateTime::MIN_VALUE;
            self.last_mode_transition_stamp = 0;
            self.last_idle_exit_utc = DotNetDateTime::MIN_VALUE;
            self.last_base_heal_stamp = 0;
        } else {
            self.was_power_managed = true;
            self.last_disabled_restore_utc = DotNetDateTime::MIN_VALUE;
        }
        if !cpu_load_known {
            return Ok(());
        }

        let desired = if power_managed {
            self.choose_mode(
                load,
                raw_load,
                real_idle,
                user_input_idle,
                process_sample.game_active,
                ai_smart_enabled,
                ai_decision,
                telemetry.package_power_w,
                telemetry.effective_clock_mhz,
                workload,
            )?
        } else {
            RuntimeMode::Unknown
        };
        let now_stamp = qpc_now()?;
        // QPC frekvence se brala jednou v `new()` a `unwrap_or(0)` z dočasného
        // selhání udělal trvalý stav: `power_refresh_due` s frekvencí 0 vrací
        // legální „ne“, takže 30s ověřování ani samooprava základu by už nikdy
        // neběhly a bez jediné logovací řádky. QPC právě odpověděl, tedy
        // frekvenci zkusíme znovu; při dalším selhání chybu hlásíme najevo.
        if self.frequency == 0 {
            self.frequency = qpc_frequency()?;
        }
        let verify_due = self.native.power_refresh_due(
            self.last_apply_stamp,
            now_stamp,
            self.frequency,
            REFRESH_INTERVAL_TICKS,
        )?;
        let plan = active_spanky_scheme(&self.native)?;
        let active_plan = if power_managed { plan.as_ref() } else { None };
        let tuner_plan_active = active_plan.is_some();
        let mut actual_tuner_epp = -1;
        let tuner_epp_known = if let Some(active_guid) = active_plan {
            read_ac_setting(&self.native, active_guid, EPP_SETTING)?.is_some_and(|value| {
                actual_tuner_epp = value;
                true
            })
        } else {
            false
        };
        let stable_balanced = self.epp_tuner.stable_balanced_window(
            desired == RuntimeMode::Balanced,
            self.mode == RuntimeMode::Balanced,
            self.last_mode_transition_stamp,
            now_stamp,
            self.frequency,
        );
        let learned_epp = self.epp_tuner.tick(
            tuner_plan_active && ai_smart_enabled && smoothness_allows_experiment,
            desired == RuntimeMode::Balanced,
            process_sample.game_active,
            real_idle,
            load,
            telemetry.celsius,
            plan.as_ref().map(ToString::to_string).as_deref(),
            actual_tuner_epp,
            stable_balanced,
            cancellation,
        );
        let adaptive_transition = desired == RuntimeMode::Balanced
            && tuner_plan_active
            && actual_tuner_epp != learned_epp;
        let mut scheme_may_have_changed = false;
        let mut transition_boost_known = false;
        let mut transition_boost = -1;
        // Režimové náběhové cíle se počítají jednou za tick a používají je obě
        // cesty – mutace při přepnutí režimu i self-heal – aby léčil tutéž
        // cílovou hodnotu a nebojoval s právě přepnutým režimem.
        let ramp = self.profile.ramp_targets(desired);

        if let Some(active_guid) =
            active_plan.filter(|_| desired != self.mode || verify_due || adaptive_transition)
        {
            let (mut target_epp, target_boost) =
                self.native.power_mode_values(desired.ordinal())?;
            if desired == RuntimeMode::Balanced {
                target_epp = learned_epp;
            }
            let current_epp = actual_tuner_epp;
            let current_boost = read_ac_setting(&self.native, active_guid, BOOST_SETTING)?;
            transition_boost_known = current_boost.is_some();
            transition_boost = current_boost.unwrap_or(-1);
            let mut target_epp_confirmed = tuner_epp_known && current_epp == target_epp;
            let mut native_transition_verified = false;
            let mode_changing = desired != self.mode;
            if (tuner_epp_known && current_epp != target_epp)
                || (transition_boost_known && transition_boost != target_boost)
                || mode_changing
            {
                let suppress_boost = is_setting_suppressed(active_guid, BOOST_SETTING)?;
                let epp_or_boost_due = self.native.power_mutation_due(
                    tuner_epp_known,
                    current_epp,
                    target_epp,
                    true,
                    transition_boost_known,
                    transition_boost,
                    target_boost,
                    suppress_boost,
                )?;
                if (epp_or_boost_due || mode_changing)
                    && active_spanky_scheme(&self.native)?.as_ref() == Some(active_guid)
                {
                    scheme_may_have_changed = true;
                    let applied = apply_mode(
                        &self.native,
                        active_guid,
                        target_epp,
                        target_boost,
                        &self.profile,
                        &ramp,
                        cancellation,
                    )?;
                    if applied {
                        let applied_epp =
                            read_ac_setting(&self.native, active_guid, EPP_SETTING)?.unwrap_or(-1);
                        let applied_boost =
                            read_ac_setting(&self.native, active_guid, BOOST_SETTING)?
                                .unwrap_or(-1);
                        target_epp_confirmed = applied_epp == target_epp;
                        native_transition_verified = mode_changing && target_epp_confirmed;
                        logging::info(
                            "power",
                            format!(
                                "ADAPTIVE_POWER mode={} load={load:.1}% raw={raw_load:.1}% game={} epp={applied_epp} boost={applied_boost} inc={} check={} dec={} coreMin={} blocker={}",
                                desired.name(),
                                process_sample.game_active,
                                ramp.inc_threshold,
                                ramp.perf_check_ms,
                                ramp.dec_time,
                                ramp.core_min,
                                self.last_blocker
                            ),
                        );
                    } else if epp_or_boost_due {
                        target_epp_confirmed = false;
                    }
                }
            }
            let mode_changed = desired != self.mode;
            let same_plan =
                !mode_changed || active_spanky_scheme(&self.native)?.as_ref() == Some(active_guid);
            if self.native.power_observed_mode_commit(
                mode_changed,
                target_epp_confirmed,
                same_plan,
            )? {
                if mode_changed {
                    let transitioned = DotNetDateTime::utc_now();
                    if self.mode == RuntimeMode::Idle && desired != RuntimeMode::Idle {
                        self.last_idle_exit_utc = transitioned;
                    }
                    self.last_mode_transition_utc = transitioned;
                    self.last_mode_transition_stamp = qpc_now()?;
                    if native_transition_verified {
                        self.verified_transitions = self.verified_transitions.saturating_add(1);
                    }
                }
                self.mode = desired;
            }
            self.last_apply_stamp = now_stamp;
        }

        if let Some(active_guid) = active_plan {
            if self.native.power_refresh_due(
                self.last_base_heal_stamp,
                now_stamp,
                self.frequency,
                REFRESH_INTERVAL_TICKS,
            )? && active_spanky_scheme(&self.native)?.as_ref() == Some(active_guid)
            {
                let started = Instant::now();
                let repaired = ensure_base_settings(
                    &self.native,
                    active_guid,
                    &self.profile,
                    &ramp,
                    cancellation,
                )?;
                let elapsed_ms = started.elapsed().as_secs_f64() * 1000.0;
                if elapsed_ms >= 200.0 {
                    logging::info(
                        "power",
                        format!("ADAPTIVE_BASE_HEAL_SLOW ms={elapsed_ms:.1} repaired={repaired}"),
                    );
                }
                scheme_may_have_changed = true;
                self.last_base_heal_stamp = qpc_now()?;
            }
        }

        let status_guid = if scheme_may_have_changed {
            active_spanky_scheme(&self.native)?
        } else {
            plan
        };
        let mut current_epp = -1;
        let mut current_boost = -1;
        if let Some(guid) = status_guid.as_ref() {
            let status_text = guid.to_string();
            let preflight_text = plan.as_ref().map(ToString::to_string);
            if self.native.power_status_reuse(
                tuner_epp_known,
                scheme_may_have_changed,
                Some(&status_text),
                preflight_text.as_deref(),
            )? {
                current_epp = actual_tuner_epp;
            } else {
                current_epp = read_ac_setting(&self.native, guid, EPP_SETTING)?.unwrap_or(-1);
            }
            if self.native.power_status_reuse(
                transition_boost_known,
                scheme_may_have_changed,
                Some(&status_text),
                preflight_text.as_deref(),
            )? {
                current_boost = transition_boost;
            } else {
                current_boost = read_ac_setting(&self.native, guid, BOOST_SETTING)?.unwrap_or(-1);
            }
        }

        let mode_text = if !power_managed {
            "Observation (AI off)"
        } else if status_guid.is_none() {
            "Observation (no Spanky plan)"
        } else if self.mode == RuntimeMode::Unknown {
            "Observation (EPP unverified)"
        } else {
            self.mode.name()
        };
        let status = AdaptivePowerRuntimeStatus {
            updated_utc: DotNetDateTime::utc_now(),
            mode: mode_text.to_owned(),
            load_percent: round_to(load, 1),
            blocker: self.last_blocker.clone(),
            temperature_c: telemetry.celsius,
            clock_mhz: telemetry.effective_clock_mhz,
            package_power_w: telemetry.package_power_w,
            real_idle,
            game_active: process_sample.game_active,
            epp: current_epp,
            boost: current_boost,
            workload: workload.name().to_owned(),
            epp_evidence: self.epp_tuner.status_text(),
            top_cpu_process: process_sample.top_process.clone(),
            top_cpu_process_percent: round_to(process_sample.top_percent, 2),
            foreground_process: process_sample.foreground_process.clone(),
            one_drive_cpu_percent: process_sample.one_drive.cpu(),
            dropbox_cpu_percent: process_sample.dropbox.cpu(),
            one_drive_instance_count: process_sample.one_drive.instances,
            dropbox_instance_count: process_sample.dropbox.instances,
            search_indexer_cpu_percent: process_sample.search_indexer.cpu(),
            search_protocol_host_cpu_percent: process_sample.search_protocol_host.cpu(),
            search_filter_host_cpu_percent: process_sample.search_filter_host.cpu(),
            search_indexer_instance_count: process_sample.search_indexer.instances,
            search_protocol_host_instance_count: process_sample.search_protocol_host.instances,
            search_filter_host_instance_count: process_sample.search_filter_host.instances,
            foreground_process_id: process_sample.foreground_pid,
            one_drive_process_id: process_sample.one_drive.pid().unwrap_or(0),
            dropbox_process_id: process_sample.dropbox.pid().unwrap_or(0),
            search_indexer_process_id: process_sample.search_indexer.pid().unwrap_or(0),
            search_protocol_host_process_id: process_sample.search_protocol_host.pid().unwrap_or(0),
            search_filter_host_process_id: process_sample.search_filter_host.pid().unwrap_or(0),
            one_drive_working_set_mib: process_sample.one_drive_working_set_mib,
            dropbox_working_set_mib: process_sample.dropbox_working_set_mib,
            search_indexer_working_set_mib: process_sample.search_indexer_working_set_mib,
            search_protocol_host_working_set_mib: process_sample
                .search_protocol_host_working_set_mib,
            search_filter_host_working_set_mib: process_sample.search_filter_host_working_set_mib,
            working_set_observed_utc: process_sample
                .working_set_observed_utc
                .unwrap_or(DotNetDateTime::MIN_VALUE),
            sampler_summary: self.sampler_summary.clone(),
            process_cpu_observed_utc: self.last_process_sample_utc,
            foreground_window_handle: self.last_sampled_foreground.window,
            verified_power_setting_transitions_this_session: self.verified_transitions,
            deferred_ordinary_transition_evaluations_this_session: self
                .power_state
                .deferred_transitions,
            epp_trial_opportunity_status: self.epp_tuner.opportunity_status().to_owned(),
            q_bittorrent_cpu_percent: process_sample.q_bittorrent.cpu(),
            q_bittorrent_instance_count: process_sample.q_bittorrent.instances,
            q_bittorrent_process_id: process_sample.q_bittorrent.pid().unwrap_or(0),
            q_bittorrent_working_set_mib: process_sample.q_bittorrent_working_set_mib,
        };
        self.maybe_write_status(&status)?;

        let log_now = DotNetDateTime::utc_now();
        // Obě brány dosud počítaly prostý rozdíl stěnových časů, kdežto zbytek
        // souboru používá `power_wall_clock_due`. Zadní skok hodin (korekce NTP,
        // ruční oprava data) dal záporný rozdíl a stopa ztichla po celou dobu
        // korekce; helper má pro `now < previous` větev „ihned“.
        if self.native.power_wall_clock_due(
            log_now.ticks(),
            self.last_log_utc.ticks(),
            STATUS_RETRY_TICKS,
            false,
        )? {
            logging::info(
                "hardware",
                format!(
                    "CPU_RUNTIME temp={:?}C load={load:.1}% raw={raw_load:.1}% clock={:?}MHz power={:?}W realIdle={real_idle} workload={} observed={} mode={} blocker={}",
                    telemetry.celsius,
                    telemetry.effective_clock_mhz,
                    telemetry.package_power_w,
                    workload.name(),
                    observed_workload.name(),
                    self.mode.name(),
                    self.last_blocker
                ),
            );
            self.last_log_utc = log_now;
        }
        if auto65_enabled {
            if let (Some(celsius), Some(max_fan)) = (
                telemetry.celsius.filter(|&temperature| temperature >= 68.0),
                fan_rpms
                    .and_then(|rpms| rpms.iter().copied().max())
                    .filter(|&rpm| rpm >= 1850),
            ) {
                if self.native.power_wall_clock_due(
                    log_now.ticks(),
                    self.last_cooling_limit_log_utc.ticks(),
                    2 * 60 * TICKS_PER_SECOND,
                    false,
                )? {
                    logging::info(
                        "lianli",
                        format!(
                            "AUTO65_COOLING_LIMIT temp={celsius:.1}C maxFan={max_fan}rpm cpuPerfUncapped=true"
                        ),
                    );
                    self.last_cooling_limit_log_utc = log_now;
                }
            }
        }
        Ok(())
    }
}
