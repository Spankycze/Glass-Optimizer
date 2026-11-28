use serde::{Deserialize, Deserializer, Serialize};
use std::fs;
use std::io;
use std::path::{Path, PathBuf};
use std::sync::{Mutex, OnceLock};
use std::time::SystemTime;

pub const PROFILE_WRITE_MUTEX_NAME: &str = "Local\\SpankyhoOptimizer.FanProfile.AtomicSave";

static PROFILE_CACHE: OnceLock<Mutex<ProfileCache>> = OnceLock::new();

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
struct FileStamp {
    modified: SystemTime,
    length: u64,
}

struct ProfileCache {
    path: PathBuf,
    stamp: Option<FileStamp>,
    profile: FanProfile,
}

impl Default for ProfileCache {
    fn default() -> Self {
        Self {
            path: PathBuf::new(),
            stamp: None,
            profile: FanProfile::default(),
        }
    }
}

#[derive(Clone, Debug, Deserialize, PartialEq, Serialize)]
#[serde(default, rename_all = "PascalCase")]
pub struct FanProfile {
    pub target_rpm: i32,
    pub motherboard_pwm: bool,
    pub argb_sync: bool,
    #[serde(deserialize_with = "deserialize_nullable_effect_name")]
    pub effect_name: String,
    pub effect_mode: u8,
    pub effect_speed: u8,
    pub effect_direction: u8,
    #[serde(deserialize_with = "deserialize_nullable_hex_color")]
    pub hex_color: String,
    pub brightness_percent: i32,

    pub auto_curve_enabled: bool,
    pub curve_temp1: i32,
    pub curve_rpm1: i32,
    pub curve_temp2: i32,
    pub curve_rpm2: i32,
    pub curve_temp3: i32,
    pub curve_rpm3: i32,
    pub curve_temp4: i32,
    pub curve_rpm4: i32,

    #[serde(deserialize_with = "deserialize_nullable_vec")]
    pub channel_target_rpms: Vec<i32>,
    #[serde(deserialize_with = "deserialize_nullable_vec")]
    pub channel_curve_enabled: Vec<bool>,
    #[serde(deserialize_with = "deserialize_nullable_vec")]
    pub channel_curve_rpm1: Vec<i32>,
    #[serde(deserialize_with = "deserialize_nullable_vec")]
    pub channel_curve_rpm2: Vec<i32>,
    #[serde(deserialize_with = "deserialize_nullable_vec")]
    pub channel_curve_rpm3: Vec<i32>,
    #[serde(deserialize_with = "deserialize_nullable_vec")]
    pub channel_curve_rpm4: Vec<i32>,
    #[serde(deserialize_with = "deserialize_nullable_string_vec")]
    pub channel_rgb_hex: Vec<String>,
    #[serde(deserialize_with = "deserialize_nullable_vec")]
    pub channel_max_rpms: Vec<i32>,
    #[serde(deserialize_with = "deserialize_nullable_vec")]
    pub channel_fan_counts: Vec<i32>,

    pub cpu_temp_target_enabled: bool,
    pub cpu_temp_target_c: i32,
    pub ai_smart_runtime_enabled: bool,
}

impl Default for FanProfile {
    fn default() -> Self {
        Self {
            target_rpm: 1100,
            motherboard_pwm: false,
            argb_sync: false,
            effect_name: "Static".to_owned(),
            effect_mode: 0x01,
            effect_speed: 0x01,
            effect_direction: 0,
            hex_color: "#5A00FF".to_owned(),
            brightness_percent: 100,
            auto_curve_enabled: false,
            curve_temp1: 40,
            curve_rpm1: 700,
            curve_temp2: 55,
            curve_rpm2: 1000,
            curve_temp3: 70,
            curve_rpm3: 1500,
            curve_temp4: 82,
            curve_rpm4: 2100,
            channel_target_rpms: vec![1100; 4],
            channel_curve_enabled: vec![false; 4],
            channel_curve_rpm1: vec![700; 4],
            channel_curve_rpm2: vec![1000; 4],
            channel_curve_rpm3: vec![1500; 4],
            channel_curve_rpm4: vec![2100; 4],
            channel_rgb_hex: vec!["#5A00FF".to_owned(); 4],
            channel_max_rpms: vec![2100; 4],
            channel_fan_counts: vec![0; 4],
            cpu_temp_target_enabled: false,
            cpu_temp_target_c: 65,
            ai_smart_runtime_enabled: true,
        }
    }
}

