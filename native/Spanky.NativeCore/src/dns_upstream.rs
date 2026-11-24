//! Parses the upstream DNS catalog text without the managed regex engine.
//!
//! The source is a file downloaded from the network: the upstream project's
//! own C# service, whose resolver table lives in `CreateUdpTcp("addr",
//! "Provider", port)` style call sites. Reading a table out of untrusted text
//! is the one place in the DNS path where the shape of the input is not ours,
//! so the four scans, the port defaults, the HTTPS gate and the
//! de-duplication answer here.
//! `devtools/probe-dns-upstream-native.ps1` runs this over the live document
//! and over synthetic call sites and compares every field with the managed
//! expression it replaced.
//!
//! Rows leave as `protocol\taddress\tport\ttls_host\tprovider\n`, with the
//! protocol spelled the way the managed enum prints it, because the managed
//! caller rebuilds both the record and its de-duplication key from that name.
//! A port the managed `int.TryParse` would not have accepted is reported as
//! the protocol default, so the row survives exactly where it used to.

/// One parsed call site before validity and de-duplication.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Row {
    pub protocol: &'static str,
    pub address: String,
    pub port: i32,
    pub tls_host: String,
    pub provider: String,
}

/// `"A"` starting exactly at `from`; the span never crosses a quote and, with
/// `allow_empty` false, reproduces `[^"]+`.
fn quoted(source: &str, from: usize, allow_empty: bool) -> Option<(String, usize)> {
    if source.as_bytes().get(from) != Some(&b'"') {
        return None;
    }
    let start = from + 1;
    let end = source[start..].find('"')? + start;
    if end == start && !allow_empty {
        return None;
    }
    Some((source[start..end].to_string(), end + 1))
}

/// `\s*,\s*` between two arguments.
fn comma(source: &str, from: usize) -> Option<usize> {
    let at = skip_space(source, from);
    if source.as_bytes().get(at) != Some(&b',') {
        return None;
    }
    Some(skip_space(source, at + 1))
}

fn skip_space(source: &str, from: usize) -> usize {
    for (index, c) in source[from..].char_indices() {
        if !c.is_whitespace() {
            return from + index;
        }
    }
    source.len()
}

/// `(?:\s*,\s*(\d+))?\)` - whitespace belongs inside the optional group, so a
/// parenthesis may only be skipped when the comma it belongs to follows.
/// Returns the digits as the managed `int.TryParse` would have left them and
/// the position after the closing parenthesis.
fn optional_port_then_close(source: &str, from: usize) -> Option<(Option<i32>, usize)> {
    let after_space = skip_space(source, from);
    if source.as_bytes().get(after_space) != Some(&b',') {
        return expect_close(source, from).map(|next| (None, next));
    }
    let digits_start = skip_space(source, after_space + 1);
    let digits_end = source.as_bytes()[digits_start..]
        .iter()
        .position(|b| !b.is_ascii_digit())
        .map(|n| digits_start + n)
        .unwrap_or(source.len());
    if digits_end == digits_start {
        // `\d+` needs a digit; without one neither the group nor the
        // parenthesis can match here.
        return None;
    }
    let port = source[digits_start..digits_end].parse::<i32>().ok();
    expect_close(source, digits_end).map(|next| (port, next))
}

fn expect_close(source: &str, from: usize) -> Option<usize> {
    match source.as_bytes().get(from) {
        Some(&b')') => Some(from + 1),
        _ => None,
    }
}

/// Walks every occurrence of `name` and lets `read` take the arguments.
/// A call site that does not match resumes at the end of the literal, which
/// is what the managed engine's leftmost search arrives at too.
fn scan(source: &str, name: &str, mut read: impl FnMut(&str, usize) -> Option<usize>) {
    let mut at = 0usize;
    while let Some(hit) = source[at..].find(name) {
        let after = at + hit + name.len();
        match read(source, after) {
            Some(next) => at = next,
            None => at = after,
        }
    }
}

