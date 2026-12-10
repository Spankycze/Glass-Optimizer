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

#[derive(Clone, Copy)]
struct BoardProfile;

struct ConfigModeGuard<'a> {
    pawn: &'a PawnIo,
    restored: &'a Cell<bool>,
    original_logical_device: Option<u8>,
    active: bool,
}

struct RuntimeRegisterGuard<'a> {
    pawn: &'a PawnIo,
    address_register: u16,
    original: u8,
    restored: &'a Cell<bool>,
    active: bool,
}

struct RegistryKey(HKEY);

mod part1;
mod part2;

#[cfg(test)]
mod tests;
