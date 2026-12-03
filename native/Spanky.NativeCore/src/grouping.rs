//! Grouping rules for the list rows: which label a driver or an installed
//! package is filed under.
//!
//! Both rules read only text that the enumeration already produced, so they
//! belong on the side that holds the text. Computing them again in a second
//! managed pass meant folding every row a second time for a label the row was
//! about to carry anyway.

/// One-character upper casing, which is the fold the managed
/// ordinal-ignore-case comparisons used. A character whose upper case is a
/// sequence (`ß`, the ligatures) keeps its own value, so a needle can never
/// appear through expansion alone.
fn fold(text: &str) -> String {
    text.chars()
        .map(|c| {
            let mut upper = c.to_uppercase();
            match (upper.next(), upper.next()) {
                (Some(one), None) => one,
                _ => c,
            }
        })
        .collect()
}

/// Driver list groups, in the order the first matching needle wins.
const DRIVER_GROUPS: &[(&[&str], &str)] = &[
    (&["DISPLAY"], "GPU"),
    (&["NET"], "Network"),
    (&["MEDIA", "AUDIO"], "Audio"),
    (&["USB", "HID"], "USB / HID"),
    (&["SCSI", "STORAGE", "DISK"], "Storage"),
    (&["SYSTEM", "PCI"], "Chipset / System"),
];

/// Groups a device by its SetupAPI class and description, exactly as the
/// driver list labelled it before the label travelled with the row.
pub fn driver_category(class: &str, name: &str) -> &'static str {
    let folded = fold(&format!("{class} {name}"));
    DRIVER_GROUPS
        .iter()
        .find(|(needles, _)| needles.iter().any(|needle| folded.contains(needle)))
        .map_or("Other", |(_, label)| *label)
}

/// Installed-app groups, as the ordinal of `DebloatCategory`. The rule never
/// answers `System`: that label is the protection verdict, which is not a
/// property of the name and stays with the caller that holds it.
const PACKAGE_GROUPS: &[(&[&str], i32)] = &[
    (&["XBOX", "SOLITAIRE"], 2),
    (&["ZUNE", "CLIPCHAMP"], 1),
    (&["TEAMS", "PEOPLE"], 3),
    (&["DEVHOME", "POWERAUTOMATE"], 4),
];

pub fn package_category(name: &str) -> i32 {
    let folded = fold(name);
    for (needles, category) in PACKAGE_GROUPS {
        if needles.iter().any(|needle| folded.contains(needle)) {
            return *category;
        }
    }
    // Both first-party publisher namespaces ship Windows shell components; a
    // name such as MicrosoftWindows.Client.WebExperience is not third-party
    // software. MicrosoftCorporation stays out: it is the store publisher ID of
    // unrelated vendors such as Mojang.
    if folded.starts_with("MICROSOFT.") || folded.starts_with("MICROSOFTWINDOWS.") {
        return 0;
    }
    5
}