/// `https://host[:port]` as far as the DNS catalog needs it: the managed
/// `Uri.TryCreate(..., Absolute)` verdict plus the port `Uri.Port` returned.
///
/// Only an HTTPS endpoint can survive the managed validity check, so a string
/// the .NET parser would have accepted under another scheme is reported as
/// rejected here - the caller dropped those rows anyway.
fn https_endpoint_port(text: &str) -> Option<i32> {
    // The managed parser trims surrounding white space, reads a backslash as
    // the separator it is for a hierarchical scheme, and refuses anything that
    // still contains white space inside the authority.
    let trimmed = text.trim();
    let normalized;
    let trimmed = if trimmed.contains('\\') {
        normalized = trimmed.replace('\\', "/");
        normalized.as_str()
    } else {
        trimmed
    };
    let (scheme, rest) = trimmed.split_once(':')?;
    if !is_scheme(scheme) || !scheme.eq_ignore_ascii_case("https") {
        return None;
    }
    let rest = rest.strip_prefix("//")?;
    let authority_end = rest.find(['/', '?', '#']).unwrap_or(rest.len());
    let authority = &rest[..authority_end];
    if authority.chars().any(char::is_whitespace) {
        return None;
    }
    // Credentials, when present, are not part of the host the URI reports.
    let authority = match authority.rsplit_once('@') {
        Some((_, host)) => host,
        None => authority,
    };
    let (host, port) = split_host_and_port(authority)?;
    if !is_valid_host(host) {
        return None;
    }
    Some(port.unwrap_or(443))
}

fn is_scheme(scheme: &str) -> bool {
    let mut chars = scheme.chars();
    match chars.next() {
        Some(first) if first.is_ascii_alphabetic() => {}
        _ => return false,
    }
    chars.all(|c| c.is_ascii_alphanumeric() || c == '-' || c == '+' || c == '.')
}

fn split_host_and_port(authority: &str) -> Option<(&str, Option<i32>)> {
    if let Some(rest) = authority.strip_prefix('[') {
        // A bracketed literal keeps its brackets as part of the host the
        // managed URI reports, and an empty port after the colon means the
        // scheme default rather than a broken address.
        let (inner, tail) = rest.split_once(']')?;
        if inner.is_empty() || (!tail.is_empty() && !tail.starts_with(':')) {
            return None;
        }
        let port = match tail {
            "" => None,
            ":" => None,
            _ => Some(parse_port(&tail[1..])?),
        };
        return Some((&authority[..authority.len() - tail.len()], port));
    }
    match authority.rsplit_once(':') {
        Some((host, "")) => Some((host, None)),
        Some((host, port)) => Some((host, Some(parse_port(port)?))),
        None => Some((authority, None)),
    }
}

/// A port is digits that fit 16 bits; anything else makes the URI invalid.
fn parse_port(text: &str) -> Option<i32> {
    if text.is_empty() || !text.bytes().all(|b| b.is_ascii_digit()) {
        return None;
    }
    let value: i32 = text.parse().ok()?;
    (value <= 65_535).then_some(value)
}

fn is_valid_host(host: &str) -> bool {
    if host.is_empty() {
        return false;
    }
    if host.starts_with('[') {
        return host.len() > 2 && host.ends_with(']');
    }
    // Characters a DNS label or an IPv4 literal can hold, escapes that are
    // well-formed, and the non-ASCII bytes of an IDN label, which the managed
    // parser takes as it is.
    let bytes = host.as_bytes();
    let mut at = 0usize;
    while at < bytes.len() {
        let b = bytes[at];
        if b == b'%' {
            if at + 2 >= bytes.len()
                || !bytes[at + 1].is_ascii_hexdigit()
                || !bytes[at + 2].is_ascii_hexdigit()
            {
                return false;
            }
            at += 3;
            continue;
        }
        if b < 0x80 && !(b.is_ascii_alphanumeric() || matches!(b, b'-' | b'.' | b'_' | b'~')) {
            return false;
        }
        at += 1;
    }
    true
}

