use std::fmt::Write;
use windows::core::PCWSTR;
use windows::Win32::Devices::DeviceAndDriverInstallation::{
    CM_Get_DevNode_Status, CM_Locate_DevNodeW, SetupDiDestroyDeviceInfoList,
    SetupDiEnumDeviceInterfaces, SetupDiGetClassDevsW, SetupDiGetDeviceInterfaceDetailW,
    CM_DEVNODE_STATUS_FLAGS, CM_LOCATE_DEVNODE_NORMAL, CM_PROB, DIGCF_DEVICEINTERFACE,
    DIGCF_PRESENT, HDEVINFO, SP_DEVICE_INTERFACE_DATA, SP_DEVICE_INTERFACE_DETAIL_DATA_W,
};
use windows::Win32::Foundation::CloseHandle;
use windows::Win32::Storage::FileSystem::{
    CreateFileW, FILE_ATTRIBUTE_NORMAL, FILE_SHARE_READ, FILE_SHARE_WRITE, OPEN_EXISTING,
};
use windows::Win32::System::Ioctl::{
    PropertyStandardQuery, StorageDeviceProperty, StorageDeviceTemperatureProperty,
    GET_LENGTH_INFORMATION, GUID_DEVINTERFACE_DISK, IOCTL_DISK_GET_LENGTH_INFO,
    IOCTL_STORAGE_GET_DEVICE_NUMBER, IOCTL_STORAGE_QUERY_PROPERTY, STORAGE_DEVICE_NUMBER,
    STORAGE_PROPERTY_QUERY, STORAGE_TEMPERATURE_DATA_DESCRIPTOR, STORAGE_TEMPERATURE_INFO,
};
use windows::Win32::System::IO::DeviceIoControl;

use crate::clean_field;

fn disk_string(bytes: &[u8], offset: u32) -> String {
    let start = offset as usize;
    if start == 0 || start >= bytes.len() {
        return String::new();
    }
    let end = bytes[start..]
        .iter()
        .position(|x| *x == 0)
        .map(|x| start + x)
        .unwrap_or(bytes.len());
    clean_field(
        String::from_utf8_lossy(&bytes[start..end])
            .trim()
            .to_string(),
    )
}

/// Names `STORAGE_BUS_TYPE` defines; the value is the index, so the table read
/// is the whole lookup and anything the table does not name is "Unknown".
const BUS_NAMES: [&str; 20] = [
    "Unknown",
    "SCSI",
    "ATAPI",
    "ATA",
    "IEEE1394",
    "SSA",
    "FibreChannel",
    "USB",
    "RAID",
    "iSCSI",
    "SAS",
    "SATA",
    "SD",
    "MMC",
    "Virtual",
    "FileBackedVirtual",
    "Spaces",
    "NVMe",
    "SCM",
    "UFS",
];

fn disk_bus_name(bus: u32) -> &'static str {
    BUS_NAMES.get(bus as usize).copied().unwrap_or("Unknown")
}

pub(crate) fn interface_detail_path(detail: &[u8]) -> Option<String> {
    // SetupAPI writes the path either directly after cbSize or after the union alignment.
    for offset in [4usize, 8usize] {
        if offset + 2 > detail.len() {
            continue;
        }
        let mut units = Vec::with_capacity((detail.len() - offset) / 2);
        let mut cursor = offset;
        while cursor + 1 < detail.len() {
            let unit = u16::from_le_bytes([detail[cursor], detail[cursor + 1]]);
            if unit == 0 {
                break;
            }
            units.push(unit);
            cursor += 2;
        }
        let candidate = String::from_utf16_lossy(&units);
        if candidate.starts_with("\\\\?\\") || candidate.starts_with("\\??\\") {
            return Some(candidate);
        }
    }
    None
}

fn disk_instance_id(path: &str) -> String {
    let trimmed = path
        .trim_start_matches("\\\\?\\")
        .trim_start_matches("\\??\\");
    let without_interface = trimmed
        .rsplit_once('#')
        .map(|(head, _)| head)
        .unwrap_or(trimmed);
    without_interface.to_uppercase().replace('#', "\\")
}

