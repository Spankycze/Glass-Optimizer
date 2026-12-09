//! Pipe draining, bounded capture and line callbacks.

use std::ffi::c_void;
use std::io::{self, Read};
use std::os::windows::io::AsRawHandle;
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::mpsc::{self, Receiver, Sender};
use std::sync::{Arc, Mutex};
use std::thread::{self, JoinHandle};
use std::time::{Duration, Instant};

use windows::Win32::Foundation::GetLastError;

use crate::logging;

use super::result::{CapturedStream, MAX_STDERR_BYTES, MAX_STDOUT_BYTES};
use super::POLL_INTERVAL;

const ERROR_BROKEN_PIPE: i32 = 109;

// This import deliberately uses windows-link through windows 0.62.2. The
// corresponding windows feature is not enabled in RuntimeHost's manifest,
// and changing that manifest is outside this module's scope.
windows::core::link!("kernel32.dll" "system" fn PeekNamedPipe(
    handle: *mut c_void,
    buffer: *mut c_void,
    buffer_size: u32,
    bytes_read: *mut u32,
    total_bytes_available: *mut u32,
    bytes_left_this_message: *mut u32
) -> i32);

struct ReaderMessage {
    stderr: bool,
    result: io::Result<CapturedStream>,
}

pub(super) type LineCallback = Box<dyn FnMut(&str) + Send>;

#[derive(Clone)]
struct StreamHook(Arc<Mutex<LineCallback>>);

impl StreamHook {
    fn invoke(&self, line: &str, stream: &str) {
        let outcome = {
            let mut callback = self
                .0
                .lock()
                .unwrap_or_else(|poisoned| poisoned.into_inner());
            catch_unwind(AssertUnwindSafe(|| callback(line)))
        };
        if outcome.is_err() {
            logging::error(
                "process",
                format!("Streaming {stream} callback failed"),
                None,
            );
        }
    }
}

#[derive(Clone, Default)]
pub(super) struct StreamHooks {
    stdout: Option<StreamHook>,
    stderr: Option<StreamHook>,
}

impl StreamHooks {
    pub(super) fn new(stdout: Option<LineCallback>, stderr: Option<LineCallback>) -> Self {
        Self {
            stdout: stdout.map(|callback| StreamHook(Arc::new(Mutex::new(callback)))),
            stderr: stderr.map(|callback| StreamHook(Arc::new(Mutex::new(callback)))),
        }
    }

    pub(super) fn none() -> Self {
        Self::default()
    }
}

pub(super) struct ReaderGroup {
    receiver: Receiver<ReaderMessage>,
    threads: Vec<JoinHandle<()>>,
    stop: Arc<AtomicBool>,
    remaining: usize,
}

impl ReaderGroup {
    pub(super) fn start(child: &mut std::process::Child, hooks: StreamHooks) -> io::Result<Self> {
        let stdout = child.stdout.take().ok_or_else(|| {
            io::Error::new(io::ErrorKind::InvalidData, "child stdout was not piped")
        })?;
        let stderr = child.stderr.take().ok_or_else(|| {
            io::Error::new(io::ErrorKind::InvalidData, "child stderr was not piped")
        })?;
        let (sender, receiver) = mpsc::channel();
        let stop = Arc::new(AtomicBool::new(false));
        let stdout_thread = spawn_pipe_reader(
            stdout,
            MAX_STDOUT_BYTES,
            Arc::clone(&stop),
            sender.clone(),
            false,
            hooks.stdout,
        )?;
        let stderr_thread = match spawn_pipe_reader(
            stderr,
            MAX_STDERR_BYTES,
            Arc::clone(&stop),
            sender,
            true,
            hooks.stderr,
        ) {
            Ok(thread) => thread,
            Err(error) => {
                stop.store(true, Ordering::Release);
                let _ = stdout_thread.join();
                return Err(error);
            }
        };
        Ok(Self {
            receiver,
            threads: vec![stdout_thread, stderr_thread],
            stop,
            remaining: 2,
        })
    }

