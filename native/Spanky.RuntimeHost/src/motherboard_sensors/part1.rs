use super::*;
use super::part2::*;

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

    pub(super) fn disabled() -> Self {
        Self {
            sensor: None,
            disabled: true,
        }
    }
}

impl BoardProfile {
    pub(super) fn detect() -> Option<Self> {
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

pub(super) fn probe_it87(pawn: &PawnIo, _profile: BoardProfile) -> io::Result<Option<u16>> {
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
pub(super) fn locate_superio_base(pawn: &PawnIo) -> io::Result<Option<u16>> {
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

pub(super) fn superio_base_address(pawn: &PawnIo) -> io::Result<Option<u16>> {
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
pub(super) fn is_plausible_bar(first: u16, verify: u16) -> bool {
    first == verify && first >= 0x0100 && (first & 0xF007) == 0
}

/// Reads vendor and configuration registers at the found BAR; a chip that does
/// not answer there is not this SuperIO.
pub(super) fn confirm_runtime_registers(pawn: &PawnIo, address: u16) -> io::Result<Option<u16>> {
    let runtime_restored = Cell::new(true);
    let (vendor, configuration) = read_runtime_pair(pawn, address, &runtime_restored)?;
    ensure_restored(
        &runtime_restored,
        "Nepodařilo se obnovit původní SuperIO address register",
    )?;
    Ok(answers_as_it87(vendor, configuration).then_some(address))
}

/// Reads the vendor and configuration registers in one guarded pass.
pub(super) fn read_runtime_pair(pawn: &PawnIo, address: u16, restored: &Cell<bool>) -> io::Result<(u8, u8)> {
    let vendor = read_runtime_register(pawn, address, IT87_VENDOR_REGISTER, restored)?;
    let configuration =
        read_runtime_register(pawn, address, IT87_CONFIGURATION_REGISTER, restored)?;
    Ok((vendor, configuration))
}

/// Fails when a register pass could not put the original SuperIO state back.
pub(super) fn ensure_restored(restored: &Cell<bool>, message: &str) -> io::Result<()> {
    if restored.get() {
        return Ok(());
    }
    Err(io::Error::other(message))
}

pub(super) fn answers_as_it87(vendor: u8, configuration: u8) -> bool {
    matches!(vendor, 0x90 | 0x7F) && configuration & 0x10 != 0
}

pub(super) fn read_chip_id(pawn: &PawnIo) -> io::Result<u16> {
    read_superio_word(pawn, CHIP_ID_REGISTER)
}

pub(super) fn read_superio_word(pawn: &PawnIo, register: u8) -> io::Result<u16> {
    let values = pawn.execute("ioctl_superio_inw", &[i64::from(register)], 1)?;
    let value = values.first().copied().ok_or_else(|| {
        io::Error::new(io::ErrorKind::InvalidData, "PawnIO nevrátil SuperIO slovo")
    })?;
    u16::try_from(value)
        .map_err(|_| io::Error::new(io::ErrorKind::InvalidData, "Neplatné SuperIO slovo"))
}

pub(super) fn write_superio(pawn: &PawnIo, register: u8, value: u8) -> io::Result<()> {
    pawn.execute(
        "ioctl_superio_outb",
        &[i64::from(register), i64::from(value)],
        0,
    )?;
    Ok(())
}

pub(super) fn read_port(pawn: &PawnIo, port: u16) -> io::Result<u8> {
    let values = pawn.execute("ioctl_pio_inb", &[i64::from(port)], 1)?;
    let value = values.first().copied().ok_or_else(|| {
        io::Error::new(
            io::ErrorKind::InvalidData,
            "PawnIO nevrátil hodnotu I/O portu",
        )
    })?;
    u8::try_from(value).map_err(|_| io::Error::new(io::ErrorKind::InvalidData, "Neplatný I/O byte"))
}

pub(super) fn write_port(pawn: &PawnIo, port: u16, value: u8) -> io::Result<()> {
    pawn.execute("ioctl_pio_outb", &[i64::from(port), i64::from(value)], 0)?;
    Ok(())
}

pub(super) fn read_runtime_register(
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
pub(super) fn register_ports(address: u16) -> io::Result<(u16, u16)> {
    let overflow = || io::Error::new(io::ErrorKind::InvalidInput, "Přetečení SuperIO adresy");
    let address_register = address
        .checked_add(IT87_ADDRESS_OFFSET)
        .ok_or_else(overflow)?;
    let data_register = address.checked_add(IT87_DATA_OFFSET).ok_or_else(overflow)?;
    Ok((address_register, data_register))
}

/// Selects the register and reads it back, confirming the selection stuck.
pub(super) fn select_and_read_register(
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