/// Every present disk interface as one row per disk:
/// `NUMBER\tMODEL\tBUS\tSTATUS\tBYTES\tFIRMWARE\tPNP_ID\tPARTITION\tTEMPERATURE`.
pub(crate) unsafe fn enumerate_physical_disks() -> String {
    let Ok(set) = SetupDiGetClassDevsW(
        Some(&GUID_DEVINTERFACE_DISK),
        PCWSTR::null(),
        None,
        DIGCF_PRESENT | DIGCF_DEVICEINTERFACE,
    ) else {
        return String::new();
    };
    let mut output = String::with_capacity(16 * 1024);
    let mut member = 0u32;
    while let Some(interface) = disk_interface(set, member) {
        if let Some(row) = disk_row(set, &interface, member) {
            output.push_str(&row);
        }
        member += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(set);
    output
}

/// One interface the disk class enumerates at `member`, or `None` at the end of
/// the list.
unsafe fn disk_interface(set: HDEVINFO, member: u32) -> Option<SP_DEVICE_INTERFACE_DATA> {
    let mut interface = SP_DEVICE_INTERFACE_DATA {
        cbSize: std::mem::size_of::<SP_DEVICE_INTERFACE_DATA>() as u32,
        ..Default::default()
    };
    SetupDiEnumDeviceInterfaces(set, None, &GUID_DEVINTERFACE_DISK, member, &mut interface)
        .ok()
        .map(|_| interface)
}

/// One disk's row, or `None` for an interface whose detail, handle or
/// descriptor is not usable — the list then simply moves on.
unsafe fn disk_row(
    set: HDEVINFO,
    interface: &SP_DEVICE_INTERFACE_DATA,
    index: u32,
) -> Option<String> {
    let path = interface_detail_for(set, interface)?;
    let instance = disk_instance_id(&path);
    let handle = open_disk(&path)?;
    let (number_ok, number) = disk_number(handle);
    let descriptor = storage_descriptor(handle);
    let length = disk_length(handle);
    let temperature = read_disk_temperature(handle);
    let _ = CloseHandle(handle);

    let (bus, model, firmware) = match descriptor {
        Some((bytes, returned)) => descriptor_fields(&bytes, returned)?,
        None => return None,
    };
    // The disk number and length ioctls need read access a non-elevated caller
    // does not get, so the enumeration position stands in for the disk number.
    let (device_number, partition_number) = if number_ok {
        (number.DeviceNumber, number.PartitionNumber)
    } else {
        (index, 0)
    };
    let mut row = String::new();
    let _ = writeln!(
        row,
        "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}",
        device_number,
        model,
        bus,
        devnode_status(&instance),
        length.unwrap_or(0),
        firmware,
        instance,
        partition_number,
        temperature
            .map(|value| value.to_string())
            .unwrap_or_default()
    );
    Some(row)
}

/// Opens the disk interface for the attribute ioctls: first with read access,
/// which the number and length ioctls need, then attribute-only, which a
/// non-elevated caller still gets.
fn open_disk(path: &str) -> Option<windows::Win32::Foundation::HANDLE> {
    let wide: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
    for access in [0x8000_0000, 0] {
        // SAFETY: the path stays NUL-terminated for the duration of the call.
        if let Ok(opened) = unsafe {
            CreateFileW(
                PCWSTR(wide.as_ptr()),
                access,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                None,
                OPEN_EXISTING,
                FILE_ATTRIBUTE_NORMAL,
                None,
            )
        } {
            return Some(opened);
        }
    }
    None
}

/// The disk and partition numbers, and whether they were readable at all.
fn disk_number(handle: windows::Win32::Foundation::HANDLE) -> (bool, STORAGE_DEVICE_NUMBER) {
    let mut number = STORAGE_DEVICE_NUMBER::default();
    let mut returned = 0u32;
    let ok = unsafe {
        DeviceIoControl(
            handle,
            IOCTL_STORAGE_GET_DEVICE_NUMBER,
            None,
            0,
            Some((&mut number as *mut STORAGE_DEVICE_NUMBER).cast()),
            std::mem::size_of::<STORAGE_DEVICE_NUMBER>() as u32,
            Some(&mut returned),
            None,
        )
    }
    .is_ok()
        && returned as usize >= std::mem::size_of::<STORAGE_DEVICE_NUMBER>();
    (ok, number)
}

/// The descriptor bytes and the length the stack reported for them.
fn storage_descriptor(handle: windows::Win32::Foundation::HANDLE) -> Option<(Vec<u8>, usize)> {
    let query = STORAGE_PROPERTY_QUERY {
        PropertyId: StorageDeviceProperty,
        QueryType: PropertyStandardQuery,
        ..Default::default()
    };
    let mut descriptor = vec![0u8; 4096];
    let mut returned = 0u32;
    let ok = unsafe {
        DeviceIoControl(
            handle,
            IOCTL_STORAGE_QUERY_PROPERTY,
            Some((&query as *const STORAGE_PROPERTY_QUERY).cast()),
            std::mem::size_of::<STORAGE_PROPERTY_QUERY>() as u32,
            Some(descriptor.as_mut_ptr().cast()),
            descriptor.len() as u32,
            Some(&mut returned),
            None,
        )
    }
    .is_ok();
    ok.then_some((descriptor, returned as usize))
}

/// The disk length in bytes, when the handle allowed the query.
fn disk_length(handle: windows::Win32::Foundation::HANDLE) -> Option<i64> {
    let mut length = GET_LENGTH_INFORMATION::default();
    let mut returned = 0u32;
    let ok = unsafe {
        DeviceIoControl(
            handle,
            IOCTL_DISK_GET_LENGTH_INFO,
            None,
            0,
            Some((&mut length as *mut GET_LENGTH_INFORMATION).cast()),
            std::mem::size_of::<GET_LENGTH_INFORMATION>() as u32,
            Some(&mut returned),
            None,
        )
    }
    .is_ok()
        && returned as usize >= std::mem::size_of::<GET_LENGTH_INFORMATION>();
    ok.then_some(length.Length)
}

/// The bus type, model and firmware one descriptor declares, or `None` when the
/// record is shorter than its own header claims.
fn descriptor_fields(descriptor: &[u8], returned: usize) -> Option<(String, String, String)> {
    if returned < 36 {
        return None;
    }
    let size_bytes = descriptor[4..8].try_into().ok()?;
    let size = u32::from_ne_bytes(size_bytes) as usize;
    if size < 36 || size > returned {
        return None;
    }
    let descriptor = &descriptor[..size];
    let bus_bytes = descriptor[28..32].try_into().ok()?;
    let model_bytes = descriptor[16..20].try_into().ok()?;
    let firmware_bytes = descriptor[20..24].try_into().ok()?;
    Some((
        disk_bus_name(u32::from_ne_bytes(bus_bytes)).to_owned(),
        disk_string(descriptor, u32::from_ne_bytes(model_bytes)),
        disk_string(descriptor, u32::from_ne_bytes(firmware_bytes)),
    ))
}

/// "OK" when the devnode reports no problem, "Error" when it reports one, and
/// "Unknown" when the devnode cannot be located at all.
unsafe fn devnode_status(pnp: &str) -> &'static str {
    let wide: Vec<u16> = pnp.encode_utf16().chain(std::iter::once(0)).collect();
    let mut dev_inst = 0u32;
    if CM_Locate_DevNodeW(
        &mut dev_inst,
        PCWSTR(wide.as_ptr()),
        CM_LOCATE_DEVNODE_NORMAL,
    )
    .0 != 0
    {
        return "Unknown";
    }
    let mut dev_status = CM_DEVNODE_STATUS_FLAGS(0);
    let mut problem = CM_PROB(0);
    if CM_Get_DevNode_Status(&mut dev_status, &mut problem, dev_inst, 0).0 != 0 {
        return "Unknown";
    }
    if problem.0 == 0 {
        "OK"
    } else {
        "Error"
    }
}