    pub(super) fn collect(
        &mut self,
        deadline: Instant,
    ) -> io::Result<(CapturedStream, CapturedStream)> {
        let mut stdout = CapturedStream {
            text: String::new(),
            truncated: false,
        };
        let mut stderr = CapturedStream {
            text: String::new(),
            truncated: false,
        };
        let mut stdout_received = false;
        let mut stderr_received = false;
        let mut first_error = None;

        while self.remaining > 0 {
            let now = Instant::now();
            let wait = if now < deadline {
                (deadline.saturating_duration_since(now)).min(POLL_INTERVAL)
            } else {
                Duration::ZERO
            };
            match self.receiver.recv_timeout(wait) {
                Ok(message) => {
                    self.remaining -= 1;
                    accept_reader_message(
                        message,
                        &mut stdout,
                        &mut stderr,
                        &mut stdout_received,
                        &mut stderr_received,
                        &mut first_error,
                    );
                }
                Err(mpsc::RecvTimeoutError::Timeout) if now < deadline => {}
                Err(_) => break,
            }
        }

        if self.remaining > 0 {
            self.stop.store(true, Ordering::Release);
        }
        for thread in self.threads.drain(..) {
            let _ = thread.join();
        }
        while let Ok(message) = self.receiver.try_recv() {
            self.remaining = self.remaining.saturating_sub(1);
            accept_reader_message(
                message,
                &mut stdout,
                &mut stderr,
                &mut stdout_received,
                &mut stderr_received,
                &mut first_error,
            );
        }
        if !stdout_received {
            stdout.truncated = true;
        }
        if !stderr_received {
            stderr.truncated = true;
        }
        if let Some(error) = first_error {
            Err(error)
        } else {
            Ok((stdout, stderr))
        }
    }
}

fn accept_reader_message(
    message: ReaderMessage,
    stdout: &mut CapturedStream,
    stderr: &mut CapturedStream,
    stdout_received: &mut bool,
    stderr_received: &mut bool,
    first_error: &mut Option<io::Error>,
) {
    match message.result {
        Ok(stream) if message.stderr => {
            *stderr = stream;
            *stderr_received = true;
        }
        Ok(stream) => {
            *stdout = stream;
            *stdout_received = true;
        }
        Err(error) => {
            if message.stderr {
                *stderr_received = true;
            } else {
                *stdout_received = true;
            }
            if first_error.is_none() {
                *first_error = Some(error);
            }
        }
    }
}

fn spawn_pipe_reader<R>(
    mut stream: R,
    limit: usize,
    stop: Arc<AtomicBool>,
    sender: Sender<ReaderMessage>,
    stderr: bool,
    hook: Option<StreamHook>,
) -> io::Result<JoinHandle<()>>
where
    R: Read + AsRawHandle + Send + 'static,
{
    thread::Builder::new()
        .name(if stderr {
            "SpankyProcessStderr".to_string()
        } else {
            "SpankyProcessStdout".to_string()
        })
        .spawn(move || {
            let mut output = BoundedBuffer::new(limit, hook, stderr);
            let mut eof = false;
            let result = capture_pipe(&mut stream, &mut output, &stop, &mut eof);
            if result.is_ok() && eof {
                output.finish();
            }
            let captured = result.map(|()| {
                let truncated = output.overflowed || !eof;
                CapturedStream {
                    text: output.into_text(),
                    truncated,
                }
            });
            let _ = sender.send(ReaderMessage {
                stderr,
                result: captured,
            });
        })
}

fn capture_pipe<R: Read + AsRawHandle>(
    stream: &mut R,
    output: &mut BoundedBuffer,
    stop: &AtomicBool,
    eof: &mut bool,
) -> io::Result<()> {
    let mut chunk = [0_u8; 16 * 1024];
    loop {
        if stop.load(Ordering::Acquire) {
            return Ok(());
        }
        let mut available = 0_u32;
        let handle = stream.as_raw_handle();
        // SAFETY: `handle` is the live read end of the child's anonymous pipe.
        // Only the local `available` output pointer is non-null.
        let peeked = unsafe {
            PeekNamedPipe(
                handle,
                std::ptr::null_mut(),
                0,
                std::ptr::null_mut(),
                &mut available,
                std::ptr::null_mut(),
            )
        };
        if peeked == 0 {
            // SAFETY: GetLastError is read immediately after the failed FFI.
            let code = unsafe { GetLastError() }.0 as i32;
            if code == ERROR_BROKEN_PIPE {
                *eof = true;
                return Ok(());
            }
            return Err(io::Error::from_raw_os_error(code));
        }
        if available == 0 {
            thread::sleep(POLL_INTERVAL);
            continue;
        }

        let count = (available as usize).min(chunk.len());
        match stream.read(&mut chunk[..count]) {
            Ok(0) => {
                *eof = true;
                return Ok(());
            }
            Ok(read) => output.append(&chunk[..read]),
            Err(error) if error.kind() == io::ErrorKind::Interrupted => continue,
            Err(error) if error.kind() == io::ErrorKind::WouldBlock => {
                thread::sleep(POLL_INTERVAL);
            }
            Err(error) => return Err(error),
        }
    }
}

