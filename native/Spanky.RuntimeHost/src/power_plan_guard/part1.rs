use super::*;
use super::part2::*;

impl Request {
    pub(super) fn desired(&self, source: Source) -> u32 {
        match source {
            Source::Fixed(value) => value,
            Source::Epp => self.epp,
            Source::CoreMin => self.core_min,
            Source::IncThreshold => self.inc_threshold,
            Source::DecThreshold => self.dec_threshold,
            Source::PerfCheck => self.perf_check,
        }
    }
}

/// Reads the request out of the process arguments, exactly as the scheduled
/// task's `<Arguments>` element carries them. Anything else is refused: the
/// arguments end up in a LocalSystem action, so an unreadable or overlong
/// request must never be interpreted generously.
pub(crate) fn parse(args: &[String]) -> Option<Request> {
    let flag_at = args.iter().position(|arg| arg.eq_ignore_ascii_case(FLAG))?;
    // Flags before the mode would be silently ignored; the application emits the
    // mode first, so this is a contract violation rather than a variant.
    if flag_at != 0 {
        return None;
    }
    let values = &args[flag_at + 1..];
    if values.len() != 6 {
        return None;
    }
    let scheme = PowerGuid::parse(values.first()?).ok()?;
    let [epp, core_min, inc_threshold, dec_threshold, perf_check] = [
        percent(values.get(1)?)?,
        percent(values.get(2)?)?,
        percent(values.get(3)?)?,
        percent(values.get(4)?)?,
        millis(values.get(5)?)?,
    ];
    Some(Request {
        scheme,
        epp,
        core_min,
        inc_threshold,
        dec_threshold,
        perf_check,
    })
}

/// A throttle or preference percentage: plain decimal digits, at most 100. Every
/// branch of the profile table stays inside that range, and a larger number
/// would be a corrupted argument rather than a profile choice - Windows clamps
/// silently, which is exactly the kind of drift this guard exists to catch.
pub(super) fn percent(text: &str) -> Option<u32> {
    let value = decimal(text)?;
    (value <= 100).then_some(value)
}

/// A check interval in milliseconds: plain decimal digits. The unit has no
/// percentage meaning, so only the numeric form is validated here.
pub(super) fn millis(text: &str) -> Option<u32> {
    decimal(text)
}

/// Rejects signs, separators and non-ASCII digits: `u32::from_str` would accept
/// `+5`, and a signed token has no place in a power setting argument.
pub(super) fn decimal(text: &str) -> Option<u32> {
    if text.is_empty() || !text.bytes().all(|byte| byte.is_ascii_digit()) {
        return None;
    }
    text.parse::<u32>().ok()
}

pub fn status_path() -> PathBuf {
    paths::program_data_root().join("power-plan-guard-status.log")
}

/// Appends one timestamped record. The file is opened per record, so a run that
/// dies half way leaves at most the record it was writing, which the application
/// already treats as an incomplete tail.
pub(super) fn record(line: &str) -> io::Result<()> {
    let path = status_path();
    if let Some(parent) = path.parent() {
        std::fs::create_dir_all(parent)?;
    }
    let stamp = DotNetDateTime::utc_now().to_roundtrip();
    let mut payload = String::with_capacity(stamp.len() + line.len() + 5);
    payload.push('[');
    payload.push_str(&stamp);
    payload.push_str("] ");
    payload.push_str(line);
    payload.push_str("\r\n");
    let mut file = OpenOptions::new().create(true).append(true).open(&path)?;
    file.write_all(payload.as_bytes())?;
    file.flush()
}