/// The device path of one interface the enumeration returned, or `None` when
/// the detail record is not usable. The size the API reports is the only bound
/// the caller may trust, so a value outside it ends the attempt.
pub(crate) unsafe fn interface_detail_for(
    set: HDEVINFO,
    interface: &SP_DEVICE_INTERFACE_DATA,
) -> Option<String> {
    let mut required = 0u32;
    let _ = SetupDiGetDeviceInterfaceDetailW(set, interface, None, 0, Some(&mut required), None);
    if !(8..=64 * 1024).contains(&required) {
        return None;
    }
    let words = (required as usize).div_ceil(4);
    let mut detail_words = vec![0u32; words];
    // The record starts with its own size, which 64-bit Windows spells as 8.
    detail_words[0] = 8;
    // Windows 10.0.26300 answers ERROR_INVALID_USER_BUFFER when a devnode is
    // supplied here, so the devnode is located from the parsed instance id instead.
    SetupDiGetDeviceInterfaceDetailW(
        set,
        interface,
        Some(
            detail_words
                .as_mut_ptr()
                .cast::<SP_DEVICE_INTERFACE_DETAIL_DATA_W>(),
        ),
        required,
        Some(&mut required),
        None,
    )
    .ok()?;
    let detail = std::slice::from_raw_parts(
        detail_words.as_ptr().cast::<u8>(),
        (required as usize).min(detail_words.len() * 4),
    );
    interface_detail_path(detail)
}

