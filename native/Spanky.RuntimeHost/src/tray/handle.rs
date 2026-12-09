use std::io;
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::mpsc::{self, RecvTimeoutError, Sender};
use std::thread::{self, JoinHandle};
use std::time::Duration;

use super::message_loop::{dispose_tray_core, run_message_loop};
use super::model::{TrayCommand, TrayUpdate};
use super::win32::*;
use super::window::TrayCore;

pub struct TrayHandle {
    hwnd: isize,
    updates: Sender<TrayUpdate>,
    thread: Option<JoinHandle<()>>,
    stopped: bool,
}

impl TrayHandle {
    pub fn start(commands: Sender<TrayCommand>) -> io::Result<Self> {
        let (updates, updates_receiver) = mpsc::channel();
        let (ready_sender, ready_receiver) = mpsc::sync_channel(1);
        let abandoned = std::sync::Arc::new(AtomicBool::new(false));
        let thread_abandoned = std::sync::Arc::clone(&abandoned);

        let thread = thread::Builder::new()
            .name("Spankyho Fan Tray UI".to_owned())
            .spawn(move || {
                let created = catch_unwind(AssertUnwindSafe(|| {
                    TrayCore::new(commands, updates_receiver)
                }));
                let mut core = match created {
                    Ok(Ok(core)) => core,
                    Ok(Err(error)) => {
                        let _ = ready_sender.send(Err(error.to_string()));
                        return;
                    }
                    Err(_) => {
                        let _ =
                            ready_sender.send(Err("Fan tray initialization panicked.".to_owned()));
                        return;
                    }
                };

                if thread_abandoned.load(Ordering::Acquire) {
                    let pointer = core.as_mut() as *mut TrayCore;
                    // SAFETY: Boxed core je stále živý a vlastní vytvořené HWND.
                    unsafe { dispose_tray_core(pointer) };
                    return;
                }

                let hwnd = core.hwnd;
                if ready_sender.send(Ok(hwnd)).is_err() {
                    thread_abandoned.store(true, Ordering::Release);
                    let pointer = core.as_mut() as *mut TrayCore;
                    // SAFETY: Boxed core je stále živý a vlastní vytvořené HWND.
                    unsafe { dispose_tray_core(pointer) };
                    return;
                }

                let pointer = core.as_mut() as *mut TrayCore;
                // SAFETY: Ukazatel směřuje na živý Box po celou dobu message loopu.
                let result = catch_unwind(AssertUnwindSafe(|| unsafe { run_message_loop() }));
                // SAFETY: Core zůstává živý až po tomto závěrečném uvolnění.
                unsafe { dispose_tray_core(pointer) };

                match result {
                    Ok(Ok(())) => {}
                    Ok(Err(error)) => {
                        crate::logging::error(
                            "lianli",
                            "Fan tray message loop failed",
                            Some(&error),
                        );
                    }
                    Err(payload) => {
                        crate::logging::panic_report(
                            "lianli",
                            "Fan tray message loop panicked",
                            &payload,
                        );
                    }
                }
            })
            .map_err(io::Error::other)?;

        let hwnd = match ready_receiver.recv_timeout(Duration::from_secs(5)) {
            Ok(Ok(hwnd)) => hwnd,
            Ok(Err(message)) => {
                return Err(io::Error::other(message));
            }
            Err(RecvTimeoutError::Timeout) => {
                abandoned.store(true, Ordering::Release);
                return Err(io::Error::new(
                    io::ErrorKind::TimedOut,
                    "Fan tray initialization timed out.",
                ));
            }
            Err(RecvTimeoutError::Disconnected) => {
                return Err(io::Error::other(
                    "Fan tray thread exited before initialization completed.",
                ));
            }
        };

        Ok(Self {
            hwnd,
            updates,
            thread: Some(thread),
            stopped: false,
        })
    }

    pub fn update(&self, update: TrayUpdate) -> io::Result<()> {
        self.updates.send(update).map_err(io::Error::other)?;
        let posted = unsafe {
            // SAFETY: Handle drží owner HWND živé až do spojení vlákna.
            PostMessageW(self.hwnd, WM_TRAY_WAKE, 0, 0)
        };
        if posted == 0 {
            Err(io::Error::last_os_error())
        } else {
            Ok(())
        }
    }

    pub fn shutdown(mut self) -> io::Result<()> {
        self.request_stop();
        if let Some(thread) = self.thread.take() {
            thread
                .join()
                .map_err(|payload| {
                    io::Error::other(format!(
                        "Fan tray thread panicked: {}",
                        crate::logging::panic_detail_boxed(&payload)
                    ))
                })?;
        }
        Ok(())
    }

    fn request_stop(&mut self) {
        if self.stopped {
            return;
        }
        self.stopped = true;
        if self
            .thread
            .as_ref()
            .is_some_and(|thread| thread.is_finished())
        {
            return;
        }
        // SAFETY: Handle a owner vlákno zůstávají živé až do následného joinu.
        unsafe {
            let _ = PostMessageW(self.hwnd, WM_TRAY_SHUTDOWN, 0, 0);
        }
    }
}

impl Drop for TrayHandle {
    fn drop(&mut self) {
        self.request_stop();
        if let Some(thread) = self.thread.take() {
            let _ = thread.join();
        }
    }
}

pub fn open_fans() -> io::Result<()> {
    let executable = crate::paths::main_executable_path();
    if !executable.is_file() {
        return Err(io::Error::new(
            io::ErrorKind::NotFound,
            format!("Main executable not found: {}", executable.display()),
        ));
    }
    crate::process_runner::start_detached(executable)
}
