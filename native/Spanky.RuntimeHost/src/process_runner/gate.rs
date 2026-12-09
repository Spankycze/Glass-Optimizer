//! Shared concurrency gate that bounds how many tools run at once.

use std::sync::{Arc, Condvar, Mutex};
use std::time::{Duration, Instant};

use crate::cancel::CancellationToken;

use super::result::{stop_reason, StopReason};

const QUEUE_CANCEL_POLL: Duration = Duration::from_millis(25);

#[derive(Debug)]
pub(super) struct ProcessGate {
    state: Mutex<GateState>,
    changed: Condvar,
    limit: usize,
}

#[derive(Debug)]
struct GateState {
    active: usize,
}

impl ProcessGate {
    pub(super) fn new(limit: usize) -> Self {
        Self {
            state: Mutex::new(GateState { active: 0 }),
            changed: Condvar::new(),
            limit,
        }
    }

    pub(super) fn acquire(
        self: &Arc<Self>,
        cancellation: &CancellationToken,
        deadline: Option<Instant>,
    ) -> GateAcquire {
        if let Some(reason) = stop_reason(cancellation, deadline) {
            return match reason {
                StopReason::Cancelled => GateAcquire::Cancelled,
                StopReason::TimedOut => GateAcquire::TimedOut,
            };
        }

        let mut state = self
            .state
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner());
        loop {
            if let Some(reason) = stop_reason(cancellation, deadline) {
                return match reason {
                    StopReason::Cancelled => GateAcquire::Cancelled,
                    StopReason::TimedOut => GateAcquire::TimedOut,
                };
            }
            if state.active < self.limit {
                state.active += 1;
                return GateAcquire::Granted(ProcessPermit {
                    gate: Arc::clone(self),
                });
            }

            let remaining = deadline.map_or(QUEUE_CANCEL_POLL, |deadline| {
                deadline.saturating_duration_since(Instant::now())
            });
            if remaining.is_zero() {
                return GateAcquire::TimedOut;
            }
            let (next, _) = self
                .changed
                .wait_timeout(state, remaining.min(QUEUE_CANCEL_POLL))
                .unwrap_or_else(|poisoned| poisoned.into_inner());
            state = next;
        }
    }

    fn release(&self) {
        let mut state = self
            .state
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner());
        state.active -= 1;
        drop(state);
        self.changed.notify_one();
    }
}

pub(super) enum GateAcquire {
    Granted(ProcessPermit),
    Cancelled,
    TimedOut,
}

pub(super) struct ProcessPermit {
    gate: Arc<ProcessGate>,
}

impl Drop for ProcessPermit {
    fn drop(&mut self) {
        self.gate.release();
    }
}
