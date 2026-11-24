use std::panic::catch_unwind;

const VALID_STATE_BITS: u16 = 0x03ff;

fn dependency_issue_mask(state: u16) -> Option<u8> {
    if state & !VALID_STATE_BITS != 0 {
        return None;
    }
    let present = (state & 0x001f) as u8;
    let pending = ((state >> 5) & 0x001f) as u8;
    if pending & !present != 0 {
        return None;
    }

    let rss_global = present & 0b00001 != 0;
    let rss_registry = present & 0b00010 != 0;
    let vbs = present & 0b00100 != 0;
    let hvci = present & 0b01000 != 0;
    let hypervisor = present & 0b10000 != 0;
    let rss_global_pending = pending & 0b00001 != 0;
    let rss_registry_pending = pending & 0b00010 != 0;
    let vbs_pending = pending & 0b00100 != 0;
    let hvci_pending = pending & 0b01000 != 0;
    let hypervisor_pending = pending & 0b10000 != 0;

    let mut mask = 0;
    if rss_global && rss_registry && rss_global_pending != rss_registry_pending {
        mask |= 0b0001;
    }
    if vbs && hvci && vbs_pending && !hvci_pending {
        mask |= 0b0010;
    }
    if vbs && vbs_pending && !hvci {
        mask |= 0b0100;
    }
    if hypervisor && vbs && hypervisor_pending != vbs_pending {
        mask |= 0b1000;
    }
    Some(mask)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_dependency_issue_mask(state: u16) -> i32 {
    catch_unwind(|| dependency_issue_mask(state).map_or(-1, i32::from)).unwrap_or(-1)
}