/// The interrupt list groups only the devices whose affinity is worth reading,
/// and the first matching rule wins. An empty answer means the device carries
/// no affinity of interest, which is a verdict and not a missing one.
pub fn interrupt_category(class: &str, name: &str) -> &'static str {
    let class = fold(class);
    let name = fold(name);
    if class == "DISPLAY" {
        return "GPU";
    }
    if class == "NET" {
        return "NIC";
    }
    if name.contains("NVME") || name.contains("NVM EXPRESS") || class == "SCSIADAPTER" {
        return "NVMe / Storage";
    }
    if name.contains("USB") && name.contains("CONTROLLER") {
        return "USB Controller";
    }
    ""
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn driver_group_follows_the_first_needle() {
        assert_eq!(driver_category("Display", "Radeon 780M"), "GPU");
        assert_eq!(
            driver_category("System", "PCI Serial IO"),
            "Chipset / System"
        );
        assert_eq!(driver_category("Net", "Wi-Fi 6E Adapter"), "Network");
        assert_eq!(driver_category("Media", "USB Audio Device"), "Audio");
        assert_eq!(
            driver_category("HIDClass", "HID-compliant mouse"),
            "USB / HID"
        );
        assert_eq!(driver_category("DiskDrive", "NVMe Controller"), "Storage");
        assert_eq!(driver_category("Bluetooth", "Generic Radio"), "Other");
        // Storage wins over Chipset because SCSI precedes SYSTEM in the rule.
        assert_eq!(driver_category("SCSI", "System Disk"), "Storage");
    }

    #[test]
    fn empty_class_and_name_still_group() {
        assert_eq!(driver_category("", "USB Controller"), "USB / HID");
        assert_eq!(driver_category("", ""), "Other");
    }

    #[test]
    fn case_and_non_ascii_folding_match_ordinal_ignore_case() {
        assert_eq!(driver_category("display", "NVIDIA GEFORCE"), "GPU");
        assert_eq!(driver_category("NET", "İnternet Adapter"), "Network");
        // ı folds to I, so the needle matches although the row does not carry
        // an ASCII I - the managed comparison it replaces did the same.
        assert_eq!(driver_category("Volume", "my dısk device"), "Storage");
        // A character whose upper case is a sequence must not expand into a needle.
        assert_eq!(driver_category("", "straße net"), "Network");
        assert_eq!(driver_category("", "grße"), "Other");
    }

    #[test]
    fn interrupt_group_is_the_first_rule_that_matches() {
        assert_eq!(interrupt_category("Display", "Radeon 780M"), "GPU");
        assert_eq!(interrupt_category("NET", "Wi-Fi adapter"), "NIC");
        assert_eq!(
            interrupt_category("SCSIAdapter", "Anything"),
            "NVMe / Storage"
        );
        assert_eq!(
            interrupt_category("DiskDrive", "Samsung NVMe SSD"),
            "NVMe / Storage"
        );
        assert_eq!(
            interrupt_category("DiskDrive", "NVM Express Controller"),
            "NVMe / Storage"
        );
        assert_eq!(
            interrupt_category("USB", "USB Type-C Controller"),
            "USB Controller"
        );
        // A device that matches no rule carries no affinity of interest, which
        // the caller reads as an empty answer rather than as a missing one.
        assert_eq!(interrupt_category("Bluetooth", "Generic Radio"), "");
        assert_eq!(interrupt_category("Mouse", "HID-compliant mouse"), "");
        assert_eq!(interrupt_category("", ""), "");
        // Both halves of the USB rule must hold, and casing changes nothing.
        assert_eq!(interrupt_category("USB", "USB 3.0 Hub"), "");
        assert_eq!(interrupt_category("display", "RADAEN"), "GPU");
        // Equality is a whole-class test, so a class that merely starts with the
        // needle is not a GPU.
        assert_eq!(interrupt_category("DisplayOther", "Radeon"), "");
        // The folded needle cannot grow out of a character whose upper case is a
        // sequence, exactly as the managed comparison it replaces.
        assert_eq!(interrupt_category("", "straße"), "");
    }

    #[test]
    fn package_group_order_and_prefix() {
        assert_eq!(package_category("Microsoft.BingNews"), 0);
        assert_eq!(package_category("MicrosoftWindows.Client.WebExperience"), 0);
        assert_eq!(package_category("MicrosoftCorporation.Minecraft"), 5);
        assert_eq!(package_category("Microsoft.ZuneMusic"), 1);
        assert_eq!(
            package_category("Microsoft.MicrosoftSolitaireCollection"),
            2
        );
        assert_eq!(package_category("MSTeams"), 3);
        assert_eq!(package_category("microsoft.windows.devhome"), 4);
        assert_eq!(package_category("Notepad++"), 5);
        // The earlier group wins even when the name also carries the prefix.
        assert_eq!(package_category("Microsoft.XboxGamingOverlay"), 2);
        assert_eq!(package_category(""), 5);
    }
}
