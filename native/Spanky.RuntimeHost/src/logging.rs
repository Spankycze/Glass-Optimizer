use std::fs::{self, OpenOptions};
use std::io::Write;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::mpsc::{self, SyncSender, TryRecvError, TrySendError};
use std::sync::{Mutex, OnceLock};
use std::thread::{self, JoinHandle};

use windows::Win32::System::SystemInformation::GetLocalTime;
use windows::Win32::System::Threading::GetCurrentThreadId;

use crate::paths::{module_log, program_data_root};

const MAX_BYTES: u64 = 2 * 1024 * 1024;
const ARCHIVE_COUNT: usize = 3;
const MAX_BATCH: usize = 128;
const MAX_QUEUED: usize = 4096;
enum Message {
    Record(LogItem),
    Stop,
}

struct LogItem {
    path: PathBuf,
    line: String,
    mirror: bool,
}

pub struct Logger {
    sender: SyncSender<Message>,
    writer: Mutex<Option<JoinHandle<()>>>,
    performance_enabled: bool,
    stopping: AtomicBool,
}

static LOGGER: OnceLock<Logger> = OnceLock::new();

pub fn init(performance_enabled: bool) {
    if std::env::var_os("SPANKY_TEST_DISABLE_ASYNC_LOG").is_some_and(|value| value == "1") {
        return;
    }
    let _ = LOGGER.get_or_init(|| {
        let (sender, receiver) = mpsc::sync_channel(MAX_QUEUED);
        let writer = thread::Builder::new()
            .name("SpankyRuntimeLogWriter".to_string())
            .spawn(move || writer_loop(receiver))
            .expect("SpankyRuntimeLogWriter");
        Logger {
            sender,
            writer: Mutex::new(Some(writer)),
            performance_enabled,
            stopping: AtomicBool::new(false),
        }
    });
    install_panic_hook();
}

static PANIC_SITES: OnceLock<Mutex<std::collections::HashSet<String>>> = OnceLock::new();

/// Výchozí háček paniky tiskne na stderr, což bezkonzolový host nikdo nečte.
/// Tento háček doplní aspoň místo vzniku (soubor a řádek) do deníku, a to
/// jednou za místo: opakovaná panika ze stejné linie nesmí zaplavit log.
/// Text zprávy obstarávají volající přes `panic_detail_boxed`.
fn install_panic_hook() {
    std::panic::set_hook(Box::new(|info| {
        let site = match info.location() {
            Some(location) => format!("{}:{}", location.file(), location.line()),
            None => "neznámé místo".to_string(),
        };
        let recorded = PANIC_SITES
            .get_or_init(|| Mutex::new(std::collections::HashSet::new()))
            .lock()
            .map(|mut sites| sites.insert(site.clone()))
            .unwrap_or(false);
        if recorded {
            error("runtime-host", format!("PANIC_SITE {site}"), None);
        }
    }));
}

pub fn performance_logging_enabled(args: &[String]) -> bool {
    if std::env::var_os("SPANKY_PERF_LOG").is_some_and(|value| value == "1") {
        return true;
    }
    args.iter().any(|arg| {
        arg.starts_with("--")
            && (arg.contains("smoke")
                || arg.eq_ignore_ascii_case("--perf")
                || arg.to_ascii_lowercase().starts_with("--perf-")
                || arg.eq_ignore_ascii_case("--trace")
                || arg.to_ascii_lowercase().starts_with("--trace-")
                || arg.to_ascii_lowercase().starts_with("--section-soak="))
    })
}

pub fn info(module: &str, message: impl AsRef<str>) {
    let Some(logger) = LOGGER.get() else {
        return;
    };
    if !logger.performance_enabled && is_hot_module(module) {
        return;
    }
    logger.enqueue(module, "INFO", message.as_ref(), None, true);
}

pub fn error(module: &str, message: impl AsRef<str>, exception: Option<&dyn std::error::Error>) {
    let Some(logger) = LOGGER.get() else {
        return;
    };
    logger.enqueue(module, "ERR", message.as_ref(), exception, true);
}

