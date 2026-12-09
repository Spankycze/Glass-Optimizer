use super::*;

impl AiSystemResourceManagerService {
    pub(super) fn observe_service(&self, name: &str) -> io::Result<ServiceObservation> {
        let registry = self.read_service_registry(name)?;
        validate_service_provenance(&registry)
            .map_err(|reason| io::Error::new(io::ErrorKind::PermissionDenied, reason))?;
        let (service_type, start) = self.query_service_config(name)?;
        let registry_start = registry
            .start
            .ok_or_else(|| invalid("služba nemá Start v registry"))?;
        let direct_start = read_service_start(name)?;
        if start as i32 != registry_start
            || direct_start != registry_start
            || registry.service_type != Some(service_type)
        {
            return Err(invalid(
                "konfigurace služby není konzistentní mezi SCM a registry",
            ));
        }
        let status = query_service_status(name)?;
        if !(1..=7).contains(&status.current_state) {
            return Err(invalid("služba má neznámý runtime stav"));
        }
        Ok(ServiceObservation {
            status: status.current_state,
            controls_accepted: status.controls_accepted,
            start: registry_start,
        })
    }

    pub(super) fn service_candidate_reason(
        &self,
        name: &str,
        observed: &ServiceObservation,
    ) -> io::Result<()> {
        if observed.status != SERVICE_RUNNING {
            return Err(invalid(
                "služba není běžící a nemá měřitelný kandidátský benefit",
            ));
        }
        if observed.controls_accepted & SERVICE_ACCEPT_STOP == 0 {
            return Err(invalid("služba nepodporuje bezpečné zastavení"));
        }
        if !self.service_dependents(name)?.is_empty() {
            return Err(invalid("služba má aktivní nebo neznámé dependenty"));
        }
        Ok(())
    }

    pub(super) fn observe_driver(&self, name: &str) -> io::Result<DriverObservation> {
        let registry = self.read_service_registry(name)?;
        validate_driver_provenance(&registry)
            .map_err(|reason| io::Error::new(io::ErrorKind::PermissionDenied, reason))?;
        let start = registry
            .start
            .ok_or_else(|| invalid("driver nemá Start v registry"))?;
        let direct_start = read_service_start(name)?;
        let service_type = registry
            .service_type
            .ok_or_else(|| invalid("driver nemá Type v registry"))?;
        if direct_start != start {
            return Err(invalid(
                "driver Start není konzistentní s registry snapshot",
            ));
        }
        let status = query_service_status(name)?;
        if !(1..=7).contains(&status.current_state) {
            return Err(invalid("driver má neznámý runtime stav"));
        }
        Ok(DriverObservation {
            attached: registry.enum_count.unwrap_or(0) != 0,
            status: status.current_state,
            start,
            service_type,
        })
    }

    pub(super) fn driver_candidate_reason(observed: &DriverObservation) -> io::Result<()> {
        if !matches!(observed.start, 2 | 3) {
            return Err(invalid("driver není v Automatic/Demand stavu"));
        }
        if observed.status != SERVICE_STOPPED {
            return Err(invalid("driver není zastavený"));
        }
        if observed.attached {
            return Err(invalid("driver má připojené zařízení"));
        }
        if observed.service_type != 1 {
            return Err(invalid("driver nemá kernel driver type"));
        }
        Ok(())
    }

    pub(super) fn task_definition_safe(
        &self,
        path: &str,
        next_run: Option<DotNetDateTime>,
    ) -> io::Result<()> {
        let xml = match self.native.get_task_xml(path) {
            crate::native::TaskXmlRead::Found(xml) => xml,
            crate::native::TaskXmlRead::Missing => {
                return Err(invalid("task není registrovaný"));
            }
            crate::native::TaskXmlRead::Refused(code) => {
                return Err(io::Error::other(format!(
                    "Task Scheduler odmítl XML tasku {path:?}: {code:#010x}"
                )));
            }
            crate::native::TaskXmlRead::NoVerdict => {
                return Err(invalid("XML tasku nemá verdikt"));
            }
        };
        if let Some(reason) = task_trigger_block_reason(&xml, next_run, DotNetDateTime::utc_now()) {
            return Err(invalid(reason));
        }
        Ok(())
    }

    pub(super) fn task_candidate_reason(
        &self,
        path: &str,
        observed: &TaskObservation,
    ) -> io::Result<()> {
        let now = DotNetDateTime::utc_now();
        if !observed.enabled {
            return Err(invalid("task není povolený"));
        }
        if observed.running {
            return Err(invalid("task právě běží"));
        }
        if observed.last_run.is_some_and(|last| {
            last.ticks()
                > now
                    .ticks()
                    .saturating_sub(TASK_MIN_LAST_RUN_AGE_SECONDS * 10_000_000)
        }) {
            return Err(invalid("task běžel nedávno nebo má budoucí LastRunTime"));
        }
        self.task_definition_safe(path, observed.next_run)
    }
}