/// The managed catalog builder: four passes in the managed order, then
/// validity, then the first row for each case-insensitive key.
pub fn parse(source: &str) -> Vec<Row> {
    let mut rows: Vec<Row> = Vec::new();

    scan(source, "CreateUdpTcp(", |source, after| {
        read_two_quoted(source, after, false, |address, provider, port| {
            rows.push(Row {
                protocol: "UdpTcp",
                port: port.unwrap_or(53),
                tls_host: String::new(),
                address,
                provider,
            });
        })
    });

    scan(source, "CreateDoh(", |source, after| {
        let (endpoint, after_endpoint) = quoted(source, after, false)?;
        let at = comma(source, after_endpoint)?;
        let (provider, after_provider) = quoted(source, at, false)?;
        // No white space is allowed between the closing quote and the
        // parenthesis, which is how the managed pattern reads.
        let next = expect_close(source, after_provider)?;
        rows.push(Row {
            protocol: "Doh",
            port: https_endpoint_port(&endpoint).unwrap_or(-1),
            tls_host: String::new(),
            address: endpoint,
            provider,
        });
        Some(next)
    });

    scan(source, "CreateDot(", |source, after| {
        let (address, a) = quoted(source, after, false)?;
        let a = comma(source, a)?;
        let (tls_host, a) = quoted(source, a, false)?;
        let a = comma(source, a)?;
        let (provider, a) = quoted(source, a, false)?;
        let (port, next) = optional_port_then_close(source, a)?;
        rows.push(Row {
            protocol: "Dot",
            port: port.unwrap_or(853),
            tls_host,
            address,
            provider,
        });
        Some(next)
    });

    scan(source, "CreateDoq(", |source, after| {
        let (address, a) = quoted(source, after, false)?;
        let a = comma(source, a)?;
        let (provider, a) = quoted(source, a, false)?;
        // `(?:\s*,\s*"([^"]*)")?(?:\s*,\s*(\d+))?\)` - the TLS host is the
        // only quoted argument that may be empty.
        let mut tls_host = String::new();
        let mut cursor = a;
        if source.as_bytes().get(skip_space(source, a)) == Some(&b',') {
            let after_comma = skip_space(source, skip_space(source, a) + 1);
            if source.as_bytes().get(after_comma) == Some(&b'"') {
                let (value, next) = quoted(source, after_comma, true)?;
                tls_host = value;
                cursor = next;
            }
        }
        let (port, next) = optional_port_then_close(source, cursor)?;
        let tls_host = if tls_host.trim().is_empty() {
            address.clone()
        } else {
            tls_host
        };
        rows.push(Row {
            protocol: "Doq",
            port: port.unwrap_or(853),
            tls_host,
            address,
            provider,
        });
        Some(next)
    });

    let mut kept: Vec<Row> = Vec::with_capacity(rows.len());
    let mut seen: std::collections::HashSet<String> = std::collections::HashSet::new();
    for row in rows {
        if !is_valid(&row) {
            continue;
        }
        if !seen.insert(collapse_key(&row)) {
            continue;
        }
        kept.push(row);
    }
    kept
}

fn read_two_quoted(
    source: &str,
    after: usize,
    allow_empty: bool,
    emit: impl FnOnce(String, String, Option<i32>),
) -> Option<usize> {
    let (first, a) = quoted(source, after, allow_empty)?;
    let a = comma(source, a)?;
    let (second, a) = quoted(source, a, allow_empty)?;
    let (port, next) = optional_port_then_close(source, a)?;
    emit(first, second, port);
    Some(next)
}

/// `IsValid` in the managed catalog.
///
/// The managed version re-parses a DoH endpoint; here the builder already put
/// the port that parse produced into the row, and an endpoint the managed
/// validity check would have rejected left `-1` behind, which the range check
/// below drops. Re-parsing would only duplicate that work.
fn is_valid(row: &Row) -> bool {
    if row.provider.trim().is_empty() || row.address.trim().is_empty() {
        return false;
    }
    (1..=65_535).contains(&row.port)
}

/// The managed de-duplication key `protocol|address|port|tls_host`, folded the
/// way `StringComparer.OrdinalIgnoreCase` folds it: one character in, one
/// character out, so a full case mapping cannot lengthen the key the way
/// `to_lowercase` would.
fn collapse_key(row: &Row) -> String {
    let mut key = String::with_capacity(row.address.len() + row.tls_host.len() + 32);
    for part in [row.protocol, row.address.as_str()] {
        for c in part.chars() {
            key.push(c.to_lowercase().next().unwrap_or(c));
        }
        key.push('|');
    }
    key.push_str(&row.port.to_string());
    key.push('|');
    for c in row.tls_host.chars() {
        key.push(c.to_lowercase().next().unwrap_or(c));
    }
    key
}

