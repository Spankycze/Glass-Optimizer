//! Pure GitHub release manifest binding & semantic version comparison rules
//! for `AppUpdateService` (Wave 15, ABI `0x000D9300`).

use std::panic::{AssertUnwindSafe, catch_unwind};

const OFFICIAL_PREFIX: &str = "https://github.com/Spankycze/Glass-Optimizer/releases/download/";
const OFFICIAL_PREFIX_PORT: &str =
    "https://github.com:443/Spankycze/Glass-Optimizer/releases/download/";

#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub(crate) struct DotNetVersion {
    pub major: i32,
    pub minor: i32,
    pub build: i32,
    pub revision: i32,
}

#[inline]
const fn to_ascii_lower_u16(unit: u16) -> u16 {
    if unit >= b'A' as u16 && unit <= b'Z' as u16 {
        unit + 32
    } else {
        unit
    }
}

#[inline]
fn eq_ascii_ignore_case(a: &[u16], b: &[u16]) -> bool {
    if a.len() != b.len() {
        return false;
    }
    a.iter()
        .zip(b.iter())
        .all(|(&x, &y)| to_ascii_lower_u16(x) == to_ascii_lower_u16(y))
}

#[inline]
fn starts_with_ascii_ignore_case_str(units: &[u16], prefix: &str) -> bool {
    let bytes = prefix.as_bytes();
    if units.len() < bytes.len() {
        return false;
    }
    units[..bytes.len()]
        .iter()
        .zip(bytes.iter())
        .all(|(&u, &b)| to_ascii_lower_u16(u) == to_ascii_lower_u16(u16::from(b)))
}

fn trim_ascii_whitespace(mut units: &[u16]) -> &[u16] {
    while let Some(&first) = units.first() {
        if first == b' ' as u16
            || first == b'\t' as u16
            || first == b'\r' as u16
            || first == b'\n' as u16
        {
            units = &units[1..];
        } else {
            break;
        }
    }
    while let Some(&last) = units.last() {
        if last == b' ' as u16
            || last == b'\t' as u16
            || last == b'\r' as u16
            || last == b'\n' as u16
        {
            units = &units[..units.len() - 1];
        } else {
            break;
        }
    }
    units
}

fn parse_u16_i32_component(units: &[u16]) -> Option<i32> {
    let trimmed = trim_ascii_whitespace(units);
    if trimmed.is_empty() {
        return None;
    }
    let mut acc: i64 = 0;
    for &u in trimmed {
        if u < b'0' as u16 || u > b'9' as u16 {
            return None;
        }
        acc = acc * 10 + i64::from(u - b'0' as u16);
        if acc > i64::from(i32::MAX) {
            return None;
        }
    }
    Some(acc as i32)
}

pub(crate) fn parse_dotnet_version(units: &[u16]) -> Option<DotNetVersion> {
    let trimmed = trim_ascii_whitespace(units);
    if trimmed.is_empty() {
        return None;
    }
    let mut parts = [-1i32; 4];
    let mut count = 0usize;
    let mut start = 0usize;
    for (i, &u) in trimmed.iter().enumerate() {
        if u == b'.' as u16 {
            if count >= 4 {
                return None;
            }
            parts[count] = parse_u16_i32_component(&trimmed[start..i])?;
            count += 1;
            start = i + 1;
        }
    }
    if count >= 4 {
        return None;
    }
    parts[count] = parse_u16_i32_component(&trimmed[start..])?;
    count += 1;
    if count < 2 {
        return None;
    }
    Some(DotNetVersion {
        major: parts[0],
        minor: parts[1],
        build: parts[2],
        revision: parts[3],
    })
}

