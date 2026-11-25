//! Windows Firewall profile state through the typed INetFwPolicy2 interface.

use windows::Win32::Foundation::{VARIANT_FALSE, VARIANT_TRUE};
use windows::Win32::NetworkManagement::WindowsFirewall::{
    INetFwPolicy2, NET_FW_PROFILE2_DOMAIN, NET_FW_PROFILE2_PRIVATE, NET_FW_PROFILE2_PUBLIC,
    NET_FW_PROFILE_TYPE2,
};
use windows::Win32::System::Com::{CLSIDFromProgID, CoCreateInstance, CLSCTX_INPROC_SERVER};

use crate::cim_read::ComApartment;

const PROFILES: [NET_FW_PROFILE_TYPE2; 3] = [
    NET_FW_PROFILE2_DOMAIN,
    NET_FW_PROFILE2_PRIVATE,
    NET_FW_PROFILE2_PUBLIC,
];

fn connect() -> Option<(ComApartment, INetFwPolicy2)> {
    let _apartment = ComApartment::initialize()?;
    let progid: Vec<u16> = "HNetCfg.FwPolicy2"
        .encode_utf16()
        .chain(std::iter::once(0))
        .collect();
    // SAFETY: `progid` is NUL-terminated and remains alive for this call.
    let clsid = unsafe { CLSIDFromProgID(windows::core::PCWSTR(progid.as_ptr())) }.ok()?;
    // SAFETY: COM is initialized and `clsid` identifies the firewall policy class.
    let policy: INetFwPolicy2 =
        unsafe { CoCreateInstance(&clsid, None, CLSCTX_INPROC_SERVER) }.ok()?;
    Some((_apartment, policy))
}

fn read_snapshot(policy: &INetFwPolicy2) -> Option<(i32, u32)> {
    // SAFETY: `policy` is a live INetFwPolicy2 proxy on the initialized thread.
    let active = unsafe { policy.CurrentProfileTypes() }.ok()?;
    let mut enabled_mask = 0u32;
    for (index, profile) in PROFILES.iter().copied().enumerate() {
        // SAFETY: `profile` is one of the three valid selectors for this vtable slot.
        if unsafe { policy.get_FirewallEnabled(profile) }.ok()?.0 != 0 {
            enabled_mask |= 1u32 << index;
        }
    }
    Some((active, enabled_mask))
}

pub fn snapshot() -> Option<(i32, u32)> {
    let (_apartment, policy) = connect()?;
    read_snapshot(&policy)
}

pub fn set_all(enabled: bool) -> i32 {
    let Some((_apartment, policy)) = connect() else {
        return -1;
    };
    let value = if enabled { VARIANT_TRUE } else { VARIANT_FALSE };
    for profile in PROFILES {
        // SAFETY: `policy` is a live INetFwPolicy2 proxy and `profile` is one of
        // the three valid profile selectors accepted by this vtable slot.
        if let Err(error) = unsafe { policy.put_FirewallEnabled(profile, value) } {
            return error.code().0;
        }
    }
    let Some((_, actual)) = read_snapshot(&policy) else {
        return -1;
    };
    let expected = if enabled { 0b111 } else { 0 };
    if actual == expected {
        0
    } else {
        0x8007_001Fu32 as i32
    }
}
