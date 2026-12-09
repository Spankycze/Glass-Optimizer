//! Unit tests for the executable list, the token rules and the fail-closed verdicts.

use super::{all_ascii, arguments_allowed, executable_allowed, trim};
use crate::upgrade_table::is_space;

fn units(text: &str) -> Vec<u16> {
    text.encode_utf16().collect()
}

fn answer(executable: &str, args: &str) -> Option<bool> {
    arguments_allowed(&units(executable), &units(args))
}

#[test]
fn executable_list_needs_no_file_on_disk() {
    assert_eq!(executable_allowed(&units("powercfg.exe")), Some(true));
    assert_eq!(
        executable_allowed(&units("C:\\Windows\\System32\\NETSH.exe")),
        Some(true)
    );
    assert_eq!(executable_allowed(&units("/tmp/notepad.exe")), Some(false));
    assert_eq!(executable_allowed(&units("")), Some(false));
    assert_eq!(executable_allowed(&units("C:\\dir\\")), Some(false));
}

#[test]
fn a_name_that_is_not_ascii_is_not_judged() {
    // A letterlike symbol can fold into an ASCII letter under
    // ToLowerInvariant, so a non-ASCII file name stays with the caller.
    assert_eq!(executable_allowed(&units("\u{00df}c.exe")), None);
    assert!(!all_ascii(&units("\u{00df}c.exe")));
}

#[test]
fn netsh_mtu_and_dnsclient_shapes() {
    assert_eq!(
        answer(
            "netsh.exe",
            "interface ipv4 set subinterface \"Ethernet\" mtu=1492 store=persistent"
        ),
        Some(true)
    );
    assert_eq!(
        answer(
            "netsh.exe",
            "INTERFACE IPV6 SET SUBINTERFACE \"ETH\" MTU=1500 STORE=PERSISTENT"
        ),
        Some(true)
    );
    assert_eq!(
        answer(
            "netsh.exe",
            "interface ipv4 set subinterface \"E\" mtu=15000 store=persistent"
        ),
        Some(false)
    );
    assert_eq!(
        answer(
            "netsh.exe",
            "interface ipv4 set subinterface \"E\" mtu=150 store=persistentx"
        ),
        Some(false)
    );
    assert_eq!(
        answer(
            "netsh.exe",
            "interface ipv5 set subinterface \"E\" mtu=1500 store=persistent"
        ),
        Some(false)
    );
    assert_eq!(
        answer(
            "netsh.exe",
            "interface ipv4 set subinterface \"\" mtu=1500 store=persistent"
        ),
        Some(false)
    );
    assert_eq!(
        answer(
            "netsh.exe",
            "interface ipv4 set subinterface E mtu=1500 store=persistent"
        ),
        Some(false)
    );
    assert_eq!(
        answer(
            "netsh.exe",
            "dnsclient set dnsserver name=\"Ethernet\" address=8.8.8.8"
        ),
        Some(true)
    );
    assert_eq!(
        answer(
            "netsh.exe",
            "DNSCLIENT ADD DNSSERVER NAME=\"x\" ADDRESS=\"y\""
        ),
        Some(true)
    );
    assert_eq!(
        answer("netsh.exe", "dnsclient add dnsserver address=8.8.8.8"),
        Some(false)
    );
    assert_eq!(answer("netsh.exe", "interface ipv4"), Some(false));
}

#[test]
fn powercfg_tokens_follow_the_managed_switch() {
    let guid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    assert_eq!(
        answer("powercfg.exe", &format!("/setactive {guid}")),
        Some(true)
    );
    assert_eq!(
        answer("powercfg.exe", "/setactive SCHEME_CURRENT"),
        Some(true)
    );
    assert_eq!(
        answer("powercfg.exe", "/setactive scheme_current"),
        Some(true)
    );
    assert_eq!(answer("powercfg.exe", "/setactive nehrac"), Some(false));
    assert_eq!(answer("powercfg.exe", "/setactive"), Some(false));
    assert_eq!(
        answer("powercfg.exe", &format!("/delete {guid}")),
        Some(true)
    );
    assert_eq!(
        answer("powercfg.exe", "/delete SCHEME_CURRENT"),
        Some(false)
    );
    assert_eq!(
        answer("powercfg.exe", "/delete 8c5e7fda-e8bf-4a96-9a85"),
        Some(false)
    );
    assert_eq!(
        answer("powercfg.exe", "/duplicatescheme SCHEME_BALANCED"),
        Some(true)
    );
    assert_eq!(
        answer("powercfg.exe", "/duplicatescheme SCHEME_CURRENT"),
        Some(false)
    );
    assert_eq!(
        answer(
            "powercfg.exe",
            "/setacvalueindex SCHEME_CURRENT SUB_VIDEO VIDEOIDLE 1500"
        ),
        Some(true)
    );
    assert_eq!(
        answer(
            "powercfg.exe",
            "/setacvalueindex SCHEME_CURRENT SUB_VIDEO VIDEOIDLE 2A"
        ),
        Some(false)
    );
    assert_eq!(
        answer(
            "powercfg.exe",
            "/setacvalueindex SCHEME_CURRENT SUB_VIDEO VIDEOIDLE 99999999999"
        ),
        Some(false)
    );
    assert_eq!(
        answer(
            "powercfg.exe",
            "/setacvalueindex SCHEME_CURRENT SUB_VIDEO VID!DLE 1500"
        ),
        Some(false)
    );
    assert_eq!(
        answer(
            "powercfg.exe",
            &format!("/changename {guid} \"Spankyho Performance\"")
        ),
        Some(true)
    );
    assert_eq!(
        answer(
            "powercfg.exe",
            &format!("/changename {guid} \"Other plan\"")
        ),
        Some(false)
    );
    assert_eq!(answer("powercfg.exe", "/changename"), Some(false));
    assert_eq!(answer("powercfg.exe", "/nothingelse"), Some(false));
}