pub(crate) fn has_official_github_binding(
    url: &[u16],
    sig: &[u16],
    version: &[u16],
    installer_name: &[u16],
) -> bool {
    if url.is_empty() || sig.is_empty() || installer_name.is_empty() {
        return false;
    }
    if !eq_ascii_ignore_case(url, sig) {
        return false;
    }
    let Some(rest) = official_release_rest(url) else {
        return false;
    };
    // Must be exactly `<tag>/<installer_name>` with no query, fragment, or extra slashes.
    let Some((tag, file)) = split_release_path(rest) else {
        return false;
    };
    if tag.is_empty() || !eq_ascii_ignore_case(file, installer_name) {
        return false;
    }
    binding_versions_match(trim_tag_v_prefix(tag), version)
}

/// Everything after the official download prefix, with or without the explicit port.
fn official_release_rest(url: &[u16]) -> Option<&[u16]> {
    if starts_with_ascii_ignore_case_str(url, OFFICIAL_PREFIX) {
        return Some(&url[OFFICIAL_PREFIX.len()..]);
    }
    starts_with_ascii_ignore_case_str(url, OFFICIAL_PREFIX_PORT)
        .then(|| &url[OFFICIAL_PREFIX_PORT.len()..])
}

/// Splits `<tag>/<file>`; a query, a fragment or a second slash is refused.
fn split_release_path(rest: &[u16]) -> Option<(&[u16], &[u16])> {
    let mut slash = None;
    for (index, &unit) in rest.iter().enumerate() {
        if unit == b'?' as u16 || unit == b'#' as u16 {
            return None;
        }
        if unit != b'/' as u16 {
            continue;
        }
        if slash.is_some() {
            return None;
        }
        slash = Some(index);
    }
    let slash = slash?;
    Some((&rest[..slash], &rest[slash + 1..]))
}

fn trim_tag_v_prefix(mut tag: &[u16]) -> &[u16] {
    while let Some(&first) = tag.first() {
        if first != b'v' as u16 && first != b'V' as u16 {
            break;
        }
        tag = &tag[1..];
    }
    tag
}

fn binding_versions_match(tag: &[u16], version: &[u16]) -> bool {
    let (Some(release), Some(manifest)) =
        (parse_dotnet_version(tag), parse_dotnet_version(version))
    else {
        return false;
    };
    release == manifest
}

