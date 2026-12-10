use super::part2::*;

use super::*;

#[test]
fn ids_and_names_are_unique() {
    for first in SETTINGS.iter() {
        assert_eq!(
            SETTINGS.iter().filter(|other| other.id == first.id).count(),
            1,
            "{}",
            first.name
        );
        assert_eq!(
            SETTINGS
                .iter()
                .filter(|other| other.name == first.name)
                .count(),
            1,
            "{}",
            first.name
        );
    }
}

/// The element id records its own type in the fifth nibble, and a row whose
/// format disagrees with that nibble would be a name invented for a value
/// the store never holds in that shape.
#[test]
fn every_format_matches_its_element_class() {
    for setting in SETTINGS.iter() {
        let class = (setting.id >> 24) & 0x0f;
        let legal = match setting.format {
            Format::Text => class == 2,
            Format::Boolean => class == 6,
            Format::Hex | Format::Token(_) => class == 5 || class == 7,
        };
        assert!(
            legal,
            "{} has class {class:x} and format {:?}",
            setting.name, setting.format
        );
    }
}

#[test]
fn the_settings_the_app_asks_about_are_covered() {
    for name in [
        "hypervisorlaunchtype",
        "disabledynamictick",
        "useplatformclock",
    ] {
        assert!(
            SETTINGS.iter().any(|setting| setting.name == name),
            "{name}"
        );
    }
}

/// The ids whose spelling the tool derives from the object, the volume or a
/// multi-line list must stay out of the table, because answering them wrong
/// would look exactly like answering them right.
#[test]
fn ambiguous_elements_are_not_covered() {
    for id in [
        0x1100_0001u32,
        0x2100_0001,
        0x2200_0002,
        0x1400_0006,
        0x1400_0008,
        0x2300_0003,
        0x2400_0001,
        0x3100_0003,
        0x3200_0004,
    ] {
        assert!(!SETTINGS.iter().any(|s| s.id == id), "{id:x}");
    }
}

#[test]
fn payloads_render_as_the_tool_spells_them() {
    let setting = Setting {
        id: 0x1600_0009,
        name: "recoveryenabled",
        format: Format::Boolean,
    };
    assert_eq!(render(setting, KIND_BINARY, &[0]).as_deref(), Some("No"));
    assert_eq!(render(setting, KIND_BINARY, &[1]).as_deref(), Some("Yes"));
    assert_eq!(render(setting, KIND_BINARY, &[2]), None);
    assert_eq!(render(setting, KIND_BINARY, &[1, 0]), None);
    assert_eq!(render(setting, KIND_SZ, &[1, 0]), None);

    let hex = Setting {
        id: 0x1700_0077,
        name: "allowedinmemorysettings",
        format: Format::Hex,
    };
    assert_eq!(
        render(hex, KIND_BINARY, &[0x75, 0x00, 0x00, 0x15, 0, 0, 0, 0]).as_deref(),
        Some("0x15000075")
    );

    let nx = Setting {
        id: 0x2500_0020,
        name: "nx",
        format: Format::Token(&[
            (0, "OptIn"),
            (1, "OptOut"),
            (2, "AlwaysOn"),
            (3, "AlwaysOff"),
        ]),
    };
    assert_eq!(
        render(nx, KIND_BINARY, &[0, 0, 0, 0, 0, 0, 0, 0]).as_deref(),
        Some("OptIn")
    );
    assert_eq!(render(nx, KIND_BINARY, &[9, 0, 0, 0, 0, 0, 0, 0]), None);

    let path = Setting {
        id: 0x1200_0002,
        name: "path",
        format: Format::Text,
    };
    let stored: Vec<u8> = "\\WINDOWS"
        .encode_utf16()
        .flat_map(|unit| unit.to_le_bytes())
        .collect();
    assert_eq!(render(path, KIND_SZ, &stored).as_deref(), Some("\\WINDOWS"));
    let terminated: Vec<u8> = "\\windows\0"
        .encode_utf16()
        .flat_map(|unit| unit.to_le_bytes())
        .collect();
    assert_eq!(
        render(path, KIND_SZ, &terminated).as_deref(),
        Some("\\windows")
    );
}

#[test]
fn a_multi_valued_element_has_no_single_spelling() {
    let one: Vec<u8> = "{6efb52bf-1766-41db-a6b3-0ee5eff72bd7}\0"
        .encode_utf16()
        .flat_map(|unit| unit.to_le_bytes())
        .collect();
    assert_eq!(
        single_of(&one).as_deref(),
        Some("{6efb52bf-1766-41db-a6b3-0ee5eff72bd7}")
    );
    let mut two = one.clone();
    two.extend(
        "{7ff607e0-4395-11db-b0de-0800200c9a66}\0"
            .encode_utf16()
            .flat_map(|unit| unit.to_le_bytes()),
    );
    assert_eq!(single_of(&two), None);
    assert_eq!(single_of(&[0, 0]), None);
}
