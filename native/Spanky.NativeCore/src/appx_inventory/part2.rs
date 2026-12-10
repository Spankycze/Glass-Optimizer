use super::*;
use super::part1::*;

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

pub(super) fn percent_decode(text: &str) -> Option<String> {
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

pub(super) fn hex(byte: u8) -> Option<u8> {
    match byte {
        b'0'..=b'9' => Some(byte - b'0'),
        b'a'..=b'f' => Some(byte - b'a' + 10),
        b'A'..=b'F' => Some(byte - b'A' + 10),
        _ => None,
    }
}

pub(super) fn logo_variant_score(path: &Path) -> i32 {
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

pub(super) fn resolve_explicit_logo(root: &str, relative: &str) -> Option<String> {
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

pub(super) fn conventional_logo(root: &str) -> Option<String> {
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
