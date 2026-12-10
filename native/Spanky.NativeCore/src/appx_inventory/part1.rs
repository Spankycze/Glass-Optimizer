use super::*;
use super::part2::*;

impl Apartment {
    pub(super) fn new() -> Option<Self> {
        unsafe { RoInitialize(RO_INIT_MULTITHREADED) }.ok()?;
        Some(Self)
    }
}

impl Drop for Apartment {
    fn drop(&mut self) {
        unsafe { RoUninitialize() };
    }
}

pub(super) fn cancelled(cancel: *const i32) -> bool {
    !cancel.is_null() && unsafe { std::ptr::read_volatile(cancel) } != 0
}

pub(super) fn decode_cell(cell: &str) -> Option<String> {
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

pub(super) fn repository_value(full_name: &str, value_name: &str) -> Option<String> {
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

pub(super) fn repository_root(full_name: &str) -> Option<String> {
    let root = repository_value(full_name, "PackageRootFolder")?;
    if root.is_empty() {
        return None;
    }
    Path::new(&root)
        .join("AppxManifest.xml")
        .is_file()
        .then_some(root)
}

pub(super) fn resource_name(text: &str) -> bool {
    text.get(..12)
        .is_some_and(|prefix| prefix.eq_ignore_ascii_case("ms-resource:"))
}

pub(super) fn display_name(package: &windows::ApplicationModel::Package, full_name: &str) -> Option<String> {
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

pub(super) fn package_details(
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

pub(super) fn read_metadata(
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

pub(super) fn collect_packages(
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
