use std::io;

use super::super::{ACCUMULATOR_UNAVAILABLE, EVIDENCE_UNAVAILABLE, MAX_REASON_TEXT};
use super::Functions;

impl Functions {
    pub(crate) fn reason_text(&self, table: u32, code: i32) -> io::Result<String> {
        let mut length = 0_u32;
        // SAFETY: length ukazuje na platný výstup; null output s nulovou kapacitou je size query.
        let result =
            unsafe { (self.reason_text)(table, code, std::ptr::null_mut(), 0, &mut length) };
        if result != 1 || length as usize > MAX_REASON_TEXT {
            return Err(io::Error::other("NativeCore nevrátil platný reason text"));
        }
        if length == 0 {
            return Ok(String::new());
        }
        let mut output = vec![0_u16; length as usize];
        let mut written = 0_u32;
        // SAFETY: output obsahuje length writable u16 slotů a written je platný výstup.
        let result =
            unsafe { (self.reason_text)(table, code, output.as_mut_ptr(), length, &mut written) };
        if result != 1 || written != length {
            return Err(io::Error::other("NativeCore nezkopíroval reason text"));
        }
        String::from_utf16(&output).map_err(|_| io::Error::other("Reason text není validní UTF-16"))
    }

    pub(crate) fn performance_reason(&self, code: i32) -> String {
        self.reason_text(1, code)
            .ok()
            .filter(|text| !text.is_empty())
            .unwrap_or_else(|| EVIDENCE_UNAVAILABLE.to_owned())
    }

    pub(crate) fn coverage_reason(&self, code: i32) -> String {
        self.reason_text(2, code)
            .ok()
            .filter(|text| !text.is_empty())
            .unwrap_or_else(|| ACCUMULATOR_UNAVAILABLE.to_owned())
    }

    pub(crate) fn run_fixed_work(&self) -> io::Result<()> {
        let mut output = 0_u32;
        // SAFETY: Výstupní ukazatel směřuje na platnou lokální u32.
        let result = unsafe { (self.fixed_work)(&mut output) };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other(
                "NativeCore fixed-work měření není dostupné",
            ))
        }
    }
}
