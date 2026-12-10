use std::fmt::Write as _;

use std::path::{Component, Path, PathBuf};

use std::sync::atomic::{AtomicUsize, Ordering};


use windows::core::{AgileReference, IUnknown, Interface, HSTRING};

use windows::Win32::System::Registry::HKEY_CURRENT_USER;

use windows::Win32::System::WinRT::{RoInitialize, RoUninitialize, RO_INIT_MULTITHREADED};


use crate::reg_values;

use crate::shell_text;


const REPOSITORY_PACKAGES: &str = r"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

const MAX_PACKAGES: usize = 4096;

const MAX_OUTPUT_BYTES: usize = 8 * 1024 * 1024;

const METADATA_READERS: usize = 6;

const CONVENTIONAL_LOGOS: &[&str] = &[
    "assets\\icon.png",
    "assets\\Square44x44Logo.targetsize-48_altform-unplated.png",
    "assets\\Square44x44Logo.targetsize-44_altform-unplated.png",
    "assets\\Square150x150Logo.scale-200.png",
    "assets\\StoreLogo.scale-200.png",
    "assets\\StoreLogo.png",
    "assets\\Square44x44Logo.png",
    "assets\\Square150x150Logo.png",
];

struct Apartment;

#[derive(Clone)]
pub(crate) struct AppRow {
    name: String,
    full_name: String,
    family_name: String,
    display_name: String,
    publisher_display_name: String,
    publisher_id: String,
    installed_root: Option<String>,
    logo_relative: Option<String>,
}

enum Metadata {
    Skip,
    Ready(AppRow),
    Failed,
}

mod part1;
mod part2;

#[allow(unused_imports)]
pub(crate) use part2::{find_package, logo_row, read_rows, resolve_logo};
#[cfg(test)]
mod tests;