impl FanProfile {
    pub fn load(path: impl AsRef<Path>) -> io::Result<Self> {
        let path = path.as_ref();
        let mut cache = PROFILE_CACHE
            .get_or_init(|| Mutex::new(ProfileCache::default()))
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner());
        let stamp = match fs::metadata(path) {
            Ok(metadata) => Some(FileStamp {
                modified: metadata.modified().unwrap_or(SystemTime::UNIX_EPOCH),
                length: metadata.len(),
            }),
            Err(error) if error.kind() == io::ErrorKind::NotFound => None,
            Err(_) => return Ok(cache.profile_for(path)),
        };
        let Some(stamp) = stamp else {
            cache.path = path.to_path_buf();
            cache.stamp = None;
            cache.profile = Self::default();
            return Ok(cache.profile.clone());
        };
        if cache.path == path && cache.stamp == Some(stamp) {
            return Ok(cache.profile.clone());
        }
        let bytes = match fs::read(path) {
            Ok(bytes) => bytes,
            Err(_) => return Ok(cache.profile_for(path)),
        };
        let json = bytes
            .strip_prefix(&[0xEF, 0xBB, 0xBF])
            .unwrap_or(bytes.as_slice());
        let Ok(mut profile) = serde_json::from_slice::<Self>(json) else {
            return Ok(cache.profile_for(path));
        };
        profile.normalize();
        cache.path = path.to_path_buf();
        cache.stamp = Some(stamp);
        cache.profile = profile.clone();
        Ok(profile)
    }

    pub fn save(&self, path: impl AsRef<Path>) -> io::Result<()> {
        let mut normalized = self.clone();
        normalized.normalize();
        let json = serde_json::to_string_pretty(&normalized).map_err(io::Error::other)?;

        let mutex = crate::sync::acquire_named_mutex(PROFILE_WRITE_MUTEX_NAME, 5000)?;
        let Some(mutex) = mutex else {
            return Err(io::Error::new(
                io::ErrorKind::WouldBlock,
                "Fan profile save is busy; existing settings preserved.",
            ));
        };

        let result = crate::atomic_file::write_text_atomic(path.as_ref(), &json);
        mutex.release()?;
        result?;
        let mut cache = PROFILE_CACHE
            .get_or_init(|| Mutex::new(ProfileCache::default()))
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner());
        cache.path = path.as_ref().to_path_buf();
        cache.stamp = None;
        cache.profile = normalized;
        Ok(())
    }

    pub fn normalize(&mut self) {
        let mut normalized = self.clone();

        normalized.target_rpm = normalized.target_rpm.clamp(500, 2100);
        normalized.curve_rpm1 = normalized.curve_rpm1.clamp(500, 2100);
        normalized.curve_rpm2 = normalized.curve_rpm2.clamp(500, 2100);
        normalized.curve_rpm3 = normalized.curve_rpm3.clamp(500, 2100);
        normalized.curve_rpm4 = normalized.curve_rpm4.clamp(500, 2100);
        normalized.brightness_percent = normalized.brightness_percent.clamp(25, 100);
        normalized.cpu_temp_target_c = normalized.cpu_temp_target_c.clamp(50, 85);

        let temperature1 = normalized.curve_temp1.clamp(25, 70);
        let temperature2 = normalized.curve_temp2.max(temperature1 + 5).clamp(30, 80);
        let temperature3 = normalized.curve_temp3.max(temperature2 + 5).clamp(40, 90);
        let temperature4 = normalized.curve_temp4.max(temperature3 + 5).clamp(50, 100);
        normalized.curve_temp1 = temperature1;
        normalized.curve_temp2 = temperature2;
        normalized.curve_temp3 = temperature3;
        normalized.curve_temp4 = temperature4;

        normalize_four(
            &mut normalized.channel_target_rpms,
            normalized.target_rpm,
            |value| value.clamp(500, 2100),
        );
        normalize_four(&mut normalized.channel_curve_enabled, false, |value| value);
        normalize_four(
            &mut normalized.channel_curve_rpm1,
            normalized.curve_rpm1,
            |value| value.clamp(500, 2100),
        );
        normalize_four(
            &mut normalized.channel_curve_rpm2,
            normalized.curve_rpm2,
            |value| value.clamp(500, 2100),
        );
        normalize_four(
            &mut normalized.channel_curve_rpm3,
            normalized.curve_rpm3,
            |value| value.clamp(500, 2100),
        );
        normalize_four(
            &mut normalized.channel_curve_rpm4,
            normalized.curve_rpm4,
            |value| value.clamp(500, 2100),
        );
        normalize_four(&mut normalized.channel_max_rpms, 2100, |value| {
            value.clamp(1200, 2600)
        });
        normalize_four(&mut normalized.channel_fan_counts, 0, |value| {
            value.clamp(0, 4)
        });

        let color_fallback = normalized.hex_color.clone();
        normalize_four(
            &mut normalized.channel_rgb_hex,
            color_fallback.clone(),
            |value| {
                if try_parse_hex(&value).is_some() {
                    value.to_uppercase()
                } else {
                    color_fallback.clone()
                }
            },
        );

        *self = normalized;
    }
}

