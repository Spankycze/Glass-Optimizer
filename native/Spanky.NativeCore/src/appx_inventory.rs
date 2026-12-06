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

impl Apartment {
    fn new() -> Option<Self> {
        unsafe { RoInitialize(RO_INIT_MULTITHREADED) }.ok()?;
        Some(Self)
    }
}

impl Drop for Apartment {
    fn drop(&mut self) {
        unsafe { RoUninitialize() };
    }
}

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

fn cancelled(cancel: *const i32) -> bool {
    !cancel.is_null() && unsafe { std::ptr::read_volatile(cancel) } != 0
}

fn decode_cell(cell: &str) -> Option<String> {
    if cell == "-" {
        return None;
    }
    if cell == "~" {
        return Some(String::new());
    }
    let cell = cell
        .strip_prefix("^-")
        .or_else(|| cell.strip_prefix("^~"))
        .unwrap_or(cell);
    let mut decoded = String::with_capacity(cell.len());
    let mut chars = cell.chars();
    while let Some(ch) = chars.next() {
        if ch != '^' {
            decoded.push(ch);
            continue;
        }
        match chars.next() {
            Some('^') => decoded.push('^'),
            Some('I') => decoded.push('\t'),
            Some('J') => decoded.push('\n'),
            Some('M') => decoded.push('\r'),
            Some('Z') => decoded.push('\0'),
            Some(other) => {
                decoded.push('^');
                decoded.push(other);
            }
            None => decoded.push('^'),
        }
    }
    Some(decoded)
}

fn repository_value(full_name: &str, value_name: &str) -> Option<String> {
    if full_name.is_empty() {
        return None;
    }
    let path = format!("{REPOSITORY_PACKAGES}\\{full_name}");
    let row = reg_values::read_value_row(HKEY_CURRENT_USER, 0, &path, value_name)?;
    let row = row.strip_suffix('\n')?;
    let (kind, data) = row.split_once('\t')?;
    if kind != "1" && kind != "2" {
        return None;
    }
    decode_cell(data)
}

fn repository_root(full_name: &str) -> Option<String> {
    let root = repository_value(full_name, "PackageRootFolder")?;
    if root.is_empty() {
        return None;
    }
    Path::new(&root)
        .join("AppxManifest.xml")
        .is_file()
        .then_some(root)
}

fn resource_name(text: &str) -> bool {
    text.get(..12)
        .is_some_and(|prefix| prefix.eq_ignore_ascii_case("ms-resource:"))
}

fn display_name(package: &windows::ApplicationModel::Package, full_name: &str) -> Option<String> {
    let mut cached = repository_value(full_name, "DisplayName");
    if cached.as_deref().is_some_and(|text| text.starts_with('@')) {
        if let Some(resolved) = cached.as_deref().and_then(shell_text::resolve) {
            cached = Some(resolved);
        }
    }
    match cached {
        Some(text) if !text.trim().is_empty() && !resource_name(&text) => Some(text),
        _ => package
            .DisplayName()
            .ok()
            .map(|text| text.to_string_lossy()),
    }
}

fn package_details(
    package: &windows::ApplicationModel::Package,
    full_name: &str,
) -> (Option<String>, Option<String>) {
    let root = repository_root(full_name).or_else(|| {
        package
            .InstalledLocation()
            .ok()
            .and_then(|folder| folder.Path().ok())
            .map(|path| path.to_string_lossy())
            .filter(|path| !path.is_empty())
    });
    let logo = package
        .Logo()
        .ok()
        .and_then(|uri| uri.Path().ok())
        .map(|path| path.to_string_lossy())
        .and_then(|path| percent_decode(&path))
        .map(|path| path.trim_start_matches(['/', '\\']).replace('/', "\\"))
        .filter(|path| !path.is_empty());
    (root, logo)
}

