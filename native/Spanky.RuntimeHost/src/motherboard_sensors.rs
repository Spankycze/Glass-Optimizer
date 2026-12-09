use std::cell::Cell;
use std::io;
use std::thread;
use std::time::Duration;

use windows::core::PCWSTR;
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_LOCAL_MACHINE, KEY_READ,
    KEY_WOW64_32KEY, KEY_WOW64_64KEY, REG_SZ, REG_VALUE_TYPE,
};

use crate::pawnio::PawnIo;
use crate::sync::acquire_named_mutex_world;

const ISA_MUTEX: &str = r"Global\Access_ISABUS.HTP.Method";
const REGISTER_PORT: u16 = 0x2E;
const VALUE_PORT: u16 = 0x2F;
const CHIP_ID_REGISTER: u8 = 0x20;
const DEVICE_SELECT_REGISTER: u8 = 0x07;
const ENVIRONMENT_LDN: u8 = 0x04;
const BASE_ADDRESS_REGISTER: u8 = 0x60;
const CONFIGURATION_CONTROL_REGISTER: u8 = 0x02;
const IT87952_CHIP_ID: u16 = 0x8695;
const IT87_ADDRESS_OFFSET: u16 = 5;
const IT87_DATA_OFFSET: u16 = 6;
const IT87_VENDOR_REGISTER: u8 = 0x58;
const IT87_CONFIGURATION_REGISTER: u8 = 0x00;
const IT87_TEMPERATURE_REGISTER: u8 = 0x2B;
const IT87_BOARD_SENSOR: &str = "System #2 (ITE IT87952E)";
const BIOS_KEY: &str = r"HARDWARE\DESCRIPTION\System\BIOS";

pub(crate) struct MotherboardSensors {
    sensor: Option<It87Temperature>,
    disabled: bool,
}

struct It87Temperature {
    pawn: PawnIo,
    address: u16,
}

impl MotherboardSensors {
    pub(crate) fn probe() -> Self {
        let Some(profile) = BoardProfile::detect() else {
            return Self::disabled();
        };
        let Ok(pawn) = PawnIo::load("LpcIO") else {
            return Self::disabled();
        };
        match probe_it87(&pawn, profile) {
            Ok(Some(address)) => Self {
                sensor: Some(It87Temperature { pawn, address }),
                disabled: false,
            },
            Ok(None) | Err(_) => Self::disabled(),
        }
    }

    pub(crate) fn read(&mut self) -> Option<(f64, &'static str)> {
        if self.disabled {
            return None;
        }
        let sensor = self.sensor.as_ref()?;
        let Ok(Some(_guard)) = acquire_named_mutex_world(ISA_MUTEX, 10) else {
            return None;
        };
        let restored = Cell::new(true);
        let raw = match read_runtime_register(
            &sensor.pawn,
            sensor.address,
            IT87_TEMPERATURE_REGISTER,
            &restored,
        ) {
            Ok(raw) => raw,
            Err(_) => {
                self.disabled = true;
                return None;
            }
        };
        if !restored.get() {
            self.disabled = true;
            return None;
        }
        let value = raw as i8;
        (1..=126)
            .contains(&value)
            .then(|| (f64::from(value), IT87_BOARD_SENSOR))
    }

    fn disabled() -> Self {
        Self {
            sensor: None,
            disabled: true,
        }
    }
}

#[derive(Clone, Copy)]
struct BoardProfile;

impl BoardProfile {
    fn detect() -> Option<Self> {
        let manufacturer = read_bios_string("BaseBoardManufacturer")?;
        let product = read_bios_string("BaseBoardProduct")?;
        if !manufacturer.to_ascii_lowercase().contains("gigabyte") {
            return None;
        }
        let supported = [
            "X570 AORUS MASTER",
            "X570 AORUS PRO",
            "X570 AORUS ULTRA",
            "B550 AORUS MASTER",
            "B550 AORUS PRO",
            "B550 AORUS PRO AC",
            "B550 AORUS PRO AX",
            "B550 VISION D",
        ]
        .iter()
        .any(|name| product.trim().eq_ignore_ascii_case(name));
        supported.then_some(Self)
    }
}

fn probe_it87(pawn: &PawnIo, _profile: BoardProfile) -> io::Result<Option<u16>> {
    let _guard = acquire_named_mutex_world(ISA_MUTEX, 100)?
        .ok_or_else(|| io::Error::new(io::ErrorKind::WouldBlock, "ISA sběrnice je zamčená"))?;
    pawn.execute("ioctl_select_slot", &[0], 0)?;

    let Some(address) = locate_superio_base(pawn)? else {
        return Ok(None);
    };
    confirm_runtime_registers(pawn, address)
}

