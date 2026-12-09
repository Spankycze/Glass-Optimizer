//! Pure parsing and formatting rules for `PowerShellCenterService.Modules/Profile`
//! and `RustNativeCore.PowerShellCenter.cs`: module resource names, declared
//! `ModuleVersion` manifests, managed-module inventory lines, Oh My Posh and
//! deferred `PowerShell.OnIdle` profile lines, tagged profile upserts,
//! fast-startup block stripping, and WinGet exit/availability classification.
//!
//! Split along its seams: the UTF-8 out-buffer writer, the module inventory, the
//! `.psd1` version parser, the profile lines and the WinGet rules. Every export
//! and its ABI stays unchanged.

mod buffer;
mod inventory;
mod profile;
mod version;
mod winget;

#[cfg(test)]
mod tests {
    use super::inventory::spanky_ps_sanitize_module_name_utf8;
    use super::inventory::{parse_module_inventory, sanitize_module_name};
    use super::profile::{
        build_deferred_profile_line, build_oh_my_posh_command,
        spanky_ps_strip_fast_startup_profile_utf8, spanky_ps_upsert_profile_line_utf8,
        strip_fast_startup_profile, upsert_profile_line,
    };
    use super::version::{
        parse_declared_module_version, spanky_ps_parse_declared_module_version_utf8,
    };
    use super::winget::{
        classify_winget_availability, classify_winget_exit, spanky_ps_classify_winget_availability,
        spanky_ps_classify_winget_exit, WINGET_ALREADY_INSTALLED,
    };