/// Text zachycené paniky. Volající musí tento řetězec zapsat (a použít i jako
/// klíč deduplikace): bez něj deník řekne jen „panicked" a druhá, jiná panika
/// ze stejného místa by byla utlumena jako opakování té první.
///
/// Pozor na past: `&payload` kde `payload: Box<dyn Any + Send>` se tiše
/// koercuje na `&(dyn Any + Send)` nad *boxem*, ne nad jeho obsahem, a
/// `downcast_ref` pak nalezne `Box<dyn Any + Send>` místo zprávy. Proto je
/// veřejný vstup `panic_detail_boxed`, který box rozbalí.
fn panic_detail(payload: &(dyn std::any::Any + Send)) -> String {
    if let Some(message) = payload.downcast_ref::<&str>() {
        (*message).to_string()
    } else if let Some(message) = payload.downcast_ref::<String>() {
        message.clone()
    } else {
        "non-string panic payload".to_string()
    }
}

/// Příčina paniky z návratové hodnoty `catch_unwind` nebo `thread::join`.
pub(crate) fn panic_detail_boxed(payload: &Box<dyn std::any::Any + Send>) -> String {
    panic_detail(&**payload)
}

/// Zaznamená paniku včetně její příčiny. Formátování i zápis jsou pod
/// `catch_unwind`, volání je tedy bezpečné i z window procedure, kde by
/// druhá panika zavřela celé vlákno.
pub(crate) fn panic_report(
    module: &str,
    context: &str,
    payload: &Box<dyn std::any::Any + Send>,
) {
    let detail = panic_detail_boxed(payload);
    let _ = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        error(module, format!("{context}: {detail}"), None);
    }));
}

pub fn shutdown() {
    let Some(logger) = LOGGER.get() else {
        return;
    };
    logger.stopping.store(true, Ordering::Release);
    let _ = logger.sender.send(Message::Stop);
    if let Some(writer) = logger.writer.lock().ok().and_then(|mut value| value.take()) {
        let _ = writer.join();
    }
}

impl Logger {
    fn enqueue(
        &self,
        module: &str,
        level: &str,
        message: &str,
        exception: Option<&dyn std::error::Error>,
        mirror: bool,
    ) {
        if self.stopping.load(Ordering::Acquire) {
            return;
        }
        let mut line = format!(
            "{} [{}] [T{}] {}{}",
            local_timestamp(),
            level,
            // SAFETY: GetCurrentThreadId nemá argumenty ani vlastněný prostředek.
            unsafe { GetCurrentThreadId() },
            message,
            exception.map_or_else(String::new, |error| format!("\r\n{error}"))
        );
        line.push_str("\r\n");
        let item = LogItem {
            path: module_log(module),
            line,
            mirror,
        };
        if let Err(TrySendError::Disconnected(_)) = self.sender.try_send(Message::Record(item)) {}
    }
}

fn writer_loop(receiver: mpsc::Receiver<Message>) {
    loop {
        let first = match receiver.recv() {
            Ok(message) => message,
            Err(_) => return,
        };
        let mut stopping = false;
        let mut items = Vec::with_capacity(MAX_BATCH);
        match first {
            Message::Record(item) => items.push(item),
            Message::Stop => stopping = true,
        }
        while !stopping && items.len() < MAX_BATCH {
            match receiver.try_recv() {
                Ok(Message::Record(item)) => items.push(item),
                Ok(Message::Stop) => {
                    stopping = true;
                    break;
                }
                Err(TryRecvError::Empty) => break,
                Err(TryRecvError::Disconnected) => {
                    stopping = true;
                    break;
                }
            }
        }
        flush(items);
        if stopping {
            loop {
                match receiver.try_recv() {
                    Ok(Message::Record(item)) => flush(vec![item]),
                    Ok(Message::Stop) | Err(TryRecvError::Disconnected) => break,
                    Err(TryRecvError::Empty) => break,
                }
            }
            return;
        }
    }
}

