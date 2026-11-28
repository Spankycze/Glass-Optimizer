use std::fmt;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Condvar, Mutex, MutexGuard};
use std::time::{Duration, Instant};

/// Sdílený kooperativní token; zrušení je trvalé a vlákno násilně neukončuje.
#[derive(Clone, Debug, Default)]
pub struct CancellationToken {
    shared: Arc<CancellationState>,
    parent: Option<Box<Self>>,
    deadline: Option<Instant>,
}

#[derive(Debug, Default)]
struct CancellationState {
    cancelled: AtomicBool,
    // Mutex uzavírá soutěž mezi kontrolou stavu a čekáním; data operace nechrání.
    wait_lock: Mutex<()>,
    changed: Condvar,
}

/// Výsledek čekání na zrušení nebo deadline.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum WaitOutcome {
    /// Zrušení bylo zaznamenáno před deadline.
    Cancelled,
    /// Deadline uplynula bez zrušení.
    TimedOut,
}

/// Chyba, když [`CancellationToken::run`] odmítne akci spustit.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub struct Cancelled;

impl fmt::Display for Cancelled {
    fn fmt(&self, formatter: &mut fmt::Formatter<'_>) -> fmt::Result {
        formatter.write_str("operace byla zrušena")
    }
}

impl std::error::Error for Cancelled {}

impl CancellationToken {
    /// Vytvoří dosud nezrušený token.
    pub fn new() -> Self {
        Self::default()
    }

    /// Zruší token i všechny klony a děti; `true` vrátí pouze první volání.
    pub fn cancel(&self) -> bool {
        if self.shared.cancelled.swap(true, Ordering::AcqRel) {
            return false;
        }

        let _guard = self.lock_wait_state();
        self.shared.changed.notify_all();
        true
    }

    /// Vrací, zda bylo zrušení požadováno.
    pub fn is_cancelled(&self) -> bool {
        self.shared.cancelled.load(Ordering::Acquire)
            || self
                .deadline
                .is_some_and(|deadline| Instant::now() >= deadline)
            || self
                .parent
                .as_deref()
                .is_some_and(CancellationToken::is_cancelled)
    }

    /// Vytvoří další handle na stejný stav zrušení.
    pub fn child(&self) -> Self {
        self.clone()
    }

    /// Vytvoří token zrušený rodičem nebo po uplynutí `timeout`.
    pub fn child_with_timeout(&self, timeout: Duration) -> Self {
        Self {
            shared: Arc::new(CancellationState::default()),
            parent: Some(Box::new(self.clone())),
            deadline: Instant::now().checked_add(timeout),
        }
    }

    /// Spustí `action` jednou, pokud zrušení ještě neproběhlo; běžící akci
    /// musí sama pravidelně kontrolovat token.
    pub fn run<R>(&self, action: impl FnOnce() -> R) -> Result<R, Cancelled> {
        if self.is_cancelled() {
            Err(Cancelled)
        } else {
            Ok(action())
        }
    }

    /// Čeká nejvýše `timeout`; nula pouze zkontroluje aktuální stav.
    pub fn wait_timeout(&self, timeout: Duration) -> bool {
        self.wait_or_timeout(timeout) == WaitOutcome::Cancelled
    }

    /// Čeká nejvýše `timeout` a vrací explicitní výsledek.
    pub fn wait_or_timeout(&self, timeout: Duration) -> WaitOutcome {
        if self.is_cancelled() {
            return WaitOutcome::Cancelled;
        }
        if timeout.is_zero() {
            return WaitOutcome::TimedOut;
        }

        let deadline = Instant::now().checked_add(timeout).map(|wait_deadline| {
            self.deadline
                .map_or(wait_deadline, |own| own.min(wait_deadline))
        });
        let mut guard = self.lock_wait_state();
        loop {
            if self.is_cancelled() {
                return WaitOutcome::Cancelled;
            }

            let remaining = deadline.map_or(timeout, |deadline| {
                deadline.saturating_duration_since(Instant::now())
            });
            if remaining.is_zero() {
                return WaitOutcome::TimedOut;
            }

            // Propojené tokeny mají vlastní condvar; krátký řez zachycuje i rodiče.
            let slice = if self.parent.is_some() {
                remaining.min(Duration::from_millis(25))
            } else {
                remaining.min(Duration::from_secs(86_400))
            };
            let (next, _) = self
                .shared
                .changed
                .wait_timeout(guard, slice)
                .unwrap_or_else(|poisoned| poisoned.into_inner());
            guard = next;
        }
    }

    /// Spí po dobu `duration`, dokud není zaznamenáno zrušení.
    pub fn sleep(&self, duration: Duration) -> WaitOutcome {
        self.wait_or_timeout(duration)
    }

    fn lock_wait_state(&self) -> MutexGuard<'_, ()> {
        // Chrání se jen prázdný mutex; obnova z otravy neodhaluje částečný stav operace.
        self.shared
            .wait_lock
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner())
    }
}

impl From<&CancellationToken> for CancellationToken {
    fn from(token: &CancellationToken) -> Self {
        token.clone()
    }
}