pub(crate) unsafe fn read_disk_temperature(
    handle: windows::Win32::Foundation::HANDLE,
) -> Option<i16> {
    let query = STORAGE_PROPERTY_QUERY {
        PropertyId: StorageDeviceTemperatureProperty,
        QueryType: PropertyStandardQuery,
        ..Default::default()
    };
    let mut descriptor = vec![0u8; 16 * 1024];
    let mut returned = 0u32;
    if DeviceIoControl(
        handle,
        IOCTL_STORAGE_QUERY_PROPERTY,
        Some((&query as *const STORAGE_PROPERTY_QUERY).cast()),
        std::mem::size_of::<STORAGE_PROPERTY_QUERY>() as u32,
        Some(descriptor.as_mut_ptr().cast()),
        descriptor.len() as u32,
        Some(&mut returned),
        None,
    )
    .is_err()
        || (returned as usize) < std::mem::size_of::<STORAGE_TEMPERATURE_DATA_DESCRIPTOR>()
    {
        return None;
    }
    let version = u32::from_ne_bytes(descriptor[0..4].try_into().ok()?) as usize;
    let reported_size = u32::from_ne_bytes(descriptor[4..8].try_into().ok()?) as usize;
    let info_count = u16::from_ne_bytes(descriptor[12..14].try_into().ok()?) as usize;
    let info_offset = std::mem::offset_of!(STORAGE_TEMPERATURE_DATA_DESCRIPTOR, TemperatureInfo);
    let info_size = std::mem::size_of::<STORAGE_TEMPERATURE_INFO>();
    if version < info_offset
        || version > returned as usize
        || version > reported_size
        || reported_size > returned as usize
        || reported_size < info_offset
        || info_count > (reported_size - info_offset) / info_size
        || info_offset + info_count * info_size != reported_size
    {
        return None;
    }
    for index in 0..info_count {
        let offset = info_offset + index * info_size;
        let sensor_index = u16::from_ne_bytes(descriptor[offset..offset + 2].try_into().ok()?);
        if sensor_index != 0 {
            continue;
        }
        let temperature = i16::from_ne_bytes(descriptor[offset + 2..offset + 4].try_into().ok()?);
        return (temperature > 0 && temperature < 200).then_some(temperature);
    }
    None
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn disk_bus_name_maps_nvme_sata_and_unknown() {
        assert_eq!(disk_bus_name(17), "NVMe");
        assert_eq!(disk_bus_name(11), "SATA");
        assert_eq!(disk_bus_name(7), "USB");
        // The ends of the table: the zero entry, the last named one, and the
        // first value past it.
        assert_eq!(disk_bus_name(0), "Unknown");
        assert_eq!(disk_bus_name(18), "SCM");
        assert_eq!(disk_bus_name(19), "UFS");
        assert_eq!(disk_bus_name(20), "Unknown");
        assert_eq!(disk_bus_name(999), "Unknown");
    }

    /// A descriptor shaped like `STORAGE_DEVICE_DESCRIPTOR`: its own size, the
    /// bus type, and the two string offsets the device declares.
    fn descriptor(size: u32, returned: usize) -> Vec<u8> {
        let mut bytes = vec![0u8; 64];
        bytes[4..8].copy_from_slice(&size.to_ne_bytes());
        bytes[16..20].copy_from_slice(&36u32.to_ne_bytes());
        bytes[20..24].copy_from_slice(&44u32.to_ne_bytes());
        bytes[28..32].copy_from_slice(&17u32.to_ne_bytes());
        bytes[36..43].copy_from_slice(b"Samsung");
        bytes[44..48].copy_from_slice(b"1B2Q");
        bytes.truncate(returned.max(64));
        bytes
    }

    #[test]
    fn a_descriptor_reports_its_bus_model_and_firmware() {
        let fields = descriptor_fields(&descriptor(64, 64), 64).expect("popisovač");
        assert_eq!(fields.0, "NVMe");
        assert_eq!(fields.1, "Samsung");
        assert_eq!(fields.2, "1B2Q");
    }

    #[test]
    fn a_descriptor_shorter_than_its_header_refuses_the_row() {
        // Less than one header's worth of bytes came back.
        assert!(descriptor_fields(&descriptor(64, 64), 35).is_none());
        // The size the device declares is below the header it must contain.
        assert!(descriptor_fields(&descriptor(20, 64), 64).is_none());
        // The size it declares is longer than what the query returned.
        assert!(descriptor_fields(&descriptor(128, 64), 64).is_none());
    }

    #[test]
    fn disk_instance_id_strips_prefix_and_interface_guid() {
        assert_eq!(
            disk_instance_id(
                r"\\?\scsi#disk&ven_nvme#4&1234#{53f56307-b6bf-11d0-94f2-00a0c91efb8b}"
            ),
            r"SCSI\DISK&VEN_NVME\4&1234"
        );
    }
}