fn read_metadata(
    package: &windows::ApplicationModel::Package,
    include_details: bool,
    cancel: *const i32,
) -> Metadata {
    if cancelled(cancel) {
        return Metadata::Failed;
    }
    match package.IsFramework() {
        Ok(true) => return Metadata::Skip,
        Ok(false) => {}
        Err(_) => return Metadata::Failed,
    }
    let resource = match package.IsResourcePackage() {
        Ok(resource) => resource,
        Err(_) => return Metadata::Failed,
    };
    if resource {
        return Metadata::Skip;
    }
    let Some(id) = package.Id().ok() else {
        return Metadata::Failed;
    };
    let (Some(name), Some(full_name), Some(family_name), Some(publisher_id)) = (
        id.Name().ok().map(|text| text.to_string_lossy()),
        id.FullName().ok().map(|text| text.to_string_lossy()),
        id.FamilyName().ok().map(|text| text.to_string_lossy()),
        id.PublisherId().ok().map(|text| text.to_string_lossy()),
    ) else {
        return Metadata::Failed;
    };
    let Some(display) = display_name(package, &full_name) else {
        return Metadata::Failed;
    };
    let Some(publisher_display) = package
        .PublisherDisplayName()
        .ok()
        .map(|text| text.to_string_lossy())
    else {
        return Metadata::Failed;
    };
    let (installed_root, logo_relative) = if include_details {
        package_details(package, &full_name)
    } else {
        (None, None)
    };
    Metadata::Ready(AppRow {
        name,
        full_name,
        family_name,
        display_name: display,
        publisher_display_name: publisher_display,
        publisher_id,
        installed_root,
        logo_relative,
    })
}

fn collect_packages(
    manager: &windows::Management::Deployment::PackageManager,
    cancel: *const i32,
) -> Option<Vec<AgileReference<IUnknown>>> {
    let packages = manager
        .FindPackagesByUserSecurityId(&HSTRING::from(""))
        .ok()?;
    let iterator = packages.First().ok()?;
    let mut references = Vec::new();
    loop {
        if cancelled(cancel) {
            return None;
        }
        if !iterator.HasCurrent().ok()? {
            break;
        }
        let package = iterator.Current().ok()?;
        let unknown: IUnknown = package.cast().ok()?;
        references.push(AgileReference::new(&unknown).ok()?);
        if references.len() > MAX_PACKAGES {
            return None;
        }
        if !iterator.MoveNext().ok()? {
            break;
        }
    }
    Some(references)
}

pub(crate) fn read_rows(include_details: bool, cancel: *const i32) -> Option<String> {
    let _apartment = Apartment::new()?;
    let manager = windows::Management::Deployment::PackageManager::new().ok()?;
    let references = collect_packages(&manager, cancel)?;
    if references.is_empty() {
        return Some(String::new());
    }

    let workers = std::thread::available_parallelism()
        .map(|value| value.get())
        .unwrap_or(1)
        .clamp(1, METADATA_READERS)
        .min(references.len());
    let next = AtomicUsize::new(0);
    let cancel_address = cancel as usize;
    let mut slots: Vec<Option<Option<AppRow>>> = vec![None; references.len()];
    let mut failed = false;

    std::thread::scope(|scope| {
        let next = &next;
        let references = &references;
        let handles: Vec<_> = (0..workers)
            .map(|_| {
                scope.spawn(move || {
                    let _apartment = Apartment::new()?;
                    let mut local = Vec::new();
                    loop {
                        if cancelled(cancel_address as *const i32) {
                            return None;
                        }
                        let index = next.fetch_add(1, Ordering::Relaxed);
                        let Some(reference) = references.get(index) else {
                            break;
                        };
                        let unknown = reference.resolve().ok()?;
                        let package: windows::ApplicationModel::Package = unknown.cast().ok()?;
                        match read_metadata(&package, include_details, cancel_address as *const i32)
                        {
                            Metadata::Skip => local.push((index, None)),
                            Metadata::Ready(row) => local.push((index, Some(row))),
                            Metadata::Failed => {
                                if cancelled(cancel_address as *const i32) {
                                    return None;
                                }
                                local.push((index, None));
                            }
                        }
                    }
                    Some(local)
                })
            })
            .collect();
        for handle in handles {
            match handle.join() {
                Ok(Some(local)) => {
                    for (index, row) in local {
                        slots[index] = Some(row);
                    }
                }
                _ => failed = true,
            }
        }
    });
    if failed || slots.iter().any(Option::is_none) {
        return None;
    }
    let mut output = String::new();
    for row in slots.into_iter().flatten().flatten() {
        let _ = writeln!(
            output,
            "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}",
            reg_values::cell(Some(row.name)),
            reg_values::cell(Some(row.full_name)),
            reg_values::cell(Some(row.family_name)),
            reg_values::cell(Some(row.display_name)),
            reg_values::cell(Some(row.publisher_display_name)),
            reg_values::cell(Some(row.publisher_id)),
            reg_values::cell(row.installed_root),
            reg_values::cell(row.logo_relative),
        );
        if output.len() > MAX_OUTPUT_BYTES {
            return None;
        }
    }
    Some(output)
}

