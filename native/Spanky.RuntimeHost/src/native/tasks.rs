use super::load::wide;
use super::policy::is_missing_task_hresult;
use super::*;

impl NativeCore {
    pub fn register_task_from_xml(&self, name: &str, xml: &str) -> i32 {
        let name = wide(name);
        let xml = wide(xml);
        // SAFETY: Oba null-terminated UTF-16 řetězce žijí po celé volání.
        unsafe { (self.register_task_from_xml)(name.as_ptr(), xml.as_ptr()) }
    }

    pub fn delete_task(&self, name: &str) -> i32 {
        let name = wide(name);
        // SAFETY: Řetězec je null-terminated UTF-16 a žije po celé volání.
        unsafe { (self.delete_task)(name.as_ptr()) }
    }

    pub fn get_task_state(&self, name: &str) -> Option<TaskState> {
        if name.trim().is_empty() {
            return None;
        }
        let name = wide(name);
        // SAFETY: Řetězec je null-terminated UTF-16 a žije po celé volání.
        let flags = unsafe { (self.get_task_state)(name.as_ptr()) };
        (flags >= 0).then_some(TaskState {
            registered: flags & 1 != 0,
            enabled: flags & 2 != 0,
        })
    }

    pub fn get_task_xml(&self, path: &str) -> TaskXmlRead {
        const INITIAL_CAPACITY: usize = 16 * 1024;
        const MAX_CAPACITY: usize = 1024 * 1024;
        if path.trim().is_empty() || path.encode_utf16().count() > 260 {
            return TaskXmlRead::NoVerdict;
        }
        let path = wide(path);
        let mut capacity = INITIAL_CAPACITY;
        for _ in 0..2 {
            let mut buffer = vec![0_u8; capacity];
            let mut status = 0_i32;
            // SAFETY: Cesta, buffer a status žijí po celé volání; kapacita je v bajtech.
            let written = unsafe {
                (self.get_task_xml)(path.as_ptr(), buffer.as_mut_ptr(), capacity, &mut status)
            };
            if status != 0 {
                return if is_missing_task_hresult(status) {
                    TaskXmlRead::Missing
                } else {
                    TaskXmlRead::Refused(status)
                };
            }
            if written < -1 {
                let required = written.unsigned_abs() as usize;
                if required > MAX_CAPACITY {
                    return TaskXmlRead::NoVerdict;
                }
                capacity = required;
                continue;
            }
            let Ok(length) = usize::try_from(written) else {
                return TaskXmlRead::NoVerdict;
            };
            if !length.is_multiple_of(2) || length > capacity {
                return TaskXmlRead::NoVerdict;
            }
            let units: Vec<u16> = buffer[..length]
                .as_chunks::<2>()
                .0
                .iter()
                .map(|pair| u16::from_le_bytes([pair[0], pair[1]]))
                .collect();
            return match String::from_utf16(&units) {
                Ok(xml) => TaskXmlRead::Found(xml),
                Err(_) => TaskXmlRead::NoVerdict,
            };
        }
        TaskXmlRead::NoVerdict
    }
}
