//! Where an update is allowed to come from, answered by the core.
//!
//! Three gates decide whether the application trusts something it is about to
//! write to disk and run: the updater accepts a GitHub asset only when its
//! download URL is under the project's own release path and the manifest that
//! names it says the algorithm, the signature and the digest the asset checksum
//! format has, and the upstream tweak importer accepts a snapshot only when the
//! commit it claims is a canonical forty-digit SHA-1. All of them are pure
//! functions of one text the caller already holds, so they are the boundary the
//! port law allows: the answer has to be fail-closed.
//!
//! The commit test reads no case table at all - `Uri.IsHexDigit` names the
//! three ASCII ranges itself. The URL test compares ignore-case against a
//! sixty-three unit ASCII prefix, and the measured runtime never folds a unit
//! at or above U+0080 into an ASCII letter, so a prefix unit outside ASCII
//! cannot match and the answer is `false` for it without consulting a table.
//! `devtools/probe-guards-native.ps1` sweeps that claim over the whole BMP
//! rather than trusting it.

use crate::net_semantics::units_are_blank;
use crate::tool_output::equals_ascii_literal;
use crate::upgrade_table::fold_unit;

/// The literal prefix `AppUpdateService` requires of the asset it will offer:
/// the only place an installer this application runs is allowed to come from.
const INSTALLER_PREFIX: &str = "https://github.com/Spankycze/Glass-Optimizer/releases/download/";

/// `WinUtilServicePolicy.IsCommit`: the shape of a git object id.
const COMMIT_LENGTH: usize = 40;

/// `AppUpdateService.IsGithubManifest`: the algorithm name the manifest format
/// spells, and the length of the digest that goes with it.
const SIGNATURE_ALGORITHM: &str = "GITHUB-ASSET-SHA256";
const DIGEST_LENGTH: usize = 64;
const LINE_FEED: u16 = 0x000A;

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

/// `Regex.IsMatch(sha256, "^[0-9a-fA-F]{64}$")`: the digest an update manifest
/// claims for the asset it points at, which is what the updater compares the
/// bytes it downloaded against before any of them is run.
///
/// The character class is ASCII-only, so `{64}` counts the same sixty-four units
/// in both engines and no unit outside ASCII is a hex digit for either. `^` is
/// the start of the text. `$` is the part that had to be measured rather than
/// assumed: this engine lets it stand for the position before one LF at the very
/// end, so a digest written into a hand-edited manifest with its newline still
/// on it is accepted here because the managed rule accepts it - while CR, CRLF,
/// a second LF, U+0085 and U+2028 are not, and a space or a stray letter is not
/// either. `devtools/probe-launcher-guards-native.ps1` re-runs that list.
pub fn sha256_digest_is_canonical(units: &[u16]) -> bool {
    let counted = match units.split_last() {
        Some((&LINE_FEED, rest)) => rest,
        _ => units,
    };
    counted.len() == DIGEST_LENGTH && counted.iter().all(|&unit| is_hex_digit(unit))
}