    fn to_wide(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn sanitize_module_name_trims_escapes_and_detects_winget() {
        let (safe, winget) = sanitize_module_name("  PSReadLine  ");
        assert_eq!(safe, "PSReadLine");
        assert!(!winget);

        let (safe, winget) = sanitize_module_name("O'Reilly");
        assert_eq!(safe, "O''Reilly");
        assert!(!winget);

        let (safe, winget) = sanitize_module_name("  microsoft.winget.client ");
        assert_eq!(safe, "microsoft.winget.client");
        assert!(winget);

        let (safe, winget) = sanitize_module_name("   \t\r\n  ");
        assert_eq!(safe, "");
        assert!(!winget);
    }

    #[test]
    fn parse_declared_module_version_supports_single_and_double_quotes() {
        let psd1_single = "@{\r\n    RootModule = 'Foo.psm1'\r\n    ModuleVersion = '2.3.4'\r\n}";
        assert_eq!(parse_declared_module_version(psd1_single), Some("2.3.4"));

        let psd1_double = "\u{feff}@{\n  moduleversion = \"1.0.2.9\"\n}";
        assert_eq!(parse_declared_module_version(psd1_double), Some("1.0.2.9"));

        let psd1_two_part = "ModuleVersion='7.4'";
        assert_eq!(parse_declared_module_version(psd1_two_part), Some("7.4"));

        let psd1_commented = "# ModuleVersion = '9.9.9'\n  ModuleVersion = '1.2.3'";
        assert_eq!(parse_declared_module_version(psd1_commented), Some("1.2.3"));

        let psd1_invalid =
            "ModuleVersion = '1'\nModuleVersion = '1.2.3.4.5'\nModuleVersion = 'abc'";
        assert_eq!(parse_declared_module_version(psd1_invalid), None);
    }

    #[test]
    fn parse_module_inventory_handles_crlf_empty_and_missing_versions() {
        let raw = "PSReadLine|2.3.6\r\n\r\nPSFzf|\r\nposh-git | 1.1.0 \nNoPipe\n";
        let parsed = parse_module_inventory(raw);
        assert_eq!(
            parsed.as_deref(),
            Some("PSReadLine\t2.3.6\t1\nPSFzf\t\t0\nposh-git\t1.1.0\t1\nNoPipe\t\t0\n")
        );
        assert_eq!(parse_module_inventory("Bad\tName|1.0"), None);
    }

    #[test]
    fn build_oh_my_posh_and_deferred_profile_lines_escape_quotes() {
        assert_eq!(
            build_oh_my_posh_command(""),
            "oh-my-posh init pwsh | Invoke-Expression"
        );
        assert_eq!(
            build_oh_my_posh_command("   "),
            "oh-my-posh init pwsh | Invoke-Expression"
        );
        assert_eq!(
            build_oh_my_posh_command("C:\\Users\\O'Neil\\theme.omp.json"),
            "oh-my-posh init pwsh --config 'C:\\Users\\O''Neil\\theme.omp.json' | Invoke-Expression"
        );

        let deferred = build_deferred_profile_line("Import-Module 'PSFzf'");
        assert_eq!(
            deferred,
            "Register-EngineEvent -SourceIdentifier PowerShell.OnIdle -MaxTriggerCount 1 -Action { Invoke-Expression 'Import-Module ''PSFzf''' } | Out-Null"
        );
    }

    #[test]
    fn upsert_profile_line_appends_updates_and_is_idempotent() {
        // Append when marker absent
        let first = upsert_profile_line("# User profile", "PSFzf", "Import-Module PSFzf");
        assert_eq!(
            first.as_deref(),
            Some("# User profile\r\n# Spankyho:PSFzf\r\nImport-Module PSFzf\r\n")
        );

        // Idempotent when already matching
        let existing = first.as_deref().unwrap_or("");
        assert_eq!(
            upsert_profile_line(existing, "PSFzf", "Import-Module PSFzf"),
            None
        );

        // Updates existing line in-place while preserving following lines
        let with_tail = "# Header\r\n# Spankyho:PSFzf\r\nOld-Command\r\n# Footer\r\n";
        let updated = upsert_profile_line(with_tail, "PSFzf", "New-Command");
        assert_eq!(
            updated.as_deref(),
            Some("# Header\r\n# Spankyho:PSFzf\r\nNew-Command\n# Footer\r\n")
        );

        // Marker at EOF with no trailing newline
        let marker_only = "# Header\r\n# Spankyho:PSFzf";
        let appended = upsert_profile_line(marker_only, "PSFzf", "New-Command");
        assert_eq!(
            appended.as_deref(),
            Some("# Header\r\n# Spankyho:PSFzf\r\nNew-Command\r\n")
        );
    }

    #[test]
    fn strip_fast_startup_profile_removes_only_managed_blocks() {
        let profile = concat!(
            "# Custom\r\n",
            "# Spankyho:OhMyPosh\r\n",
            "Register-EngineEvent OhMyPosh\r\n",
            "# Keep me\r\n",
            "# Spankyho:PSFzf\r\n",
            "Register-EngineEvent PSFzf\r\n",
            "# Spankyho:OtherTag\r\n",
            "Keep-Other\r\n"
        );
        let (removed, updated) = strip_fast_startup_profile(profile);
        assert_eq!(removed, 2);
        assert_eq!(
            updated.as_deref(),
            Some("# Custom\r\n# Keep me\r\n# Spankyho:OtherTag\r\nKeep-Other\r\n")
        );

        let (removed_none, updated_none) = strip_fast_startup_profile("# Nothing managed\r\n");
        assert_eq!(removed_none, 0);
        assert_eq!(updated_none, None);
    }

    #[test]
    fn classify_winget_exit_and_availability_rules() {
        assert!(classify_winget_exit(true, 0, true));
        assert!(classify_winget_exit(false, WINGET_ALREADY_INSTALLED, true));
        assert!(!classify_winget_exit(
            false,
            WINGET_ALREADY_INSTALLED,
            false
        ));
        assert!(!classify_winget_exit(false, 1, true));

        assert!(classify_winget_availability(Some("1.9.25200"), true));
        assert!(!classify_winget_availability(Some("Missing"), true));
        assert!(classify_winget_availability(Some(" 1 \r\n"), false));
        assert!(!classify_winget_availability(Some("0"), false));
        assert!(!classify_winget_availability(None, false));
    }

    #[test]
    fn ffi_entry_points_handle_nulls_resizing_and_roundtrips() {
        unsafe {
            let mut is_winget = 0u8;
            let wide = to_wide(" Microsoft.WinGet.Client ");
            let mut small = [0u8; 4];
            let need = spanky_ps_sanitize_module_name_utf8(
                wide.as_ptr(),
                small.as_mut_ptr(),
                small.len(),
                &mut is_winget,
            );
            assert!(need <= -2);
            assert_eq!(is_winget, 1);

            let mut buf = vec![0u8; (-need) as usize];
            let written = spanky_ps_sanitize_module_name_utf8(
                wide.as_ptr(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut is_winget,
            );
            assert_eq!(written, "Microsoft.WinGet.Client".len() as isize);
            assert_eq!(
                std::str::from_utf8(&buf[..written as usize]).ok(),
                Some("Microsoft.WinGet.Client")
            );

            // Empty / null module name returns 0 cleanly
            let empty_written = spanky_ps_sanitize_module_name_utf8(
                std::ptr::null(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut is_winget,
            );
            assert_eq!(empty_written, 0);
            assert_eq!(is_winget, 0);

            // Winget exit invalid flags return -1
            assert_eq!(spanky_ps_classify_winget_exit(2, 0, 1), -1);
            assert_eq!(
                spanky_ps_classify_winget_exit(0, WINGET_ALREADY_INSTALLED, 1),
                1
            );
            assert_eq!(
                spanky_ps_classify_winget_exit(0, WINGET_ALREADY_INSTALLED, 0),
                0
            );

            // Availability FFI
            let one = to_wide("1\n");
            let missing = to_wide("Missing");
            assert_eq!(spanky_ps_classify_winget_availability(one.as_ptr(), 0), 1);
            assert_eq!(
                spanky_ps_classify_winget_availability(missing.as_ptr(), 1),
                0
            );
            assert_eq!(
                spanky_ps_classify_winget_availability(std::ptr::null(), 0),
                0
            );
            assert_eq!(spanky_ps_classify_winget_availability(one.as_ptr(), 2), -1);

            // Declared version FFI
            let manifest = b"@{\n  ModuleVersion = \"3.1.4\"\n}";
            let vlen = spanky_ps_parse_declared_module_version_utf8(
                manifest.as_ptr(),
                manifest.len(),
                buf.as_mut_ptr(),
                buf.len(),
            );
            assert_eq!(vlen, 5);
            assert_eq!(std::str::from_utf8(&buf[..5]).ok(), Some("3.1.4"));

            // Upsert profile FFI
            let mut changed = 99u8;
            let tag = to_wide("zoxide");
            let line = to_wide("Invoke-Zoxide");
            let existing = b"# Spankyho:zoxide\r\nInvoke-Zoxide\r\n";
            let unchanged = spanky_ps_upsert_profile_line_utf8(
                existing.as_ptr(),
                existing.len(),
                tag.as_ptr(),
                line.as_ptr(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut changed,
            );
            assert_eq!(unchanged, 0);
            assert_eq!(changed, 0);

            // Strip fast startup FFI
            let mut removed = -1i32;
            let profile = b"# Spankyho:zoxide\r\nInvoke-Zoxide\r\n# Keep\r\n";
            let mut big = vec![0u8; 256];
            let slen = spanky_ps_strip_fast_startup_profile_utf8(
                profile.as_ptr(),
                profile.len(),
                big.as_mut_ptr(),
                big.len(),
                &mut removed,
            );
            assert_eq!(removed, 1);
            assert_eq!(
                std::str::from_utf8(&big[..slen as usize]).ok(),
                Some("# Keep\r\n")
            );
        }
    }
}