pub(crate) fn find_package(
    full_name: &str,
    all_users: bool,
    include_details: bool,
) -> Option<String> {
    if full_name.is_empty() {
        return None;
    }
    let _apartment = Apartment::new()?;
    let manager = windows::Management::Deployment::PackageManager::new().ok()?;
    let full_name = HSTRING::from(full_name);
    let package = if all_users {
        manager.FindPackageByPackageFullName(&full_name)
    } else {
        manager.FindPackageByUserSecurityIdPackageFullName(&HSTRING::from(""), &full_name)
    };
    let package = match package {
        Ok(package) => package,
        Err(error) if error.code().0 == 0 || error.code().0 == 0x8000_0403u32 as i32 => {
            return Some("-\n".to_string());
        }
        Err(_) => return None,
    };
    let id = package.Id().ok()?;
    let name = id.Name().ok()?.to_string_lossy();
    let framework = package.IsFramework().ok()?;
    let resource = if framework {
        false
    } else {
        package.IsResourcePackage().ok()?
    };
    let (installed_root, logo_relative) = if include_details {
        package_details(&package, &full_name.to_string_lossy())
    } else {
        (None, None)
    };
    Some(format!(
        "{}\t{}\t{}\t{}\t{}\n",
        reg_values::cell(Some(name)),
        u8::from(framework),
        u8::from(resource),
        reg_values::cell(installed_root),
        reg_values::cell(logo_relative),
    ))
}

fn percent_decode(text: &str) -> Option<String> {
    let bytes = text.as_bytes();
    let mut decoded = Vec::with_capacity(bytes.len());
    let mut index = 0usize;
    while index < bytes.len() {
        if bytes[index] == b'%' && index + 2 < bytes.len() {
            if let (Some(high), Some(low)) = (hex(bytes[index + 1]), hex(bytes[index + 2])) {
                decoded.push(high * 16 + low);
                index += 3;
                continue;
            }
        }
        decoded.push(bytes[index]);
        index += 1;
    }
    String::from_utf8(decoded).ok()
}

fn hex(byte: u8) -> Option<u8> {
    match byte {
        b'0'..=b'9' => Some(byte - b'0'),
        b'a'..=b'f' => Some(byte - b'a' + 10),
        b'A'..=b'F' => Some(byte - b'A' + 10),
        _ => None,
    }
}

fn logo_variant_score(path: &Path) -> i32 {
    let Some(stem) = path.file_stem() else {
        return i32::MIN;
    };
    let name = stem.to_string_lossy().to_ascii_lowercase();
    let mut score = 0;
    if name.contains("altform-unplated") {
        score += 120;
    }
    if name.contains("targetsize-48") {
        score += 520;
    } else if name.contains("targetsize-44") {
        score += 510;
    } else if name.contains("targetsize-64") {
        score += 500;
    } else if name.contains("targetsize-32") {
        score += 490;
    } else if name.contains("scale-200") {
        score += 440;
    } else if name.contains("scale-150") {
        score += 430;
    } else if name.contains("scale-125") {
        score += 420;
    } else if name.contains("scale-100") {
        score += 410;
    } else if name.contains("targetsize-") {
        score += 360;
    } else if name.contains("scale-") {
        score += 320;
    }
    if name.contains("contrast-") {
        score -= 40;
    }
    score
}