/// The three text conjuncts of `AppUpdateService.IsGithubManifest`, which stand
/// in front of the download the fourth conjunct authorises: the algorithm the
/// manifest names, a signature that carries something, and a digest of the shape
/// an asset checksum has. The binding to the official release path is not here:
/// it asks `Uri` how a URL is built, and a rule about `Uri` is a rule about
/// paths rather than about this text, so it stays with the caller.
///
/// `None` is the absence of a verdict, which only the algorithm needle can ask
/// for - it is ASCII in the manifest format, and a spelling of it outside ASCII
/// would be a mistake in this file rather than an input.
pub fn github_asset_manifest_is_verifiable(
    algorithm: &[u16],
    signature: &[u16],
    digest: &[u16],
) -> Option<bool> {
    Some(
        equals_ascii_literal(algorithm, SIGNATURE_ALGORITHM)?
            && !units_are_blank(signature)
            && sha256_digest_is_canonical(digest),
    )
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

    fn digest(text: &str) -> bool {
        sha256_digest_is_canonical(&units(text))
    }

    fn manifest(algorithm: &str, signature: &str, digest: &str) -> Option<bool> {
        github_asset_manifest_is_verifiable(&units(algorithm), &units(signature), &units(digest))
    }

    const SIXTY_FOUR: &str = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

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

    #[test]
    fn a_digest_of_the_asset_checksum_format_is_accepted() {
        assert_eq!(SIXTY_FOUR.encode_utf16().count(), DIGEST_LENGTH);
        assert!(digest(SIXTY_FOUR));
        assert!(digest(&SIXTY_FOUR.to_uppercase()));
        // The measured `$`: one LF at the very end is still the end of the
        // digest for the managed pattern, so the manifest keeps its verdict.
        assert!(digest(&format!("{SIXTY_FOUR}\n")));
    }

    #[test]
    fn anything_else_about_the_digest_is_rejected() {
        for value in [
            "",
            &SIXTY_FOUR[..63],
            &format!("{SIXTY_FOUR}0"),
            &format!("{SIXTY_FOUR}\n\n"),
            &format!("{SIXTY_FOUR}\r"),
            &format!("{SIXTY_FOUR}\r\n"),
            &format!("{SIXTY_FOUR}\u{0085}"),
            &format!("{SIXTY_FOUR}\u{2028}"),
            &format!("{SIXTY_FOUR} "),
            &format!("{SIXTY_FOUR}x"),
            &format!(" {SIXTY_FOUR}"),
            &format!("\n{SIXTY_FOUR}"),
            &SIXTY_FOUR.replace('9', "g"),
            &SIXTY_FOUR.replace('0', "ž"),
            &SIXTY_FOUR.replace('e', "\u{0131}"),
        ] {
            assert!(!digest(value), "accepted {value:?}");
        }
    }

    #[test]
    fn a_manifest_is_verifiable_for_the_shape_the_asset_checksum_has() {
        assert_eq!(
            manifest("GITHUB-ASSET-SHA256", "sig", SIXTY_FOUR),
            Some(true)
        );
        // The algorithm is compared ignore-case, as the managed rule says.
        assert_eq!(
            manifest("github-asset-sha256", "sig", SIXTY_FOUR),
            Some(true)
        );
        assert_eq!(
            manifest("GitHub-Asset-Sha256", "MIIC...", SIXTY_FOUR),
            Some(true)
        );
    }

    #[test]
    fn a_manifest_that_is_not_an_asset_checksum_is_not_verifiable() {
        for (algorithm, signature, digest) in [
            // A different algorithm, however it is spelled.
            ("AUTHENTICODE", "sig", SIXTY_FOUR),
            ("github-asset-sha512", "sig", SIXTY_FOUR),
            ("GITHUB-ASSET-SHA256 ", "sig", SIXTY_FOUR),
            ("", "sig", SIXTY_FOUR),
            // A signature that carries nothing: `IsNullOrWhiteSpace`, so the
            // three spaces and the NEL are blank and the single dot is not.
            ("GITHUB-ASSET-SHA256", "", SIXTY_FOUR),
            ("GITHUB-ASSET-SHA256", "   ", SIXTY_FOUR),
            ("GITHUB-ASSET-SHA256", "\t\n ", SIXTY_FOUR),
            ("GITHUB-ASSET-SHA256", "\u{00a0}", SIXTY_FOUR),
            // A digest that is not sixty-four hexadecimal units.
            ("GITHUB-ASSET-SHA256", "sig", &SIXTY_FOUR[..63]),
            ("GITHUB-ASSET-SHA256", "sig", "nope"),
        ] {
            assert_eq!(
                manifest(algorithm, signature, digest),
                Some(false),
                "accepted {algorithm:?} {signature:?}"
            );
        }
        assert_eq!(manifest("GITHUB-ASSET-SHA256", ".", SIXTY_FOUR), Some(true));
    }

    #[test]
    fn a_non_ascii_algorithm_is_answered_and_not_declined() {
        // The needle is ASCII, so a unit outside ASCII cannot fold onto one of
        // its letters and the managed comparer says `false` too. The refusal
        // this rule reserves for is an algorithm needle that is not ASCII, which
        // is a mistake in this file rather than an input.
        assert_eq!(
            manifest("GITHUB-ASSET-SHA25\u{0130}", "sig", SIXTY_FOUR),
            Some(false)
        );
        assert_eq!(
            manifest("GITHUB-ASSET-SHA256\u{0131}", "sig", SIXTY_FOUR),
            Some(false)
        );
    }
}