/// Runs the guard for one scheduled launch and returns the process exit code.
pub fn run(args: &[String], native: &NativeCore, cancellation: &CancellationToken) -> i32 {
    let Some(request) = parse(args) else {
        logging::error(
            "power-guard",
            "Odmítnut požadavek power plan guardu: neočekávané argumenty",
            None,
        );
        return EXIT_INVALID_REQUEST;
    };
    match guard(native, cancellation, request) {
        Ok(code) => code,
        Err(error) => {
            // A failure that stops the run before it can report a reason is the
            // one case where the status log stays silent, so the host log has
            // to carry it instead.
            logging::error(
                "power-guard",
                format!("Power plan guard selhal guid={}", request.scheme),
                Some(&error),
            );
            let _ = record(&format!(
                "FAIL guid={} reason=host-error detail={}",
                request.scheme,
                one_line(&error.to_string())
            ));
            EXIT_SETTING_FAILED
        }
    }
}

/// Keeps one record on one line. The application reads the log from its tail and
/// counts records by newline, so a cause that carried CR, LF or a NUL (an OS
/// error text can) would either split this record or hide the previous one.
pub(super) fn one_line(text: &str) -> String {
    text.chars()
        .map(|ch| if ch.is_control() { ' ' } else { ch })
        .collect::<String>()
        .trim()
        .chars()
        .take(200)
        .collect()
}

pub(super) fn guard(
    native: &NativeCore,
    cancellation: &CancellationToken,
    request: Request,
) -> io::Result<i32> {
    let scheme = request.scheme;
    // Boot and logon tasks can overlap on a fast machine. One run at a time
    // keeps the appended records whole, and the second run then reads the
    // values the first one just wrote.
    let _lock =
        sync::acquire_path_file_lock(&status_path(), cancellation)?.ok_or_else(cancelled)?;

    if !native.has_power_scheme(&scheme)? {
        record(&format!("FAIL guid={scheme} reason=plan-missing"))?;
        return Ok(EXIT_PLAN_MISSING);
    }

    let Some(repaired) = republish_settings(native, &scheme, &request, cancellation)? else {
        return Ok(EXIT_SETTING_FAILED);
    };

    match activate_scheme(native, &scheme, cancellation, repaired)? {
        Activated::Confirmed => Ok(0),
        Activated::Refused(code) => Ok(code),
        Activated::Mismatch(read_back) => {
            // The guid that won is printed because a competing activator - a
            // second plan, a logon script, Windows itself - is the only way
            // this happens, and "which plan" is the first question such a
            // report has to answer.
            record(&format!(
                "FAIL guid={scheme} reason=active-readback-mismatch actual={}",
                read_back.map_or_else(|| "none".to_owned(), |found| found.to_string())
            ))?;
            Ok(EXIT_ACTIVE_MISMATCH)
        }
    }
}

/// The table's two guids, or the reason an entry cannot be used at all. Every
/// entry is a literal, so this only fires if the table itself was mistyped.
pub(super) fn decode_setting(setting: &Setting) -> Result<(PowerGuid, PowerGuid), &'static str> {
    let subgroup = PowerGuid::parse(setting.subgroup).map_err(|_| "invalid-subgroup-guid")?;
    let guid = PowerGuid::parse(setting.guid).map_err(|_| "invalid-setting-guid")?;
    Ok((subgroup, guid))
}

/// Applies every setting in table order and counts the repairs. `None` means the
/// run has to stop with `EXIT_SETTING_FAILED`; the refusing record is already
/// written by then.
pub(super) fn republish_settings(
    native: &NativeCore,
    scheme: &PowerGuid,
    request: &Request,
    cancellation: &CancellationToken,
) -> io::Result<Option<u32>> {
    let mut repaired = 0u32;
    for setting in SETTINGS {
        if cancellation.is_cancelled() {
            record(&format!("FAIL guid={scheme} reason=cancelled"))?;
            return Ok(None);
        }
        let (subgroup, guid) = match decode_setting(&setting) {
            Ok(pair) => pair,
            Err(reason) => {
                record(&format!("FAIL guid={scheme} reason={reason}"))?;
                return Ok(None);
            }
        };
        let desired = request.desired(setting.source);
        match ensure_setting(native, scheme, &subgroup, &guid, setting.label, desired)? {
            Outcome::Already => {}
            Outcome::Repaired => repaired += 1,
            Outcome::Failed => return Ok(None),
        }
    }
    Ok(Some(repaired))
}
