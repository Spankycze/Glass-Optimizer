//! Asynchronous WMI event subscriptions delivered through `IWbemObjectSink`.
//!
//! The consumer only needs to know that an event arrived, so the sink counts
//! indications and calls back into the managed layer without reading a single
//! property: no `VARIANT`, `BSTR` element or `IWbemClassObject` handle ever
//! leaves this module, which keeps the callback clear of the lifetime traps the
//! synchronous readers in [`crate::cim_read`] had to work around.
//!
//! One subscription exists per process. It is deliberately not a queue: an
//! indication that arrives while the managed side is busy is still exactly one
//! cache invalidation, and the managed debounce collapses bursts on its own.

use std::ffi::c_void;
use std::sync::atomic::{AtomicBool, AtomicI32, AtomicPtr, AtomicU64, Ordering};
use std::sync::{Mutex, OnceLock};

use windows::core::{implement, Result, BSTR, HRESULT};
use windows::Win32::System::Wmi::{
    IWbemClassObject, IWbemObjectSink, IWbemObjectSink_Impl, IWbemServices, WBEM_GENERIC_FLAG_TYPE,
};

use crate::cim_read;

/// Managed trampoline called for every indication. `serial` is one-based and
/// strictly increasing, so a caller that also polls can detect missed events.
pub type Indication = unsafe extern "system" fn(serial: u64);

/// The registration call was accepted by WMI and the sink is live.
pub const STARTED: i32 = 0;
/// COM could not be initialized on this thread. Nothing is running, so the
/// caller must use its own watcher.
pub const REFUSED_COM: i32 = -1;
/// The namespace could not be reached.
pub const REFUSED_CONNECT: i32 = -2;
/// WMI rejected the subscription call; [`last_status`] carries its code.
pub const REFUSED_CALL: i32 = -3;
/// A subscription is already running; the caller must stop it first.
pub const BUSY: i32 = -4;

/// No status has been reported for the call in flight.
const STATUS_UNKNOWN: i32 = i32::MIN;

/// Managed entry point, stored as a raw pointer because the `#[implement]`
/// object cannot carry a generic lifetime.
static CALLBACK: AtomicPtr<c_void> = AtomicPtr::new(std::ptr::null_mut());
/// Set before the subscription is handed to WMI and cleared before it is
/// released, so a late indication from WMI's own worker threads stays inert.
static ARMED: AtomicBool = AtomicBool::new(false);
static SERIAL: AtomicU64 = AtomicU64::new(0);
static STATUS: AtomicI32 = AtomicI32::new(STATUS_UNKNOWN);

struct Subscription {
    services: IWbemServices,
    sink: IWbemObjectSink,
}

// WMI reaches this proxy from its own worker threads while the subscription is
// in flight, and the only thing another thread does with it here is release it.
// The apartment is process-wide, so the pointer is not tied to the thread that
// stored it.
unsafe impl Send for Subscription {}

fn slot() -> &'static Mutex<Option<Subscription>> {
    static SLOT: OnceLock<Mutex<Option<Subscription>>> = OnceLock::new();
    SLOT.get_or_init(|| Mutex::new(None))
}

fn lock() -> std::sync::MutexGuard<'static, Option<Subscription>> {
    slot()
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner())
}

#[derive(Default)]
#[implement(IWbemObjectSink)]
struct EventSink;

impl IWbemObjectSink_Impl for EventSink_Impl {
    fn Indicate(
        &self,
        lobjectcount: i32,
        _apobjarray: *const Option<IWbemClassObject>,
    ) -> Result<()> {
        // A count of zero means WMI delivered no object; the managed
        // invalidation must not run for it.
        if lobjectcount <= 0 || !ARMED.load(Ordering::Acquire) {
            return Ok(());
        }
        let serial = SERIAL.fetch_add(1, Ordering::AcqRel) + 1;
        let pointer = CALLBACK.load(Ordering::Acquire);
        if !pointer.is_null() {
            // The managed layer roots the delegate for the lifetime of the
            // process and its callback catches every exception, so the
            // transition cannot unwind back into this vtable.
            let callback: Indication = unsafe { std::mem::transmute_copy(&pointer) };
            unsafe {
                callback(serial);
            }
        }
        Ok(())
    }