fn flush(items: Vec<LogItem>) {
    if items.is_empty() {
        return;
    }
    let root = program_data_root();
    if fs::create_dir_all(&root).is_err() {
        return;
    }
    let mut grouped: Vec<(PathBuf, String, bool)> = Vec::with_capacity(items.len());
    let mut mirror = String::new();
    for item in items {
        if let Some((_, content, _)) = grouped.iter_mut().find(|(path, _, _)| path == &item.path) {
            content.push_str(&item.line);
        } else {
            grouped.push((item.path, item.line.clone(), false));
        }
        if item.mirror {
            mirror.push_str(&item.line);
        }
    }
    for (path, content, _) in grouped {
        write_log(&path, &content);
    }
    if !mirror.is_empty() {
        write_log(&root.join("optimizer.log"), &mirror);
    }
}

fn write_log(path: &Path, content: &str) {
    let _ = rotate_if_needed(path);
    if let Ok(mut file) = OpenOptions::new().create(true).append(true).open(path) {
        let _ = file.write_all(content.as_bytes());
    }
}

fn rotate_if_needed(path: &Path) -> std::io::Result<()> {
    if !path.is_file() || fs::metadata(path)?.len() < MAX_BYTES {
        return Ok(());
    }
    let parent = path.parent().unwrap_or_else(|| Path::new("."));
    let stem = path
        .file_stem()
        .and_then(|value| value.to_str())
        .unwrap_or("log");
    let extension = path
        .extension()
        .and_then(|value| value.to_str())
        .unwrap_or("");
    for index in (1..ARCHIVE_COUNT).rev() {
        let source = parent.join(format!("{stem}.{index}{extension}"));
        let target = parent.join(format!("{stem}.{}{extension}", index + 1));
        if target.exists() {
            let _ = fs::remove_file(&target);
        }
        if source.exists() {
            let _ = fs::rename(source, target);
        }
    }
    let first = parent.join(format!("{stem}.1{extension}"));
    if first.exists() {
        let _ = fs::remove_file(&first);
    }
    fs::rename(path, first)
}

fn is_hot_module(module: &str) -> bool {
    [
        "performance",
        "perf",
        "navigation",
        "visual-qa",
        "power",
        "hardware",
        "lianli",
        "ai-system",
    ]
    .iter()
    .any(|candidate| module.eq_ignore_ascii_case(candidate))
}

fn local_timestamp() -> String {
    // SAFETY: GetLocalTime nemá argumenty a zapisuje do vrácené hodnoty.
    let time = unsafe { GetLocalTime() };
    format!(
        "{:04}-{:02}-{:02} {:02}:{:02}:{:02}.{:03}",
        time.wYear,
        time.wMonth,
        time.wDay,
        time.wHour,
        time.wMinute,
        time.wSecond,
        time.wMilliseconds
    )
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::panic::{catch_unwind, AssertUnwindSafe};

    #[test]
    fn panic_detail_boxed_reads_the_message_not_the_box() {
        let payload = catch_unwind(AssertUnwindSafe(|| panic!("rampa {}/{}", 6, 10)))
            .expect_err("test panic must unwind");
        assert_eq!(panic_detail_boxed(&payload), "rampa 6/10");
        // Přímá reference na box je ta past, kvůli níž `panic_detail` zůstal
        // soukromý: bez rozbalení zmizí příčina každé paniky.
        assert_eq!(panic_detail(&payload), "non-string panic payload");
    }

    #[test]
    fn panic_detail_reports_payload_without_a_string_message() {
        let payload = catch_unwind(AssertUnwindSafe(|| std::panic::panic_any(42u32)))
            .expect_err("test panic must unwind");
        assert_eq!(panic_detail_boxed(&payload), "non-string panic payload");
        // Past, kvůli které `panic_detail` nesmí zůstat veřejný vstup:
        // reference na box se koercuje na `&dyn Any` nad boxem, ne nad
        // obsahem, takže by každá panika hlásila jen fallback.
        assert_eq!(panic_detail(&payload), "non-string panic payload");
    }
}