/// Finds the SuperIO base address through config mode, restoring that mode on
/// every exit path, including a failed probe body.
fn locate_superio_base(pawn: &PawnIo) -> io::Result<Option<u16>> {
    let restored = Cell::new(true);
    let mut config = ConfigModeGuard::enter(pawn, &restored)?;
    config.capture_logical_device()?;
    let result = superio_base_address(pawn);
    config.finish()?;
    ensure_restored(
        &restored,
        "Nepodařilo se obnovit původní SuperIO konfiguraci",
    )?;
    result
}

fn superio_base_address(pawn: &PawnIo) -> io::Result<Option<u16>> {
    if read_chip_id(pawn)? != IT87952_CHIP_ID {
        return Ok(None);
    }
    pawn.execute("ioctl_find_bars", &[], 0)?;
    write_superio(pawn, DEVICE_SELECT_REGISTER, ENVIRONMENT_LDN)?;
    let first = read_superio_word(pawn, BASE_ADDRESS_REGISTER)?;
    thread::sleep(Duration::from_millis(1));
    let verify = read_superio_word(pawn, BASE_ADDRESS_REGISTER)?;
    Ok(is_plausible_bar(first, verify).then_some(first))
}

/// The BAR must be stable across a one-millisecond re-read and look like I/O space.
fn is_plausible_bar(first: u16, verify: u16) -> bool {
    first == verify && first >= 0x0100 && (first & 0xF007) == 0
}

/// Reads vendor and configuration registers at the found BAR; a chip that does
/// not answer there is not this SuperIO.
fn confirm_runtime_registers(pawn: &PawnIo, address: u16) -> io::Result<Option<u16>> {
    let runtime_restored = Cell::new(true);
    let (vendor, configuration) = read_runtime_pair(pawn, address, &runtime_restored)?;
    ensure_restored(
        &runtime_restored,
        "Nepodařilo se obnovit původní SuperIO address register",
    )?;
    Ok(answers_as_it87(vendor, configuration).then_some(address))
}

/// Reads the vendor and configuration registers in one guarded pass.
fn read_runtime_pair(pawn: &PawnIo, address: u16, restored: &Cell<bool>) -> io::Result<(u8, u8)> {
    let vendor = read_runtime_register(pawn, address, IT87_VENDOR_REGISTER, restored)?;
    let configuration =
        read_runtime_register(pawn, address, IT87_CONFIGURATION_REGISTER, restored)?;
    Ok((vendor, configuration))
}

/// Fails when a register pass could not put the original SuperIO state back.
fn ensure_restored(restored: &Cell<bool>, message: &str) -> io::Result<()> {
    if restored.get() {
        return Ok(());
    }
    Err(io::Error::other(message))
}

fn answers_as_it87(vendor: u8, configuration: u8) -> bool {
    matches!(vendor, 0x90 | 0x7F) && configuration & 0x10 != 0
}

fn read_chip_id(pawn: &PawnIo) -> io::Result<u16> {
    read_superio_word(pawn, CHIP_ID_REGISTER)
}

fn read_superio_word(pawn: &PawnIo, register: u8) -> io::Result<u16> {
    let values = pawn.execute("ioctl_superio_inw", &[i64::from(register)], 1)?;
    let value = values.first().copied().ok_or_else(|| {
        io::Error::new(io::ErrorKind::InvalidData, "PawnIO nevrátil SuperIO slovo")
    })?;
    u16::try_from(value)
        .map_err(|_| io::Error::new(io::ErrorKind::InvalidData, "Neplatné SuperIO slovo"))
}

fn write_superio(pawn: &PawnIo, register: u8, value: u8) -> io::Result<()> {
    pawn.execute(
        "ioctl_superio_outb",
        &[i64::from(register), i64::from(value)],
        0,
    )?;
    Ok(())
}

fn read_port(pawn: &PawnIo, port: u16) -> io::Result<u8> {
    let values = pawn.execute("ioctl_pio_inb", &[i64::from(port)], 1)?;
    let value = values.first().copied().ok_or_else(|| {
        io::Error::new(
            io::ErrorKind::InvalidData,
            "PawnIO nevrátil hodnotu I/O portu",
        )
    })?;
    u8::try_from(value).map_err(|_| io::Error::new(io::ErrorKind::InvalidData, "Neplatný I/O byte"))
}

fn write_port(pawn: &PawnIo, port: u16, value: u8) -> io::Result<()> {
    pawn.execute("ioctl_pio_outb", &[i64::from(port), i64::from(value)], 0)?;
    Ok(())
}

fn read_runtime_register(
    pawn: &PawnIo,
    address: u16,
    register: u8,
    restored: &Cell<bool>,
) -> io::Result<u8> {
    let (address_register, data_register) = register_ports(address)?;
    let original = read_port(pawn, address_register)?;
    let guard = RuntimeRegisterGuard {
        pawn,
        address_register,
        original,
        restored,
        active: true,
    };
    let result = select_and_read_register(pawn, address_register, data_register, register);
    finish_register_guard(guard, result)
}

