p = 'src/repair_diag_rules.rs'
s = open(p, encoding='utf-8', newline='').read()

start = s.index('pub(crate) fn eval_bad_tweaks(input: &RepairBadTweaksInput) -> u32 {')
end = s.index('#[inline]\nconst fn to_ascii_lower_u16')
new = '''/// Every override the repair scan reports, one named predicate per flag, so the
/// scan order and the flag order cannot drift apart.
const OVERRIDES: [(u32, fn(&RepairBadTweaksInput) -> bool); 15] = [
    (FLAG_GAME_DVR_FSE_OVERRIDE, game_dvr_overridden),
    (FLAG_MPO_DISABLED_OVERRIDE, mpo_disabled),
    (FLAG_TDR_DELAY_OVERRIDE, tdr_delay_overridden),
    (FLAG_THUMBNAIL_AUTORUN, thumbnail_autorun_forced),
    (FLAG_THUMBNAIL_WOW_AUTORUN, thumbnail_wow_autorun_forced),
    (FLAG_DISABLE_PAGING_EXECUTIVE, paging_executive_disabled),
    (FLAG_SYSTEM_RESPONSIVENESS_OVERRIDE, responsiveness_overridden),
    (FLAG_AUTO_END_TASKS, auto_end_tasks_enabled),
    (FLAG_HUNG_APP_TIMEOUT_AGGRESSIVE, hung_app_timeout_aggressive),
    (FLAG_WAIT_TO_KILL_APP_AGGRESSIVE, wait_to_kill_app_aggressive),
    (FLAG_WAIT_TO_KILL_SVC_OVERRIDE, wait_to_kill_service_overridden),
    (FLAG_SVCHOST_SPLIT_UINT_MAX, svchost_split_uint_max),
    (FLAG_SVCHOST_SPLIT_RAM_SIZED, svchost_split_ram_sized),
    (FLAG_RESERVED_STORAGE_DISABLED, reserved_storage_disabled),
    (FLAG_WU_NO_AUTO_UPDATE, wu_auto_update_blocked),
];

pub(crate) fn eval_bad_tweaks(input: &RepairBadTweaksInput) -> u32 {
    OVERRIDES
        .iter()
        .filter(|(_, overridden)| overridden(input))
        .fold(0u32, |flags, (flag, _)| flags | flag)
}

/// The DVR card overrides fullscreen mode only when it is set to "off".
fn game_dvr_overridden(input: &RepairBadTweaksInput) -> bool {
    input.game_dvr_fse_mode == 2
}

/// Either the overlay test mode was raised or the overlay itself was turned off.
fn mpo_disabled(input: &RepairBadTweaksInput) -> bool {
    input.overlay_test_mode == 5 || input.enable_overlay == 0
}

fn tdr_delay_overridden(input: &RepairBadTweaksInput) -> bool {
    input.has_tdr_delay != 0
}

fn thumbnail_autorun_forced(input: &RepairBadTweaksInput) -> bool {
    input.thumbnail_autorun != 0
}

fn thumbnail_wow_autorun_forced(input: &RepairBadTweaksInput) -> bool {
    input.thumbnail_wow_autorun != 0
}

fn paging_executive_disabled(input: &RepairBadTweaksInput) -> bool {
    input.disable_paging_executive != 0
}

/// The shipped responsiveness value is 20; anything else was written by a tweak.
fn responsiveness_overridden(input: &RepairBadTweaksInput) -> bool {
    input.system_responsiveness != 20
}

fn auto_end_tasks_enabled(input: &RepairBadTweaksInput) -> bool {
    input.auto_end_tasks_is_one != 0
}

/// Only a value the key actually carries counts, and two seconds or less is the
/// aggressive end of the range.
fn hung_app_timeout_aggressive(input: &RepairBadTweaksInput) -> bool {
    input.has_hung_app_timeout != 0 && input.hung_app_timeout <= 2000
}

fn wait_to_kill_app_aggressive(input: &RepairBadTweaksInput) -> bool {
    input.has_wait_to_kill_app_timeout != 0 && input.wait_to_kill_app_timeout <= 2000
}

/// The shutdown default is the only value that is not an override.
fn wait_to_kill_service_overridden(input: &RepairBadTweaksInput) -> bool {
    input.has_wait_to_kill_service_timeout != 0
        && input.wait_to_kill_service_timeout != SERVICE_SHUTDOWN_DEFAULT_MS
}

fn svchost_split_uint_max(input: &RepairBadTweaksInput) -> bool {
    input.has_svchost_split_int != 0 && (input.svchost_split_raw as u32) == u32::MAX
}

fn svchost_split_ram_sized(input: &RepairBadTweaksInput) -> bool {
    input.svchost_split_int_value > 0
        && input.ram_kb > 0
        && ram_sized_split(input.svchost_split_int_value, input.ram_kb)
}

/// A split value within a twentieth of the installed RAM, with a floor of 64 MiB
/// so small machines are not judged on a rounding difference.
fn ram_sized_split(value: i32, ram_kb: i32) -> bool {
    let diff = (i64::from(value) - i64::from(ram_kb)).abs();
    let tolerance = (i64::from(ram_kb) / 20).max(65_536);
    diff <= tolerance
}

fn reserved_storage_disabled(input: &RepairBadTweaksInput) -> bool {
    input.shipped_with_reserves == 0
}

fn wu_auto_update_blocked(input: &RepairBadTweaksInput) -> bool {
    input.no_auto_update == 1
}

'''
s = s[:start] + new + s[end:]

# Move the inline test module to its own file so the rules file stays about rules.
test_start = s.index('#[cfg(test)]\nmod tests {')
tests = s[test_start:]
s = s[:test_start] + '#[cfg(test)]\nmod tests;\n'
open(p, 'w', encoding='utf-8', newline='').write(s)

body = tests[tests.index('mod tests {') + len('mod tests {'):].rstrip()
assert body.endswith('}')
body = body[:body.rfind('}')]
dedented = '\n'.join(line[4:] if line.startswith('    ') else line for line in body.split('\n'))
open('src/repair_diag_rules/tests.rs'.replace('/', '\') if False else 'src/repair_diag_rules/tests.rs',
     'w', encoding='utf-8', newline='').write('use super::*;\n' + dedented.rstrip() + '\n')
print('eval split into OVERRIDES table; tests moved to src/repair_diag_rules/tests.rs')
