use super::*;

/// Answers whether `instance_id` names a device on one of the two buses whose
/// disconnected members the app may remove: `1` for `USB\` or `HID\` in any
/// ASCII case, `0` for anything the managed pattern refuses - a shorter id, a
/// missing separator, a unit outside ASCII in a letter position - and `-1` only
/// for text that could not be read. Whether the device is really disconnected
/// is a fresh inventory read and stays with the caller.
///
/// # Safety
/// `instance_id` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_device_instance_id_is_bus_enumeration(
    instance_id: *const u16,
) -> i32 {
    let Some(instance_id) = read_bounded_utf16_units(instance_id, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(name_rules::instance_id_is_bus_enumeration(
        &instance_id,
    )))
}

/// Answers the three text conjuncts of an update manifest that has to be
/// verified before its asset is downloaded and run: `1` when the algorithm is
/// the GitHub asset checksum, the signature carries something and the digest is
/// sixty-four hexadecimal units, `0` for a manifest the managed rule refuses,
/// `-1` for text that could not be read. The official release binding that makes
/// the fourth conjunct asks `Uri` how a URL is built and stays with the caller.
///
/// # Safety
/// `algorithm`, `signature` and `digest` must point to readable NUL-terminated
/// UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_github_asset_manifest_is_verifiable(
    algorithm: *const u16,
    signature: *const u16,
    digest: *const u16,
) -> i32 {
    let Some(algorithm) = read_bounded_utf16_units(algorithm, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(signature) = read_bounded_utf16_units(signature, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(digest) = read_bounded_utf16_units(digest, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(release_guard::github_asset_manifest_is_verifiable(
        &algorithm, &signature, &digest,
    ))
}

/// Answers `LauncherProcessMatcher.StartupMatches` for one startup entry: `1`
/// when the entry is the launcher's own and its enabled state may be written,
/// `0` for an entry the managed rule leaves alone, and `-1` for an entry whose
/// match cannot be settled here - a launcher or process name outside ASCII, or
/// a name list the reader could not take in whole. `process_names` is the
/// launcher's own list, one name to a LF-separated line.
///
/// # Safety
/// Every pointer must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_launcher_startup_matches(
    launcher: *const u16,
    process_names: *const u16,
    entry_name: *const u16,
    command: *const u16,
) -> i32 {
    let Some(launcher) = read_bounded_utf16_units(launcher, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(process_names) = read_bounded_utf16_units(process_names, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(entry_name) = read_bounded_utf16_units(entry_name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(command) = read_bounded_utf16_units(command, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(launcher_names::startup_matches(
        &launcher,
        &process_names,
        &entry_name,
        &command,
    ))
}

/// Answers `GpuDriverService.IsExostenzaCompatible`: `1` for a GeForce RTX card
/// the helper may be offered to, `0` for any other vendor or model - an
/// accented device name is `0`, not a refusal, because neither engine folds it
/// onto the ASCII needles - and `-1` only for text that could not be read.
///
/// # Safety
/// `vendor` and `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_gpu_supports_exostenza(
    vendor: *const u16,
    name: *const u16,
) -> i32 {
    let Some(vendor) = read_bounded_utf16_units(vendor, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(tool_output::gpu_supports_exostenza(&vendor, &name)))
}

/// Answers whether `name` is one of the cache directories the temporary sweep
/// must never delete: `1` for a protected store, `0` for an ordinary folder it
/// may clean, `-1` for a name holding a unit at or above U+007F, whose case the
/// managed comparison decides on its own. The caller hands over the name it has
/// already taken out of the path, so path grammar stays managed.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_temp_cache_directory_is_protected(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(protected_names::cache_directory_is_protected(&name))
}

/// Answers whether `name` is a component the running build has retired, which
/// is the text half of the catalog's version-aware discovery: `1` for a retired
/// identity, `0` for one it still offers, `-1` for a name outside ASCII. The
/// `build >= 26100` gate belongs to the caller and is not part of this answer.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_service_component_is_retired(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(protected_names::retired_component_matches(&name))
}

/// Answers whether `name` is one of the two directory names the startup cleanup
/// may treat as its own old data root: `1` for a recognised name, `0` for any
/// other text, `-1` for a name outside ASCII. This is only the name test - the
/// reparse point and the emptiness check that make the delete safe stay with
/// the directory itself.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_legacy_root_name_is_recognized(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(protected_names::legacy_root_name_is_recognized(&name))
}

/// Answers `TaskSafetyService.Classify` as the tier the caller casts to its
/// enum: `2` for a task that must stay enabled, `1` for maintenance the user
/// may stop only by replacing it, `0` for everything else, `-1` only when the
/// text could not be read. The reason strings that go with a tier are the
/// caller's, and a non-ASCII path is answered rather than declined because no
/// ASCII prefix matches it in either engine.
///
/// # Safety
/// `path` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_task_path_safety_level(path: *const u16) -> i32 {
    let Some(path) = read_bounded_utf16_units(path, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    safety_tiers::task_path_level(&path)
}

/// Answers `ServiceSafetyService.Classify`, suffix rule included: `2` for a
/// service whose stop takes down the session, `1` for one tied to a feature or
/// to hardware, `0` for a name neither table holds, `-1` only for unreadable
/// text. A per-user instance name is graded by its base name here exactly as
/// the managed rule strips it first.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_service_name_safety_level(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    safety_tiers::service_name_level(&name)
}

/// Answers `AiAutomaticMutationGuard.IsProtectedManualSection`: `1` when the
/// section is one of the four the user reserved or the group names Explorer,
/// `0` for any other text, `-1` for text that could not be read. Whether the
/// tweak is tuner-owned at all is the other half of the caller's rule.
///
/// # Safety
/// `section` and `group` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_tweak_section_is_manual(
    section: *const u16,
    group: *const u16,
) -> i32 {
    let Some(section) = read_bounded_utf16_units(section, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(group) = read_bounded_utf16_units(group, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(safety_tiers::section_is_manual_only(&section, &group))
}

/// Answers `AiAutomaticMutationGuard.IsAiOwnedMutation`: `1` for an id the
/// automatic tuner owns, `0` for any other id, `-1` for unreadable text.
///
/// # Safety
/// `id` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_tweak_id_is_owned(id: *const u16) -> i32 {
    let Some(id) = read_bounded_utf16_units(id, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(safety_tiers::id_is_ai_owned(&id))
}