/// The two I/O ports a runtime register read needs, or an overflow refusal.
fn register_ports(address: u16) -> io::Result<(u16, u16)> {
    let overflow = || io::Error::new(io::ErrorKind::InvalidInput, "Přetečení SuperIO adresy");
    let address_register = address
        .checked_add(IT87_ADDRESS_OFFSET)
        .ok_or_else(overflow)?;
    let data_register = address.checked_add(IT87_DATA_OFFSET).ok_or_else(overflow)?;
    Ok((address_register, data_register))
}

/// Selects the register and reads it back, confirming the selection stuck.
fn select_and_read_register(
    pawn: &PawnIo,
    address_register: u16,
    data_register: u16,
    register: u8,
) -> io::Result<u8> {
    write_port(pawn, address_register, register)?;
    let value = read_port(pawn, data_register)?;
    if read_port(pawn, address_register)? != register {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "SuperIO nepotvrdil vybraný register",
        ));
    }
    Ok(value)
}

/// Restores the original address register first; its failure outweighs the read.
fn finish_register_guard(
    guard: RuntimeRegisterGuard<'_>,
    result: io::Result<u8>,
) -> io::Result<u8> {
    match guard.finish() {
        Ok(()) => result,
        Err(error) => Err(error),
    }
}

struct ConfigModeGuard<'a> {
    pawn: &'a PawnIo,
    restored: &'a Cell<bool>,
    original_logical_device: Option<u8>,
    active: bool,
}

impl<'a> ConfigModeGuard<'a> {
    fn enter(pawn: &'a PawnIo, restored: &'a Cell<bool>) -> io::Result<Self> {
        let guard = Self {
            pawn,
            restored,
            original_logical_device: None,
            active: true,
        };
        for value in [0x87, 0x01, 0x55, 0x55] {
            if let Err(error) = write_port(pawn, REGISTER_PORT, value) {
                let restoration = guard.finish();
                return Err(restoration.err().unwrap_or(error));
            }
        }
        Ok(guard)
    }

    fn capture_logical_device(&mut self) -> io::Result<()> {
        let values =
            self.pawn
                .execute("ioctl_superio_inb", &[i64::from(DEVICE_SELECT_REGISTER)], 1)?;
        let value = values.first().copied().ok_or_else(|| {
            io::Error::new(io::ErrorKind::InvalidData, "PawnIO nevrátil SuperIO LDN")
        })?;
        self.original_logical_device = Some(u8::try_from(value).map_err(|_| {
            io::Error::new(io::ErrorKind::InvalidData, "Neplatná SuperIO LDN hodnota")
        })?);
        Ok(())
    }

    fn finish(mut self) -> io::Result<()> {
        if !self.active {
            return Ok(());
        }
        let result = self.restore();
        if result.is_ok() {
            self.active = false;
        }
        result
    }

    fn restore(&self) -> io::Result<()> {
        let mut first_error = None;
        if let Some(logical_device) = self.original_logical_device {
            if let Err(error) = write_superio(self.pawn, DEVICE_SELECT_REGISTER, logical_device) {
                first_error = Some(error);
            } else {
                let values =
                    self.pawn
                        .execute("ioctl_superio_inb", &[i64::from(DEVICE_SELECT_REGISTER)], 1);
                if !matches!(values.as_ref().ok().and_then(|v| v.first().copied()), Some(value) if value == i64::from(logical_device))
                {
                    first_error = Some(io::Error::other("SuperIO LDN nebyla obnovena"));
                }
            }
        }
        for (port, value) in [
            (REGISTER_PORT, CONFIGURATION_CONTROL_REGISTER),
            (VALUE_PORT, CONFIGURATION_CONTROL_REGISTER),
        ] {
            if let Err(error) = write_port(self.pawn, port, value) {
                if first_error.is_none() {
                    first_error = Some(error);
                }
            }
        }
        match first_error {
            Some(error) => Err(error),
            None => Ok(()),
        }
    }
}

impl Drop for ConfigModeGuard<'_> {
    fn drop(&mut self) {
        if self.active && self.restore().is_err() {
            self.restored.set(false);
        }
    }
}

struct RuntimeRegisterGuard<'a> {
    pawn: &'a PawnIo,
    address_register: u16,
    original: u8,
    restored: &'a Cell<bool>,
    active: bool,
}

impl RuntimeRegisterGuard<'_> {
    fn finish(mut self) -> io::Result<()> {
        if !self.active {
            return Ok(());
        }
        let result = self.restore();
        if result.is_ok() {
            self.active = false;
        }
        result
    }

    fn restore(&self) -> io::Result<()> {
        write_port(self.pawn, self.address_register, self.original)?;
        if read_port(self.pawn, self.address_register)? != self.original {
            self.restored.set(false);
            return Err(io::Error::other("SuperIO address register nebyl obnoven"));
        }
        Ok(())
    }
}

