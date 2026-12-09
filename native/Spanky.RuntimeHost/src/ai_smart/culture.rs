use super::*;

/// Formátování `0` a `0.0` přes Windows NLS zachovává i .NET midpoint rounding.
pub(super) struct CurrentCultureNumbers {
    pub(super) decimal_separator: Vec<u16>,
    pub(super) thousand_separator: Vec<u16>,
    pub(super) negative_order: u32,
    pub(super) nan: String,
    pub(super) positive_infinity: String,
    pub(super) negative_infinity: String,
}

impl CurrentCultureNumbers {
    pub(super) fn new() -> Self {
        let decimal_separator =
            locale_text(LOCALE_SDECIMAL).unwrap_or_else(|| vec![b'.' as u16, 0]);
        let thousand_separator =
            locale_text(LOCALE_STHOUSAND).unwrap_or_else(|| vec![b',' as u16, 0]);
        let negative_order = locale_text(LOCALE_INEGNUMBER)
            .and_then(|raw| {
                let slice = raw.strip_suffix(&[0]).unwrap_or(&raw);
                String::from_utf16(slice).ok()?.parse().ok()
            })
            .unwrap_or(1);
        Self {
            decimal_separator,
            thousand_separator,
            negative_order,
            nan: locale_string(LOCALE_SNAN).unwrap_or_else(|| "NaN".to_string()),
            positive_infinity: locale_string(LOCALE_SPOSINFINITY)
                .unwrap_or_else(|| "∞".to_string()),
            negative_infinity: locale_string(LOCALE_SNEGINFINITY)
                .unwrap_or_else(|| "-∞".to_string()),
        }
    }

    pub(super) fn format(&self, value: f64, digits: u32) -> String {
        if value.is_nan() {
            return self.nan.clone();
        }
        if value == f64::INFINITY {
            return self.positive_infinity.clone();
        }
        if value == f64::NEG_INFINITY {
            return self.negative_infinity.clone();
        }

        let value_utf16: Vec<u16> = value.to_string().encode_utf16().chain(Some(0)).collect();
        let format = NUMBERFMTW {
            NumDigits: digits,
            LeadingZero: 1,
            Grouping: 0,
            lpDecimalSep: PWSTR(self.decimal_separator.as_ptr().cast_mut()),
            lpThousandSep: PWSTR(self.thousand_separator.as_ptr().cast_mut()),
            NegativeOrder: self.negative_order,
        };
        // SAFETY: Všechny UTF-16 buffery jsou nulou ukončené a žijí po celé volání;
        // NLS separátory pouze čte a NULL locale znamená aktuálního Windows uživatele.
        let required = unsafe {
            GetNumberFormatEx(
                PCWSTR::null(),
                0,
                PCWSTR(value_utf16.as_ptr()),
                Some(&format),
                None,
            )
        };
        if required <= 0 {
            return format!("{value:.*}", digits as usize);
        }
        let mut output = vec![0_u16; required as usize];
        // SAFETY: Výstupní buffer má právě vrácenou kapacitu včetně ukončovací nuly.
        let written = unsafe {
            GetNumberFormatEx(
                PCWSTR::null(),
                0,
                PCWSTR(value_utf16.as_ptr()),
                Some(&format),
                Some(&mut output),
            )
        };
        if written <= 0 || written as usize > output.len() {
            return format!("{value:.*}", digits as usize);
        }
        String::from_utf16_lossy(&output[..written as usize - 1])
    }
}

pub(super) fn locale_text(kind: u32) -> Option<Vec<u16>> {
    // SAFETY: NULL locale vybírá výchozí lokalitu uživatele a NULL buffer jen zjišťuje délku.
    let required = unsafe { GetLocaleInfoEx(PCWSTR::null(), kind, None) };
    if required <= 0 {
        return None;
    }
    let mut output = vec![0_u16; required as usize];
    // SAFETY: Buffer má vrácenou kapacitu včetně ukončovací nuly.
    let written = unsafe { GetLocaleInfoEx(PCWSTR::null(), kind, Some(&mut output)) };
    if written <= 0 || written as usize > output.len() {
        return None;
    }
    output.truncate(written as usize);
    Some(output)
}

pub(super) fn locale_string(kind: u32) -> Option<String> {
    let value = locale_text(kind)?;
    let slice = value.strip_suffix(&[0]).unwrap_or(&value);
    Some(String::from_utf16_lossy(slice))
}