impl ProfileCache {
    fn profile_for(&self, path: &Path) -> FanProfile {
        if self.path == path {
            self.profile.clone()
        } else {
            FanProfile::default()
        }
    }
}

fn normalize_four<T: Clone>(values: &mut Vec<T>, fallback: T, mut normalize: impl FnMut(T) -> T) {
    if values.len() < 4 {
        values.resize_with(4, || fallback.clone());
    } else {
        values.truncate(4);
    }

    for value in values.iter_mut() {
        *value = normalize(std::mem::replace(value, fallback.clone()));
    }
}

fn try_parse_hex(value: &str) -> Option<(u8, u8, u8)> {
    let text = trim_dotnet_whitespace(value).trim_start_matches('#');
    if text.len() != 6 || !text.is_ascii() {
        return None;
    }

    fn byte(text: &str) -> Option<u8> {
        if text.len() == 2 && text.bytes().all(|value| value.is_ascii_hexdigit()) {
            u8::from_str_radix(text, 16).ok()
        } else {
            None
        }
    }

    Some((byte(&text[..2])?, byte(&text[2..4])?, byte(&text[4..6])?))
}

fn trim_dotnet_whitespace(mut value: &str) -> &str {
    while let Some(first) = value.chars().next() {
        if !is_dotnet_whitespace(first) {
            break;
        }
        value = &value[first.len_utf8()..];
    }
    while let Some(last) = value.chars().next_back() {
        if !is_dotnet_whitespace(last) {
            break;
        }
        value = &value[..value.len() - last.len_utf8()];
    }
    value
}

fn is_dotnet_whitespace(value: char) -> bool {
    value.is_whitespace() || matches!(value, '\u{001C}'..='\u{001F}')
}

fn deserialize_nullable_vec<'de, D, T>(deserializer: D) -> Result<Vec<T>, D::Error>
where
    D: Deserializer<'de>,
    T: Deserialize<'de>,
{
    Ok(Option::<Vec<T>>::deserialize(deserializer)?.unwrap_or_default())
}

fn deserialize_nullable_effect_name<'de, D>(deserializer: D) -> Result<String, D::Error>
where
    D: Deserializer<'de>,
{
    Ok(Option::<String>::deserialize(deserializer)?.unwrap_or_else(|| "Static".to_owned()))
}

fn deserialize_nullable_hex_color<'de, D>(deserializer: D) -> Result<String, D::Error>
where
    D: Deserializer<'de>,
{
    Ok(Option::<String>::deserialize(deserializer)?.unwrap_or_else(|| "#5A00FF".to_owned()))
}

fn deserialize_nullable_string_vec<'de, D>(deserializer: D) -> Result<Vec<String>, D::Error>
where
    D: Deserializer<'de>,
{
    let values = Option::<Vec<Option<String>>>::deserialize(deserializer)?;
    Ok(values
        .unwrap_or_default()
        .into_iter()
        .map(|value| value.unwrap_or_default())
        .collect())
}