/// The rows as UTF-8 `protocol\taddress\tport\ttls_host\tprovider\n`, or `None`
/// when a captured argument holds a tab or a newline. Those characters are
/// legal inside `[^"]+`, so the row format cannot carry them and the caller
/// parses the document itself instead of seeing a truncated table.
pub fn rows(source: &str) -> Option<Vec<u8>> {
    let mut text = String::new();
    for row in parse(source) {
        for field in [&row.address, &row.tls_host, &row.provider] {
            if field.contains(['\t', '\n', '\r']) {
                return None;
            }
        }
        text.push_str(row.protocol);
        text.push('\t');
        text.push_str(&row.address);
        text.push('\t');
        text.push_str(&row.port.to_string());
        text.push('\t');
        text.push_str(&row.tls_host);
        text.push('\t');
        text.push_str(&row.provider);
        text.push('\n');
    }
    Some(text.into_bytes())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn udp_tcp_arguments_are_address_then_provider() {
        let rows = parse(r#"CreateUdpTcp("1.1.1.1", "Cloudflare", 53)"#);
        assert_eq!(rows.len(), 1);
        assert_eq!(rows[0].address, "1.1.1.1");
        assert_eq!(rows[0].provider, "Cloudflare");
        assert_eq!(rows[0].port, 53);
    }

    #[test]
    fn missing_port_falls_back_to_the_protocol_default() {
        assert_eq!(parse(r#"CreateUdpTcp("9.9.9.9", "Quad9")"#)[0].port, 53);
        let rows = parse(r#"CreateDot("dns.google", "dns.google", "Google")"#);
        assert_eq!(rows[0].port, 853);
        assert_eq!(rows[0].tls_host, "dns.google");
    }

    #[test]
    fn a_port_too_large_for_int_keeps_the_default() {
        // int.TryParse fails, so the row survives on the protocol default.
        assert_eq!(
            parse(r#"CreateUdpTcp("9.9.9.9", "Quad9", 4294967296)"#)[0].port,
            53
        );
        assert_eq!(parse(r#"CreateUdpTcp("9.9.9.9", "Quad9", 70000)"#).len(), 0);
    }

    #[test]
    fn only_https_endpoints_are_kept() {
        assert_eq!(
            parse(r#"CreateDoh("dns.google/dns-query", "Google")"#).len(),
            0
        );
        assert_eq!(
            parse(r#"CreateDoh("http://dns.google", "Google")"#).len(),
            0
        );
        assert_eq!(
            parse(r#"CreateDoh("https://dns.google", "Google")"#)[0].port,
            443
        );
        assert_eq!(
            parse(r#"CreateDoh("https://dns.google:8443", "Google")"#)[0].port,
            8443
        );
    }

    #[test]
    fn white_space_before_the_parenthesis_is_not_allowed() {
        assert_eq!(
            parse(r#"CreateDoh("https://dns.google", "Google" )"#).len(),
            0
        );
    }

    #[test]
    fn duplicate_key_keeps_the_first_row() {
        let rows = parse(
            r#"CreateUdpTcp("1.1.1.1", "Cloudflare")
               CreateUdpTcp("1.1.1.1", "CLOUDFLARE DUP")"#,
        );
        assert_eq!(rows.len(), 1);
        assert_eq!(rows[0].provider, "Cloudflare");
    }

    #[test]
    fn doq_without_tls_host_reuses_the_address() {
        assert_eq!(
            parse(r#"CreateDoq("dns.google", "Google")"#)[0].tls_host,
            "dns.google"
        );
        assert_eq!(
            parse(r#"CreateDoq("dns.google", "Google", "", 853)"#)[0].tls_host,
            "dns.google"
        );
        assert_eq!(
            parse(r#"CreateDoq("185.228.68.9", "AdGuard", "adguard-dns.io", 853)"#)[0].tls_host,
            "adguard-dns.io"
        );
    }

    #[test]
    fn the_key_folds_case_but_not_length() {
        let left = parse(r#"CreateUdpTcp("1.1.1.1", "One")"#)[0].clone();
        let right = parse(r#"CreateUdpTcp("1.1.1.1", "Two")"#)[0].clone();
        assert_eq!(collapse_key(&left), collapse_key(&right));
        let other = parse(r#"CreateUdpTcp("9.9.9.9", "One")"#)[0].clone();
        assert_ne!(collapse_key(&left), collapse_key(&other));
    }

    #[test]
    fn a_control_character_in_an_argument_is_not_encoded() {
        // The managed pattern takes it, so the row format cannot carry it.
        assert!(rows(r#"CreateUdpTcp("8.8.8.8", "Goog	tab")"#).is_none());
        assert!(
            rows(
                r#"CreateUdpTcp("8.8.8.8", "Goog
line")"#
            )
            .is_none()
        );
        assert!(rows(r#"CreateUdpTcp("8.8.8.8", "Cloudflare")"#).is_some());
    }
}