unsafe fn slice_from_raw<'a>(ptr: *const u16, len: i32) -> Option<&'a [u16]> {
    if len < 0 {
        return None;
    }
    if len == 0 {
        return Some(&[]);
    }
    if ptr.is_null() {
        return None;
    }
    Some(std::slice::from_raw_parts(ptr, len as usize))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_update_is_newer_version(
    remote_ptr: *const u16,
    remote_len: i32,
    installed_ptr: *const u16,
    installed_len: i32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(remote), Some(installed)) = (
            slice_from_raw(remote_ptr, remote_len),
            slice_from_raw(installed_ptr, installed_len),
        ) else {
            return -1;
        };
        let (Some(r), Some(i)) = (
            parse_dotnet_version(remote),
            parse_dotnet_version(installed),
        ) else {
            return 0;
        };
        if r > i { 1 } else { 0 }
    }))
    .unwrap_or(-1)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_update_has_official_github_binding(
    url_ptr: *const u16,
    url_len: i32,
    sig_ptr: *const u16,
    sig_len: i32,
    version_ptr: *const u16,
    version_len: i32,
    installer_name_ptr: *const u16,
    installer_name_len: i32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(url), Some(sig), Some(version), Some(installer_name)) = (
            slice_from_raw(url_ptr, url_len),
            slice_from_raw(sig_ptr, sig_len),
            slice_from_raw(version_ptr, version_len),
            slice_from_raw(installer_name_ptr, installer_name_len),
        ) else {
            return -1;
        };
        if has_official_github_binding(url, sig, version, installer_name) {
            1
        } else {
            0
        }
    }))
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn u16s(s: &str) -> Vec<u16> {
        s.encode_utf16().collect()
    }

    #[test]
    fn dotnet_version_parsing_and_comparison_match_clr() {
        let v1 = parse_dotnet_version(&u16s("17.298")).expect("2-part");
        let v2 = parse_dotnet_version(&u16s("17.298.0")).expect("3-part");
        let v3 = parse_dotnet_version(&u16s("17.299.0")).expect("3-part newer");
        assert_ne!(v1, v2);
        assert!(v3 > v2);
        assert!(v2 > v1);
        assert!(parse_dotnet_version(&u16s("17")).is_none());
        assert!(parse_dotnet_version(&u16s("1.2.3.4.5")).is_none());
        assert!(parse_dotnet_version(&u16s("1.2.a")).is_none());
    }

    #[test]
    fn release_path_splitting_refuses_queries_fragments_and_extra_slashes() {
        let tag = u16s("v17.298.0");
        let file = u16s("Glass_Optimizer_Setup_Compact.exe");
        let joined = u16s("v17.298.0/Glass_Optimizer_Setup_Compact.exe");
        assert_eq!(
            split_release_path(&joined),
            Some((tag.as_slice(), file.as_slice()))
        );

        for rejected in [
            "v17.298.0/Glass.exe?raw=1",
            "v17.298.0/Glass.exe#top",
            "v17.298.0/a/b",
            "v17.298.0",
            "",
        ] {
            assert_eq!(split_release_path(&u16s(rejected)), None, "case {rejected}");
        }

        assert_eq!(trim_tag_v_prefix(&u16s("vv17.298.0")), u16s("17.298.0"));
        assert_eq!(trim_tag_v_prefix(&u16s("V17.298.0")), u16s("17.298.0"));
        assert_eq!(trim_tag_v_prefix(&u16s("17.298.0")), u16s("17.298.0"));
        assert_eq!(trim_tag_v_prefix(&u16s("v")), Vec::<u16>::new());
    }

    #[test]
    fn only_the_official_download_prefix_is_accepted() {
        let good =
            u16s("https://github.com/Spankycze/Glass-Optimizer/releases/download/v1/app.exe");
        assert_eq!(
            official_release_rest(&good),
            Some(u16s("v1/app.exe").as_slice())
        );

        let port =
            u16s("https://github.com:443/Spankycze/Glass-Optimizer/releases/download/v1/app.exe");
        assert_eq!(
            official_release_rest(&port),
            Some(u16s("v1/app.exe").as_slice())
        );

        let raw = u16s("https://github.com/Spankycze/Glass-Optimizer/raw/v1/app.exe");
        assert_eq!(official_release_rest(&raw), None);
    }

    #[test]
    fn official_github_binding_enforces_host_path_sig_and_exact_version() {
        let installer = u16s("Glass_Optimizer_Setup_Compact.exe");
        let good_url = u16s(
            "https://github.com/Spankycze/Glass-Optimizer/releases/download/v17.298.0/Glass_Optimizer_Setup_Compact.exe",
        );
        let good_sig = u16s(
            "HTTPS://GITHUB.COM/spankycze/glass-optimizer/releases/download/V17.298.0/glass_optimizer_setup_compact.exe",
        );
        let version = u16s("17.298.0");
        assert!(has_official_github_binding(
            &good_url, &good_sig, &version, &installer
        ));

        let mismatched_ver = u16s("17.298");
        assert!(!has_official_github_binding(
            &good_url,
            &good_sig,
            &mismatched_ver,
            &installer
        ));

        let with_query = u16s(
            "https://github.com/Spankycze/Glass-Optimizer/releases/download/v17.298.0/Glass_Optimizer_Setup_Compact.exe?raw=1",
        );
        assert!(!has_official_github_binding(
            &with_query,
            &with_query,
            &version,
            &installer
        ));

        let wrong_host = u16s(
            "https://evil.com/Spankycze/Glass-Optimizer/releases/download/v17.298.0/Glass_Optimizer_Setup_Compact.exe",
        );
        assert!(!has_official_github_binding(
            &wrong_host,
            &wrong_host,
            &version,
            &installer
        ));
    }
}
