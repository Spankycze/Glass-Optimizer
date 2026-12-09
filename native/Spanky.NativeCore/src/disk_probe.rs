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

fn disk_bus_name(bus: u32) -> &'static str {
    match bus {
        1 => "SCSI",
        2 => "ATAPI",
        3 => "ATA",
        4 => "IEEE1394",
        5 => "SSA",
        6 => "FibreChannel",
        7 => "USB",
        8 => "RAID",
        9 => "iSCSI",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        13 => "MMC",
        14 => "Virtual",
        15 => "FileBackedVirtual",
        16 => "Spaces",
        17 => "NVMe",
        18 => "SCM",
        19 => "UFS",
        _ => "Unknown",
    }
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

/// Sizes, fills and decodes the interface detail buffer of one enumerated
/// member, returning the interface path it holds.
pub(crate) unsafe fn interface_detail_path_of(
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
    loop {
        let mut interface = SP_DEVICE_INTERFACE_DATA {
            cbSize: std::mem::size_of::<SP_DEVICE_INTERFACE_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInterfaces(set, None, &GUID_DEVINTERFACE_DISK, member, &mut interface)
            .is_err()
        {
            break;
        }
        member += 1;
        let Some(path) = interface_detail_path_of(set, &interface) else {
            continue;
        };
        let instance = disk_instance_id(&path);
        let wide_path: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
        // The disk number and length ioctls need read access, which a non-elevated
        // caller is denied; the attribute-only handle still yields the descriptor.
        let mut handle = None;
        for access in [0x8000_0000, 0] {
            if let Ok(opened) = CreateFileW(
                PCWSTR(wide_path.as_ptr()),
                access,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                None,
                OPEN_EXISTING,
                FILE_ATTRIBUTE_NORMAL,
                None,
            ) {
                handle = Some(opened);
                break;
            }
        }
        let Some(handle) = handle else {
            continue;
        };
        let mut number = STORAGE_DEVICE_NUMBER::default();
        let mut descriptor = vec![0u8; 4096];
        let query = STORAGE_PROPERTY_QUERY {
            PropertyId: StorageDeviceProperty,
            QueryType: PropertyStandardQuery,
            ..Default::default()
        };
        let mut returned = 0u32;
        let number_ok = DeviceIoControl(
            handle,
            IOCTL_STORAGE_GET_DEVICE_NUMBER,
            None,
            0,
            Some((&mut number as *mut STORAGE_DEVICE_NUMBER).cast()),
            std::mem::size_of::<STORAGE_DEVICE_NUMBER>() as u32,
            Some(&mut returned),
            None,
        )
        .is_ok()
            && returned as usize >= std::mem::size_of::<STORAGE_DEVICE_NUMBER>();
        returned = 0;
        let descriptor_ok = DeviceIoControl(
            handle,
            IOCTL_STORAGE_QUERY_PROPERTY,
            Some((&query as *const STORAGE_PROPERTY_QUERY).cast()),
            std::mem::size_of::<STORAGE_PROPERTY_QUERY>() as u32,
            Some(descriptor.as_mut_ptr().cast()),
            descriptor.len() as u32,
            Some(&mut returned),
            None,
        )
        .is_ok();
        let descriptor_length = returned as usize;
        returned = 0;
        let mut length = GET_LENGTH_INFORMATION::default();
        let length_ok = DeviceIoControl(
            handle,
            IOCTL_DISK_GET_LENGTH_INFO,
            None,
            0,
            Some((&mut length as *mut GET_LENGTH_INFORMATION).cast()),
            std::mem::size_of::<GET_LENGTH_INFORMATION>() as u32,
            Some(&mut returned),
            None,
        )
        .is_ok()
            && returned as usize >= std::mem::size_of::<GET_LENGTH_INFORMATION>();
        let temperature = read_disk_temperature(handle);
        let _ = CloseHandle(handle);
        if !descriptor_ok || descriptor_length < 36 {
            continue;
        }
        // The disk number and length ioctls need read access a non-elevated caller
        // does not get, so the enumeration position stands in for the disk number.
        let (device_number, partition_number) = if number_ok {
            (number.DeviceNumber, number.PartitionNumber)
        } else {
            (member - 1, 0u32)
        };
        let length_bytes = if length_ok { length.Length } else { 0 };
        let Ok(size_bytes) = descriptor[4..8].try_into() else {
            continue;
        };
        let descriptor_size = u32::from_ne_bytes(size_bytes) as usize;
        if descriptor_size < 36 || descriptor_size > descriptor_length {
            continue;
        }
        let descriptor = &descriptor[..descriptor_size];
        let (Ok(bus_bytes), Ok(model_bytes), Ok(firmware_bytes)) = (
            descriptor[28..32].try_into(),
            descriptor[16..20].try_into(),
            descriptor[20..24].try_into(),
        ) else {
            continue;
        };
        let bus = disk_bus_name(u32::from_ne_bytes(bus_bytes));
        let model = disk_string(descriptor, u32::from_ne_bytes(model_bytes));
        let firmware = disk_string(descriptor, u32::from_ne_bytes(firmware_bytes));
        let pnp = instance;
        let wide_instance: Vec<u16> = pnp.encode_utf16().chain(std::iter::once(0)).collect();
        let mut dev_inst = 0u32;
        let located = CM_Locate_DevNodeW(
            &mut dev_inst,
            PCWSTR(wide_instance.as_ptr()),
            CM_LOCATE_DEVNODE_NORMAL,
        )
        .0 == 0;
        let mut dev_status = CM_DEVNODE_STATUS_FLAGS(0);
        let mut problem = CM_PROB(0);
        let status = if located
            && CM_Get_DevNode_Status(&mut dev_status, &mut problem, dev_inst, 0).0 == 0
        {
            if problem.0 == 0 {
                "OK"
            } else {
                "Error"
            }
        } else {
            "Unknown"
        };
        let _ = writeln!(
            output,
            "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}",
            device_number,
            model,
            bus,
            status,
            length_bytes,
            firmware,
            pnp,
            partition_number,
            temperature
                .map(|value| value.to_string())
                .unwrap_or_default()
        );
    }
    let _ = SetupDiDestroyDeviceInfoList(set);
    output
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
        assert_eq!(disk_bus_name(999), "Unknown");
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
