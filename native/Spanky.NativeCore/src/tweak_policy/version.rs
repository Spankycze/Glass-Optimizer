//! Windows-build version matrix.

use super::codes::*;
use super::types::*;

pub(crate) fn check_version_matrix(
    current_build: i32,
    min_windows_build: i32,
    tested_through_build: i32,
) -> TweakVersionMatrixResult {
    let ceiling = if tested_through_build > 0 {
        tested_through_build
    } else {
        OPTIMIZER_TESTED_THROUGH_BUILD
    };

    if current_build < min_windows_build {
        return TweakVersionMatrixResult {
            supported: 0,
            tested: 0,
            status_code: VERSION_UNSUPPORTED,
            _reserved: 0,
            tested_through_build: ceiling,
        };
    }

    let tested = current_build <= ceiling;
    TweakVersionMatrixResult {
        supported: 1,
        tested: u8::from(tested),
        status_code: if tested {
            VERSION_SUPPORTED_TESTED
        } else {
            VERSION_SUPPORTED_NEWER
        },
        _reserved: 0,
        tested_through_build: ceiling,
    }
}