impl Drop for RuntimeRegisterGuard<'_> {
    fn drop(&mut self) {
        if self.active && self.restore().is_err() {
            self.restored.set(false);
        }
    }
}

fn read_bios_string(name: &str) -> Option<String> {
    let subkey = wide(BIOS_KEY);
    let value_name = wide(name);
    for view in [KEY_WOW64_64KEY, KEY_WOW64_32KEY] {
        let mut handle = HKEY::default();
        // SAFETY: Oba řetězce jsou null-terminated UTF-16 a handle je platný výstup.
        let status = unsafe {
            RegOpenKeyExW(
                HKEY_LOCAL_MACHINE,
                PCWSTR(subkey.as_ptr()),
                Some(0),
                KEY_READ | view,
                &mut handle,
            )
        };
        if status != ERROR_SUCCESS {
            continue;
        }
        let key = RegistryKey(handle);
        let mut kind = REG_VALUE_TYPE::default();
        let mut bytes = [0_u8; 4096];
        let mut size = bytes.len() as u32;
        // SAFETY: Buffer a velikost odpovídají kontraktu RegQueryValueExW.
        let status = unsafe {
            RegQueryValueExW(
                key.0,
                PCWSTR(value_name.as_ptr()),
                None,
                Some(&mut kind),
                Some(bytes.as_mut_ptr()),
                Some(&mut size),
            )
        };
        if status != ERROR_SUCCESS
            || kind.0 != REG_SZ.0
            || size as usize > bytes.len()
            || !(size as usize).is_multiple_of(2)
        {
            continue;
        }
        let units: Vec<u16> = bytes[..size as usize]
            .as_chunks::<2>()
            .0
            .iter()
            .map(|pair| u16::from_le_bytes([pair[0], pair[1]]))
            .collect();
        let end = units
            .iter()
            .position(|unit| *unit == 0)
            .unwrap_or(units.len());
        let value = String::from_utf16(&units[..end]).ok()?;
        if !value.trim().is_empty() {
            return Some(value);
        }
    }
    None
}

fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

struct RegistryKey(HKEY);

impl Drop for RegistryKey {
    fn drop(&mut self) {
        // SAFETY: Struktura vlastní pouze úspěšně otevřený registrový klíč.
        let _ = unsafe { RegCloseKey(self.0) };
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn runtime_register_ports_refuse_an_overflow() {
        assert_eq!(register_ports(0x0A00).expect("ports"), (0x0A05, 0x0A06));
        assert_eq!(register_ports(0).expect("ports"), (5, 6));
        // The address register still fits, the data register no longer does.
        let high = u16::MAX - IT87_ADDRESS_OFFSET;
        let error = register_ports(high).expect_err("must refuse");
        assert_eq!(error.kind(), io::ErrorKind::InvalidInput);
        assert_eq!(error.to_string(), "Přetečení SuperIO adresy");
        assert!(register_ports(u16::MAX).is_err());
    }

    #[test]
    fn a_bar_must_be_stable_and_aligned_to_io_space() {
        assert!(is_plausible_bar(0x0A00, 0x0A00));
        assert!(is_plausible_bar(0x0100, 0x0100));
        // Unstable across the re-read.
        assert!(!is_plausible_bar(0x0A00, 0x0A04));
        // Below the I/O-space floor.
        assert!(!is_plausible_bar(0x00F0, 0x00F0));
        // Reserved mask bits set.
        assert!(!is_plausible_bar(0x0A01, 0x0A01));
        assert!(!is_plausible_bar(0x0A04, 0x0A04));
        assert!(!is_plausible_bar(0x1A00, 0x1A00));
    }

    #[test]
    fn a_failed_restore_is_reported_with_its_own_message() {
        let restored = Cell::new(true);
        assert!(ensure_restored(&restored, "konfigurace").is_ok());

        restored.set(false);
        let error = ensure_restored(&restored, "konfigurace").expect_err("must refuse");
        assert_eq!(error.kind(), io::ErrorKind::Other);
        assert_eq!(error.to_string(), "konfigurace");
    }

    #[test]
    fn the_runtime_registers_must_both_answer_for_the_chip() {
        assert!(answers_as_it87(0x90, 0x10));
        assert!(answers_as_it87(0x7F, 0x90));
        assert!(!answers_as_it87(0x90, 0x00));
        assert!(!answers_as_it87(0x7F, 0x0F));
        assert!(!answers_as_it87(0x86, 0x10));
        assert!(!answers_as_it87(0x00, 0xFF));
    }
}
