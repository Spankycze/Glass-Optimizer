//! Hardware exports: HID controller paths, Lian Li fan RPM reads and the NVML
//! shutdown performed when the NativeCore instance is released.

use std::io;

use windows::Win32::Foundation::HANDLE;

use super::{read_utf8_snapshot, NativeCore};

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub struct LianLiReadResult {
    pub stage: i32,
    pub rpms: [i32; 4],
    pub detail_a: u32,
    pub detail_b: u32,
}

impl NativeCore {
    pub fn find_hid_controller_path(
        &self,
        vendor_id: u16,
        product_id: u16,
    ) -> io::Result<Option<String>> {
        read_utf8_snapshot(|buffer, capacity| unsafe {
            (self.find_hid)(vendor_id, product_id, buffer, capacity)
        })
        .map(|text| (!text.is_empty()).then_some(text))
    }

    pub fn lianli_read_fan_rpms(
        &self,
        handle: HANDLE,
        rpms: &mut [i32; 4],
    ) -> io::Result<LianLiReadResult> {
        let mut detail_a = 0_u32;
        let mut detail_b = 0_u32;
        // SAFETY: Handle vlastní volající a pole mají požadované délky.
        let stage = unsafe {
            (self.lianli_read)(
                handle.0 as isize,
                rpms.as_mut_ptr(),
                &mut detail_a,
                &mut detail_b,
            )
        };
        Ok(LianLiReadResult {
            stage,
            rpms: *rpms,
            detail_a,
            detail_b,
        })
    }

    pub fn shutdown_nvml(&self) {
        // SAFETY: Export nemá argumenty ani vlastněný prostředek.
        unsafe { (self.shutdown_nvml)() };
    }
}
