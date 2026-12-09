use std::io;

use windows::Win32::Foundation::HANDLE;

use super::snapshot::read_utf8_snapshot;
use super::*;

impl NativeCore {
    pub fn create_process_cpu_history(&self) -> io::Result<process::ProcessCpuHistory> {
        process::ProcessCpuHistory::create(self.process.clone())
    }

    pub fn should_run_in_session(
        &self,
        session_id: i32,
        watchdog: bool,
        watchdog_loop: bool,
        hardware_bridge: bool,
    ) -> bool {
        // SAFETY: Signatura odpovídá stabilnímu C ABI exportu.
        let result = unsafe {
            (self.should_run)(
                session_id,
                i32::from(watchdog),
                i32::from(watchdog_loop),
                i32::from(hardware_bridge),
            )
        };
        result != 0
    }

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
