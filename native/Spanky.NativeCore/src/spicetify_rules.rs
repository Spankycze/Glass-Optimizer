//! Pure parsing, status classification, config/theme validation and CLI/wrapper
//! formatting rules for SpicetifyService.

use std::collections::HashSet;

use std::panic::catch_unwind;


use crate::{bounded_utf16_or_empty, read_bounded_utf16_units};


const MAX_SHA_UNITS: usize = 256;

const MAX_CONFIG_VALUE_UNITS: usize = 16_384;

const MAX_ARG_UNITS: usize = 4_096;

const MAX_PATH_UNITS: usize = 4_096;

const MIN_INSTALLER_BYTES: usize = 64;

const MAX_INSTALLER_BYTES: usize = 524_288;

const MAX_COLOR_INI_BYTES: usize = 4 * 1024 * 1024;

pub(crate) const MARKETPLACE_READY: i32 = 0;

pub(crate) const MARKETPLACE_ERR_CLI_MISSING: i32 = 1;

pub(crate) const MARKETPLACE_ERR_DIR_MISSING: i32 = 2;

pub(crate) const MARKETPLACE_ERR_MANIFEST_MISSING: i32 = 3;

pub(crate) const MARKETPLACE_ERR_INDEX_MISSING: i32 = 4;

pub(crate) const MARKETPLACE_ERR_CUSTOM_APPS_MISSING: i32 = 5;

pub(crate) const MARKETPLACE_ERR_CUSTOM_APPS_NO_MARKETPLACE: i32 = 6;

use crate::write_utf8_buffer;

mod part1;
mod part2;

#[allow(unused_imports)]
pub use part1::{spanky_spicetify_is_valid_github_commit};
#[allow(unused_imports)]
pub use part2::{
    spanky_spicetify_build_marketplace_wrapper_utf8,
    spanky_spicetify_build_theme_config_args_utf8, spanky_spicetify_classify_marketplace,
    spanky_spicetify_is_valid_marketplace_installer, spanky_spicetify_parse_color_schemes_utf8,
};
#[cfg(test)]
mod tests;
