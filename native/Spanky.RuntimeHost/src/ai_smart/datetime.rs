use super::*;

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(super) enum DateTimeKind {
    Unspecified,
    Utc,
    Local,
}

/// .NET `DateTime` v modelu: ticky i `Kind` musí přežít JSON roundtrip.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(super) struct SmartDateTime {
    pub(super) value: DotNetDateTime,
    pub(super) kind: DateTimeKind,
}

impl SmartDateTime {
    pub(super) const MIN_VALUE: Self = Self {
        value: DotNetDateTime::MIN_VALUE,
        kind: DateTimeKind::Unspecified,
    };

    pub(super) fn utc_now() -> Self {
        Self {
            value: DotNetDateTime::utc_now(),
            kind: DateTimeKind::Utc,
        }
    }

    pub(super) fn from_abi(ticks: i64, kind: i32) -> Self {
        let value = DotNetDateTime::from_ticks(ticks).unwrap_or(Self::MIN_VALUE.value);
        let kind = match kind {
            0 => DateTimeKind::Unspecified,
            1 => DateTimeKind::Utc,
            2 => DateTimeKind::Local,
            _ => DateTimeKind::Unspecified,
        };
        Self { value, kind }
    }

    pub(super) fn ticks(self) -> i64 {
        self.value.ticks()
    }

    pub(super) const fn kind_code(self) -> i32 {
        match self.kind {
            DateTimeKind::Unspecified => 0,
            DateTimeKind::Utc => 1,
            DateTimeKind::Local => 2,
        }
    }

    pub(super) fn parse(value: &str) -> Option<Self> {
        let bytes = value.as_bytes();
        if bytes.len() == 10 && bytes[4] == b'-' && bytes[7] == b'-' {
            let normalized = format!("{value}T00:00:00Z");
            return Some(Self {
                value: DotNetDateTime::parse(&normalized)?,
                kind: DateTimeKind::Unspecified,
            });
        }

        let (core, kind, offset) = split_datetime_zone(value)?;
        let core_bytes = core.as_bytes();
        if core_bytes.len() < 16
            || core_bytes.get(4) != Some(&b'-')
            || core_bytes.get(7) != Some(&b'-')
            || core_bytes.get(10) != Some(&b'T')
            || core_bytes.get(13) != Some(&b':')
        {
            return None;
        }

        // System.Text.Json přijímá minuty bez sekund, libovolný počet desetinných
        // číslic (zachovává prvních sedm) a offset tvaru ±HH i ±HH:MM.
        let normalized_core = if core_bytes.len() == 16 {
            format!("{core}:00")
        } else if core_bytes.len() == 19 {
            core.to_owned()
        } else if core_bytes.len() > 20 && core_bytes[19] == b'.' {
            let digits = &core_bytes[20..];
            if digits.is_empty() || !digits.iter().all(u8::is_ascii_digit) {
                return None;
            }
            let retained = core.get(20..usize::min(core.len(), 27))?;
            let fraction = retained
                .parse::<u32>()
                .ok()?
                .checked_mul(10_u32.pow(7 - retained.len() as u32))?;
            format!("{}.{fraction:07}", &core[..19])
        } else {
            return None;
        };
        let normalized = format!("{normalized_core}{offset}");
        let parsed = DotNetDateTime::parse(&normalized)?;
        Some(Self {
            value: match kind {
                DateTimeKind::Unspecified | DateTimeKind::Utc => parsed,
                DateTimeKind::Local => DotNetDateTime::from_ticks(utc_to_local(parsed.ticks())?)?,
            },
            kind,
        })
    }

    pub(super) fn to_roundtrip(self) -> Option<String> {
        let calendar = self.value.to_roundtrip();
        let mut local = calendar.strip_suffix('Z').unwrap_or(&calendar).to_owned();
        // System.Text.Json oproti DateTime.ToString("O") odstraní koncové nuly
        // frakce a při celé sekundě vypustí i desetinnou tečku.
        if let Some(decimal) = local.rfind('.') {
            let fraction = &local[decimal + 1..];
            let significant = fraction.trim_end_matches('0');
            if significant.is_empty() {
                local.truncate(decimal);
            } else {
                local.truncate(decimal + 1 + significant.len());
            }
        }
        match self.kind {
            DateTimeKind::Unspecified => Some(local),
            DateTimeKind::Utc => Some(format!("{local}Z")),
            DateTimeKind::Local => {
                let utc_ticks = local_to_utc(self.ticks())?;
                let offset = (self.ticks() - utc_ticks) / TICKS_PER_SECOND;
                let sign = if offset < 0 { '-' } else { '+' };
                let absolute = offset.unsigned_abs();
                Some(format!(
                    "{local}{sign}{:02}:{:02}",
                    absolute / 3600,
                    absolute % 3600 / 60
                ))
            }
        }
    }
}