pub(crate) fn resolve_logo(root: &str, relative: &str) -> Option<String> {
    if root.is_empty() {
        return None;
    }
    if !relative.is_empty() {
        if let Some(path) = resolve_explicit_logo(root, relative) {
            return Some(path);
        }
    }
    conventional_logo(root)
}

fn resolve_explicit_logo(root: &str, relative: &str) -> Option<String> {
    let relative = percent_decode(relative)?.replace('/', "\\");
    if relative.contains('\0') {
        return None;
    }
    let relative_path = Path::new(&relative);
    let candidate = if relative_path.is_absolute() {
        relative_path.to_path_buf()
    } else {
        if relative_path.components().any(|component| {
            matches!(
                component,
                Component::Prefix(_) | Component::RootDir | Component::ParentDir
            )
        }) {
            return None;
        }
        PathBuf::from(root).join(relative_path)
    };
    if candidate.is_file() {
        return Some(candidate.to_string_lossy().into_owned());
    }
    let directory = candidate.parent()?;
    let extension = candidate
        .extension()?
        .to_string_lossy()
        .to_ascii_lowercase();
    let stem = candidate
        .file_stem()?
        .to_string_lossy()
        .to_ascii_lowercase();
    if stem.is_empty() {
        return None;
    }
    let mut best: Option<(i32, usize, PathBuf)> = None;
    for entry in std::fs::read_dir(directory).ok()? {
        let Ok(entry) = entry else {
            continue;
        };
        let path = entry.path();
        if !path.is_file() {
            continue;
        }
        let Some(name) = path.file_name() else {
            continue;
        };
        let name = name.to_string_lossy().to_ascii_lowercase();
        if name.starts_with(&stem) && name.ends_with(&extension) {
            let score = logo_variant_score(&path);
            let utf16_len = path.to_string_lossy().encode_utf16().count();
            let replace = match &best {
                None => true,
                Some((best_score, best_len, _)) => {
                    score > *best_score || (score == *best_score && utf16_len < *best_len)
                }
            };
            if replace {
                best = Some((score, utf16_len, path));
            }
        }
    }
    best.map(|(_, _, path)| path.to_string_lossy().into_owned())
}

fn conventional_logo(root: &str) -> Option<String> {
    for relative in CONVENTIONAL_LOGOS {
        let candidate = Path::new(root).join(relative);
        if candidate.is_file() {
            return Some(candidate.to_string_lossy().into_owned());
        }
    }
    None
}

pub(crate) fn logo_row(root: &str, relative: &str) -> String {
    let cell = match resolve_logo(root, relative) {
        Some(path) => reg_values::cell(Some(path)),
        None => "-".to_string(),
    };
    format!("{cell}\n")
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn resource_name_matches_ascii_case_insensitively() {
        assert!(resource_name("ms-resource:AppName"));
        assert!(resource_name("MS-RESOURCE:DisplayName"));
        assert!(!resource_name("ms-resource"));
        assert!(!resource_name("Spankyho Optimizer"));
        assert!(!resource_name(""));
    }

    #[test]
    fn resolve_explicit_logo_picks_highest_scoring_variant() {
        let dir = std::env::temp_dir().join(format!(
            "spanky_appx_logo_test_{}",
            std::process::id()
        ));
        let assets = dir.join("Assets");
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&assets).expect("create temp assets dir");
        let scale100 = assets.join("Logo.scale-100.png");
        let target48 = assets.join("Logo.targetsize-48_altform-unplated.png");
        let contrast = assets.join("Logo.targetsize-48_altform-unplated_contrast-white.png");
        std::fs::write(&scale100, b"a").expect("write scale100");
        std::fs::write(&target48, b"b").expect("write target48");
        std::fs::write(&contrast, b"c").expect("write contrast");

        let resolved = resolve_explicit_logo(&dir.to_string_lossy(), "Assets/Logo.png");
        let _ = std::fs::remove_dir_all(&dir);

        assert_eq!(resolved, Some(target48.to_string_lossy().into_owned()));
    }
}
