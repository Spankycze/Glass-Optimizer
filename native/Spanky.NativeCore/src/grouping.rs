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
    if folded.starts_with("MICROSOFT.") {
        return 0;
    }
    5
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn driver_group_follows_the_first_needle() {
        assert_eq!(driver_category("Display", "Radeon 780M"), "GPU");
        assert_eq!(driver_category("System", "PCI Serial IO"), "Chipset / System");
        assert_eq!(driver_category("Net", "Wi-Fi 6E Adapter"), "Network");
        assert_eq!(driver_category("Media", "USB Audio Device"), "Audio");
        assert_eq!(driver_category("HIDClass", "HID-compliant mouse"), "USB / HID");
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
    fn package_group_order_and_prefix() {
        assert_eq!(package_category("Microsoft.BingNews"), 0);
        assert_eq!(package_category("MicrosoftCorporation.Minecraft"), 5);
        assert_eq!(package_category("Microsoft.ZuneMusic"), 1);
        assert_eq!(package_category("Microsoft.MicrosoftSolitaireCollection"), 2);
        assert_eq!(package_category("MSTeams"), 3);
        assert_eq!(package_category("microsoft.windows.devhome"), 4);
        assert_eq!(package_category("Notepad++"), 5);
        // The earlier group wins even when the name also carries the prefix.
        assert_eq!(package_category("Microsoft.XboxGamingOverlay"), 2);
        assert_eq!(package_category(""), 5);
    }
}