pub(super) fn split_datetime_zone(value: &str) -> Option<(&str, DateTimeKind, String)> {
    let bytes = value.as_bytes();
    if bytes.last() == Some(&b'Z') {
        return Some((
            value.get(..value.len() - 1)?,
            DateTimeKind::Utc,
            "Z".to_owned(),
        ));
    }

    let offset_position =
        if bytes.len() >= 3 && matches!(bytes.get(bytes.len() - 3), Some(b'+' | b'-')) {
            bytes.len() - 3
        } else if bytes.len() >= 6 && matches!(bytes.get(bytes.len() - 6), Some(b'+' | b'-')) {
            bytes.len() - 6
        } else {
            return Some((value, DateTimeKind::Unspecified, "Z".to_owned()));
        };
    let suffix = value.get(offset_position..)?;
    if suffix.len() != 3 && suffix.len() != 6 {
        return None;
    }
    let suffix_bytes = suffix.as_bytes();
    if !suffix_bytes[1..3].iter().all(u8::is_ascii_digit) {
        return None;
    }
    let hours = suffix.get(1..3)?.parse::<u32>().ok()?;
    let minutes = if suffix.len() == 3 {
        0
    } else {
        if suffix_bytes[3] != b':' || !suffix_bytes[4..6].iter().all(u8::is_ascii_digit) {
            return None;
        }
        suffix.get(4..6)?.parse::<u32>().ok()?
    };
    if hours > 14 || minutes > 59 || hours * 60 + minutes > 14 * 60 {
        return None;
    }
    let normalized = if suffix.len() == 3 {
        format!("{suffix}:00")
    } else {
        suffix.to_owned()
    };
    Some((
        value.get(..offset_position)?,
        DateTimeKind::Local,
        normalized,
    ))
}

impl Serialize for SmartDateTime {
    fn serialize<S: Serializer>(&self, serializer: S) -> Result<S::Ok, S::Error> {
        let value = self
            .to_roundtrip()
            .ok_or_else(|| serde::ser::Error::custom("invalid local .NET DateTime"))?;
        serializer.serialize_str(&value)
    }
}

impl<'de> Deserialize<'de> for SmartDateTime {
    fn deserialize<D: Deserializer<'de>>(deserializer: D) -> Result<Self, D::Error> {
        let value = String::deserialize(deserializer)?;
        Self::parse(&value).ok_or_else(|| de::Error::custom("invalid .NET DateTime"))
    }
}

impl Default for SmartDateTime {
    fn default() -> Self {
        Self::MIN_VALUE
    }
}

pub(super) fn to_filetime(ticks: i64) -> Option<FILETIME> {
    let windows_ticks = u64::try_from(ticks.checked_sub(TICKS_AT_UNIX_EPOCH)?).ok()?;
    Some(FILETIME {
        dwLowDateTime: windows_ticks as u32,
        dwHighDateTime: (windows_ticks >> 32) as u32,
    })
}

pub(super) fn from_filetime(value: FILETIME) -> Option<DotNetDateTime> {
    let windows_ticks = (u64::from(value.dwHighDateTime) << 32) | u64::from(value.dwLowDateTime);
    let ticks = i64::try_from(windows_ticks.checked_add(TICKS_AT_UNIX_EPOCH as u64)?).ok()?;
    DotNetDateTime::from_ticks(ticks)
}

pub(super) fn utc_to_local(ticks: i64) -> Option<i64> {
    let utc = to_filetime(ticks)?;
    let mut local = FILETIME::default();
    // SAFETY: Oba ukazatele směřují na platné FILETIME struktury žijící po celé volání.
    unsafe { FileTimeToLocalFileTime(&utc, &mut local) }.ok()?;
    from_filetime(local).map(|value| value.ticks())
}

pub(super) fn local_to_utc(ticks: i64) -> Option<i64> {
    let local = to_filetime(ticks)?;
    let mut utc = FILETIME::default();
    // SAFETY: Oba ukazatele směřují na platné FILETIME struktury žijící po celé volání.
    unsafe { LocalFileTimeToFileTime(&local, &mut utc) }.ok()?;
    from_filetime(utc).map(|value| value.ticks())
}