#[test]
fn pnputil_needs_both_backslashes_and_a_quoted_destination() {
    assert_eq!(
        answer(
            "pnputil.exe",
            "/export-driver \"oem12.inf\" \"C:\\Users\\Pepa\\driver\""
        ),
        Some(true)
    );
    assert_eq!(
        answer("pnputil.exe", "/export-driver \"oem.inf\" \"C:\\x\""),
        Some(false)
    );
    assert_eq!(
        answer(
            "pnputil.exe",
            "/remove-device \"USB\\\\VID_046E&PID_7A91\\\\5&1\""
        ),
        Some(true)
    );
    assert_eq!(
        answer("pnputil.exe", "/remove-device \"hid\\\\VID_1\""),
        Some(true)
    );
    assert_eq!(
        answer("pnputil.exe", "/remove-device \"USB\\VID_046E\\\\5&1\""),
        Some(false)
    );
    assert_eq!(
        answer("pnputil.exe", "/remove-device \"PSAL\\\\VID_1\""),
        Some(false)
    );
    assert_eq!(
        answer("pnputil.exe", "/remove-device \"USB\\\\\""),
        Some(false)
    );
}

#[test]
fn the_rest_of_the_contract_is_one_literal_each() {
    assert_eq!(
        answer("dism.exe", "/online /cleanup-image /restorehealth"),
        Some(true)
    );
    assert_eq!(answer("sfc.exe", "/scannow"), Some(true));
    assert_eq!(answer("sfc.exe", "/scannow /offbootdir=c:\\"), Some(false));
    assert_eq!(answer("ipconfig.exe", "/flushdns"), Some(true));
    assert_eq!(answer("usoclient.exe", "StartScan"), Some(true));
    assert_eq!(answer("usoclient.exe", ""), Some(false));
    assert_eq!(answer("cmd.exe", "/c dir"), Some(false));
}

#[test]
fn control_characters_are_declined_not_answered() {
    assert_eq!(answer("sfc.exe", "/scannow\n"), None);
    assert_eq!(answer("ipconfig.exe", "/flushdns\r"), None);
    assert_eq!(answer("usoclient.exe", "StartScan\0"), None);
    // A tab is not a line terminator, so the rejection stands.
    assert_eq!(answer("sfc.exe", "/scan\tnow"), Some(false));
}

#[test]
fn a_fold_the_two_engines_could_read_differently_is_a_decline() {
    // U+0130 has no single-unit lower case, so only .NET can say whether an
    // ignore-case rule accepts it.
    assert_eq!(answer("sfc.exe", "/scan\u{0130}now"), None);
    assert_eq!(answer("sfc.exe", "/scannow\u{0130}"), None);
    // An accepted match never needs the fallback: the fold did hold here.
    assert_eq!(answer("sfc.exe", "/SCANNOW"), Some(true));
}

#[test]
fn a_number_that_is_not_ascii_is_not_judged() {
    assert_eq!(
        answer(
            "powercfg.exe",
            "/setacvalueindex SCHEME_CURRENT SUB_VIDEO VIDEOIDLE \u{00A0}5"
        ),
        None
    );
}

#[test]
fn trimming_and_space_rounds_match_the_managed_table() {
    let text = units("  /setactive\u{00A0} ");
    let kept = trim(&text);
    assert_eq!(kept.len(), 10);
    assert!(is_space(0x0085) && is_space(0x3000));
}
