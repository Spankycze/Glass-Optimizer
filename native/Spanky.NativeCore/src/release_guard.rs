//! Where an update is allowed to come from, answered by the core.
//!
//! Two gates decide whether the application trusts something it is about to
//! write to disk and run: the updater accepts a GitHub asset only when its
//! download URL is under the project's own release path, and the upstream
//! tweak importer accepts a snapshot only when the commit it claims is a
//! canonical forty-digit SHA-1. Both are pure functions of one text the caller
//! already holds, so they are the boundary the port law allows: the answer has
//! to be fail-closed.
//!
//! The commit test reads no case table at all - `Uri.IsHexDigit` names the
//! three ASCII ranges itself. The URL test compares ignore-case against a
//! sixty-three unit ASCII prefix, and the measured runtime never folds a unit
//! at or above U+0080 into an ASCII letter, so a prefix unit outside ASCII
//! cannot match and the answer is `false` for it without consulting a table.
//! `devtools/probe-guards-native.ps1` sweeps that claim over the whole BMP
//! rather than trusting it.

use crate::upgrade_table::fold_unit;

/// The literal prefix `AppUpdateService` requires of the asset it will offer:
/// the only place an installer this application runs is allowed to come from.
const INSTALLER_PREFIX: &str = "https://github.com/Spankycze/Glass-Optimizer/releases/download/";

/// `WinUtilServicePolicy.IsCommit`: the shape of a git object id.
const COMMIT_LENGTH: usize = 40;

/// `Uri.IsHexDigit`.
fn is_hex_digit(unit: u16) -> bool {
    matches!(unit, 0x0030..=0x0039 | 0x0061..=0x0066 | 0x0041..=0x0046)
}

/// `installerUrl.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)` for the
/// official release path, so that a redirect, a fork or a plain `http:` URL is
/// rejected before anything is downloaded.
pub fn installer_url_is_official(units: &[u16]) -> bool {
    units.len() >= INSTALLER_PREFIX.len()
        && units[..INSTALLER_PREFIX.len()]
            .iter()
            .zip(INSTALLER_PREFIX.as_bytes())
            .all(|(&unit, wanted)| {
                unit < 0x0080 && fold_unit(unit) == fold_unit(u16::from(*wanted))
            })
}

/// `commit is { Length: 40 } && commit.All(Uri.IsHexDigit)`: the upstream
/// source is identified by a full object id and by nothing shorter.
pub fn git_commit_is_canonical(units: &[u16]) -> bool {
    units.len() == COMMIT_LENGTH && units.iter().all(|&unit| is_hex_digit(unit))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn units(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    fn official(text: &str) -> bool {
        installer_url_is_official(&units(text))
    }

    fn commit(text: &str) -> bool {
        git_commit_is_canonical(&units(text))
    }

    #[test]
    fn the_official_release_path_is_accepted_in_any_ascii_case() {
        assert!(official(
            "https://github.com/Spankycze/Glass-Optimizer/releases/download/17.102.0/Glass_Optimizer_Setup_Compact.exe"
        ));
        assert!(official(
            "HTTPS://GITHUB.COM/SPANKYCZE/GLASS-OPTIMIZER/RELEASES/DOWNLOAD/X/A.EXE"
        ));
        // The prefix alone is enough: the managed rule never reads the rest.
        assert!(official(INSTALLER_PREFIX));
    }

    #[test]
    fn anything_else_about_the_origin_is_rejected() {
        for url in [
            "",
            "http://github.com/Spankycze/Glass-Optimizer/releases/download/1/a.exe",
            "https://github.com/Spankycze/Glass-Optimizer/releases/download",
            "https://github.com/Spankycze/Glass-Optimizer/releases/downloadX/a.exe",
            "https://github.com/someone-else/Glass-Optimizer/releases/download/1/a.exe",
            "https://evil.example/?u=https://github.com/Spankycze/Glass-Optimizer/releases/download/",
            "https://github.com/Spankycze\\Glass-Optimizer/releases/download/1/a.exe",
        ] {
            assert!(!official(url), "accepted {url}");
        }
    }

    #[test]
    fn a_non_ascii_unit_in_the_prefix_position_is_not_the_official_origin() {
        // Measured, not assumed: the managed ignore-case comparer does not fold
        // these into the ASCII letters of the prefix, so `false` is its answer
        // too. The probe sweeps the whole BMP to keep this claim honest.
        assert!(!official(
            "https://github.com/Spanky\u{0131}cze/Glass-Optimizer/releases/download/1/a.exe"
        ));
        assert!(!official(
            "https://g\u{00E9}ithub.com/Spankycze/Glass-Optimizer/releases/download/1/a.exe"
        ));
        assert!(!official(
            "\u{017f}ttps://github.com/Spankycze/Glass-Optimizer/releases/download/1/a.exe"
        ));
        // Past the prefix the text is never read, so it may be anything.
        assert!(official(
            "https://github.com/Spankycze/Glass-Optimizer/releases/download/17/Výborný.exe"
        ));
    }

    #[test]
    fn a_full_object_id_is_canonical_and_nothing_shorter_is() {
        assert!(commit("0123456789abcdef0123456789abcdef01234567"));
        assert!(commit("ABCDEF0123456789ABCDEF0123456789ABCDEF01"));
        for value in [
            "",
            "0123456789abcdef0123456789abcdef0123456",
            "0123456789abcdef0123456789abcdef012345678",
            "0123456789abcdefg123456789abcdef01234567",
            "0123456789abcdef 123456789abcdef01234567",
            "0123456789abcdef-123456789abcdef01234567",
            "ž123456789abcdef0123456789abcdef01234567",
            "0123456789abcdef0123456789abcdef01234567\n",
        ] {
            assert!(!commit(value), "accepted {value:?}");
        }
    }
}
