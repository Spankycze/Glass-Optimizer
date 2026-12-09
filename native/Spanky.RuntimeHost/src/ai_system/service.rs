use std::io;

use crate::ai_system_win32::{read_service_start, validate_service_provenance};

use super::types::ServiceObservation;
use super::util::invalid;
use super::win32::{query_service_status, SERVICE_ACCEPT_STOP, SERVICE_RUNNING};
use super::AiSystemResourceManagerService;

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
}