    fn SetStatus(
        &self,
        _lflags: i32,
        hresult: HRESULT,
        _strparam: &BSTR,
        _pobjparam: windows::core::Ref<IWbemClassObject>,
    ) -> Result<()> {
        // A notification subscription has no terminating condition, so WMI does
        // not report one: a call here can only tell us that a live registration
        // went bad later. It is recorded for the log line that explains a
        // refusal and left without effect, because tearing down on a transient
        // provider complaint would hide the subscription from the caller.
        STATUS.store(hresult.0, Ordering::Release);
        Ok(())
    }
}

/// Subscribes to `query` in `namespace` and calls `callback` for every
/// indication. Anything but [`STARTED`] leaves no subscription and no reference
/// behind, so the caller can safely fall back.
pub fn start(namespace: &str, query: &str, callback: Option<Indication>) -> i32 {
    let Some(callback) = callback else {
        return REFUSED_COM;
    };
    let mut held = lock();
    if held.is_some() {
        return BUSY;
    }
    // The apartment is normally the one the host already initialized; creating
    // it here only covers a caller thread that had no COM at all. Releasing it
    // at the end of this call would tear the apartment out from under the
    // subscription, so on success the reference is deliberately kept for the
    // life of the process: WMI delivers indications on its own threads, and
    // `CoUninitialize` from the thread that happens to call `stop` would be
    // wrong even if the subscription could be released there.
    let Some(apartment) = cim_read::ComApartment::initialize() else {
        return REFUSED_COM;
    };
    let Some(services) = cim_read::connect(namespace) else {
        return REFUSED_CONNECT;
    };
    let sink: IWbemObjectSink = EventSink.into();
    STATUS.store(STATUS_UNKNOWN, Ordering::Release);
    CALLBACK.store(
        unsafe { std::mem::transmute_copy::<Indication, *mut c_void>(&callback) },
        Ordering::Release,
    );
    ARMED.store(true, Ordering::Release);
    let language = BSTR::from("WQL");
    let text = BSTR::from(query);
    // Measured here, and the reason this call replaced `ExecQueryAsync`: WMI
    // answers the same event query with `WBEM_E_INVALID_QUERY` (0x80041017)
    // through `ExecQueryAsync` whenever the query carries a `WITHIN` interval,
    // while this registration accepts it. The flags of this call are limited to
    // a request for intermediate status reports, which a subscription that
    // never ends has nothing to report, so `0` is what the call documents.
    let flags = WBEM_GENERIC_FLAG_TYPE(0);
    if let Err(error) =
        unsafe { services.ExecNotificationQueryAsync(&language, &text, flags, None, Some(&sink)) }
    {
        STATUS.store(error.code().0, Ordering::Release);
        disarm(&mut held);
        return REFUSED_CALL;
    }
    *held = Some(Subscription { services, sink });
    std::mem::forget(apartment);
    STARTED
}

/// Stops the subscription and reports whether one had been running.
pub fn stop() -> bool {
    let mut held = lock();
    let existed = held.is_some();
    disarm(&mut held);
    existed
}

/// Raw completion status of the last WMI call, for the log line that explains a
/// refusal. [`STATUS_UNKNOWN`] means nothing has been reported yet.
pub fn last_status() -> i32 {
    STATUS.load(Ordering::Acquire)
}

/// Clears the callback, cancels and releases the subscription held in `slot`
/// and forgets the serial counter's owner. Safe to call when nothing is running.
fn disarm(slot: &mut Option<Subscription>) {
    ARMED.store(false, Ordering::Release);
    if let Some(Subscription { services, sink }) = slot.take() {
        // The documented way to cease delivery for a subscription that has no
        // terminating condition: cancel with the same sink pointer WMI was
        // given. The reference released afterwards is ours, not WMI's, so the
        // proxy can no longer reach a callback once this returns.
        let code = match unsafe { services.CancelAsyncCall(&sink) } {
            Ok(()) => 0,
            Err(error) => error.code().0,
        };
        STATUS.store(code, Ordering::Release);
        drop(sink);
        drop(services);
    }
    CALLBACK.store(std::ptr::null_mut(), Ordering::Release);
}
