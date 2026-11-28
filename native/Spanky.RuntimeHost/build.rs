//! Vkládá do hosta zdroj `VERSIONINFO` (`FileVersion`, `ProductVersion`), aby
//! release brána i Windows četly verzi stejně jako u bývalého spravovaného hosta.
//! Zdroj se zapisuje rovnou v binárním formátu `.res`, takže sestavení nepotřebuje
//! `rc.exe` ani další závislost. Verzi určuje `SPANKY_VERSION` z build skriptu;
//! bez něj (ruční `cargo build`) slouží verze z `Cargo.toml`.

use std::{env, fs, path::PathBuf};

const RES_HEADER_BYTES: usize = 32;
const RT_VERSION: u16 = 0x0010;

fn main() {
    println!("cargo:rerun-if-changed=build.rs");
    println!("cargo:rerun-if-env-changed=SPANKY_VERSION");
    let version = match env::var("SPANKY_VERSION") {
        Ok(value) if !value.trim().is_empty() => value.trim().to_owned(),
        _ => env::var("CARGO_PKG_VERSION").expect("CARGO_PKG_VERSION"),
    };
    // Změna verze musí přeložit i `paths::version()` a znovu slinkovat binárku.
    println!("cargo:rustc-env=SPANKY_HOST_VERSION={version}");
    let out = PathBuf::from(env::var("OUT_DIR").expect("OUT_DIR")).join("version.res");
    fs::write(&out, resource(&version)).expect("write version.res");
    println!("cargo:rustc-link-arg-bins={}", out.display());
}

fn resource(version: &str) -> Vec<u8> {
    let (ms, ls) = file_version_parts(version);
    let fixed: Vec<u8> = [
        0xFEEF_04BD, // dwSignature
        0x0001_0000, // dwStrucVersion
        ms,
        ls,
        ms,
        ls,
        0x0000_003F, // dwFileFlagsMask
        0,           // dwFileFlags
        0x0004_0004, // dwFileOS = VOS_NT_WINDOWS32
        0x0000_0001, // dwFileType = VFT_APP
        0,           // dwFileSubtype
        0,           // dwFileDateMS
        0,           // dwFileDateLS
    ]
    .into_iter()
    .flat_map(u32::to_le_bytes)
    .collect();
    let strings = [
        ("CompanyName", "SpankyhoOptimizer.RuntimeHost".to_owned()),
        (
            "FileDescription",
            "SpankyhoOptimizer.RuntimeHost".to_owned(),
        ),
        ("FileVersion", format!("{version}.0")),
        (
            "InternalName",
            "SpankyhoOptimizer.RuntimeHost.exe".to_owned(),
        ),
        ("LegalCopyright", " ".to_owned()),
        (
            "OriginalFilename",
            "SpankyhoOptimizer.RuntimeHost.exe".to_owned(),
        ),
        ("ProductName", "SpankyhoOptimizer.RuntimeHost".to_owned()),
        ("ProductVersion", version.to_owned()),
    ];
    let mut table = Vec::new();
    for (key, value) in &strings {
        table.extend_from_slice(&text_node(key, value));
    }
    let string_file_info = node(0, 1, "StringFileInfo", &node(0, 1, "040904B0", &table));
    // en-US (0x0409) v Unicode (1200 = 0x04B0).
    let var_file_info = node(
        0,
        1,
        "VarFileInfo",
        &node(4, 0, "Translation", &0x04B0_0409u32.to_le_bytes()),
    );
    let info = node(
        52,
        0,
        "VS_VERSION_INFO",
        &[
            fixed.as_slice(),
            string_file_info.as_slice(),
            var_file_info.as_slice(),
        ]
        .concat(),
    );

    // Soubor `.res` začíná prázdným zdrojem typu 0; podle něj linker formát pozná.
    let mut out = Vec::with_capacity(2 * RES_HEADER_BYTES + info.len());
    out.extend_from_slice(&res_header(0, 0, 0));
    out.extend_from_slice(&res_header(info.len(), RT_VERSION, 1));
    out.extend_from_slice(&info);
    out
}

/// Hlavička jednoho zdroje v souboru `.res`; typ i jméno jsou ordové hodnoty
/// (příznak 0FFFFh před číslem) a poslední dvojice je jazyk en-US.
fn res_header(data_size: usize, kind: u16, name: u16) -> [u8; RES_HEADER_BYTES] {
    let mut header = [0; RES_HEADER_BYTES];
    header[0..4].copy_from_slice(&(data_size as u32).to_le_bytes());
    header[4..8].copy_from_slice(&(RES_HEADER_BYTES as u32).to_le_bytes());
    header[8..10].copy_from_slice(&0xFFFFu16.to_le_bytes());
    header[10..12].copy_from_slice(&kind.to_le_bytes());
    header[12..14].copy_from_slice(&0xFFFFu16.to_le_bytes());
    header[14..16].copy_from_slice(&name.to_le_bytes());
    header[20..24].copy_from_slice(&[0x30, 0x00, 0x09, 0x04]); // MemoryFlags, LanguageId
    header
}

/// Číselná verze pro pevnou část zdroje: horní a spodní DWORD `FileVersion`.
fn file_version_parts(version: &str) -> (u32, u32) {
    let mut parts = [0u16; 4];
    for (part, value) in parts.iter_mut().zip(version.split('.')) {
        *part = value
            .parse()
            .unwrap_or_else(|_| panic!("invalid host version `{version}`"));
    }
    (
        u32::from(parts[0]) << 16 | u32::from(parts[1]),
        u32::from(parts[2]) << 16 | u32::from(parts[3]),
    )
}

/// Uzel stromu verze: hlavička, klíč, tělo a zarovnání na 4 bajty. `wLength`
/// zahrnuje i koncové zarovnání, takže další sourozenec začíná hned za uzlem.
fn node(value_length: u16, value_type: u16, key: &str, body: &[u8]) -> Vec<u8> {
    let mut out = vec![0; 6];
    out.extend(key.encode_utf16().chain(Some(0)).flat_map(u16::to_le_bytes));
    align(&mut out);
    out.extend_from_slice(body);
    align(&mut out);
    let length = u16::try_from(out.len()).expect("version node length");
    out[..6].copy_from_slice(
        &[
            length.to_le_bytes(),
            value_length.to_le_bytes(),
            value_type.to_le_bytes(),
        ]
        .concat(),
    );
    out
}

/// Textová hodnota; `wValueLength` počítá znaky včetně ukončovací nuly.
fn text_node(key: &str, value: &str) -> Vec<u8> {
    let units: Vec<u16> = value.encode_utf16().chain(Some(0)).collect();
    let body: Vec<u8> = units.iter().flat_map(|unit| unit.to_le_bytes()).collect();
    let length = u16::try_from(units.len()).expect("string length");
    node(length, 1, key, &body)
}

fn align(bytes: &mut Vec<u8>) {
    bytes.resize(bytes.len().div_ceil(4) * 4, 0);
}