struct BoundedBuffer {
    text: String,
    bytes: usize,
    limit: usize,
    overflowed: bool,
    line: String,
    line_bytes: usize,
    pending_utf8: Vec<u8>,
    hook: Option<StreamHook>,
    stderr: bool,
}

impl BoundedBuffer {
    fn new(limit: usize, hook: Option<StreamHook>, stderr: bool) -> Self {
        Self {
            text: String::with_capacity(limit.min(16 * 1024)),
            bytes: 0,
            limit,
            overflowed: false,
            line: String::new(),
            line_bytes: 0,
            pending_utf8: Vec::with_capacity(4),
            hook,
            stderr,
        }
    }

    fn append(&mut self, chunk: &[u8]) {
        self.pending_utf8.extend_from_slice(chunk);
        loop {
            match std::str::from_utf8(&self.pending_utf8) {
                Ok(valid) => {
                    let valid = valid.to_owned();
                    self.pending_utf8.clear();
                    self.feed_text(&valid);
                    return;
                }
                Err(error) => {
                    let valid_up_to = error.valid_up_to();
                    let invalid_length = error.error_len();
                    if valid_up_to > 0 {
                        let valid =
                            String::from_utf8_lossy(&self.pending_utf8[..valid_up_to]).into_owned();
                        self.pending_utf8.drain(..valid_up_to);
                        self.feed_text(&valid);
                    }
                    match invalid_length {
                        Some(length) => {
                            self.pending_utf8.drain(..length);
                            self.feed_text("\u{FFFD}");
                        }
                        None => return,
                    }
                }
            }
        }
    }

    fn finish(&mut self) {
        if !self.pending_utf8.is_empty() {
            let replacement = String::from_utf8_lossy(&self.pending_utf8).into_owned();
            self.pending_utf8.clear();
            self.feed_text(&replacement);
        }
        if self.line_bytes > 0 {
            self.finish_line();
        }
    }

    fn feed_text(&mut self, text: &str) {
        for character in text.chars() {
            if character == '\n' {
                if self.line.ends_with('\r') {
                    self.line.pop();
                    self.line_bytes = self.line_bytes.saturating_sub(1);
                }
                self.finish_line();
                continue;
            }
            let width = character.len_utf8();
            if self.line_bytes + width <= self.limit {
                self.line.push(character);
                self.line_bytes += width;
            } else {
                self.overflowed = true;
            }
        }
    }

    fn finish_line(&mut self) {
        let remaining = self.limit.saturating_sub(self.bytes);
        if self.line_bytes + 2 <= remaining {
            self.text.push_str(&self.line);
            self.text.push_str("\r\n");
            self.bytes += self.line_bytes + 2;
        } else if remaining > 0 {
            let mut accepted = 0;
            for character in self.line.chars() {
                let width = character.len_utf8();
                if accepted + width > remaining {
                    break;
                }
                self.text.push(character);
                accepted += width;
            }
            self.bytes += accepted;
            if accepted < self.line_bytes {
                self.overflowed = true;
            }
        } else if self.line_bytes > 0 {
            self.overflowed = true;
        }
        if let Some(hook) = &self.hook {
            hook.invoke(&self.line, if self.stderr { "stderr" } else { "stdout" });
        }
        self.line.clear();
        self.line_bytes = 0;
    }

    fn into_text(self) -> String {
        self.text
    }
}
