use super::super::accumulator::*;
use super::units;

#[test]
fn accumulator_drops_ignored_items_from_the_ranking() {
    let handle = spanky_ai_accumulator_create();
    assert!(!handle.is_null());
    let idle = units("Idle");
    let tool = units("SpankyhoOptimizer");
    let observed = units("Brave");
    let busy = units("Busy");
    unsafe {
        for (id, name, cpu, is_observed) in [
            (1, &idle, 9.0, 0u8),
            (2, &tool, 8.0, 0),
            (3, &observed, 7.0, 1),
            (4, &busy, 6.0, 0),
        ] {
            assert_eq!(
                spanky_ai_accumulator_add(
                    handle,
                    id,
                    name.as_ptr(),
                    name.len() as u32,
                    cpu,
                    is_observed
                ),
                1
            );
        }
        let mut output = vec![0u16; 256];
        let mut length = 0u32;
        assert_eq!(
            spanky_ai_accumulator_text(
                handle,
                output.as_mut_ptr(),
                output.len() as u32,
                &mut length
            ),
            1
        );
        let components = String::from_utf16_lossy(&output[..length as usize]);
        // Only observed items become components; ignored ones never appear.
        assert_eq!(components, "Brave");
        let mut total = f64::NAN;
        assert_eq!(spanky_ai_accumulator_total(handle, &mut total), 1);
        assert_eq!(total, 30.0);
        spanky_ai_accumulator_destroy(handle);
    }
}

#[test]
fn accumulator_keeps_one_component_per_case_insensitive_name() {
    let handle = spanky_ai_accumulator_create();
    assert!(!handle.is_null());
    let lower = units("brave");
    let upper = units("Brave");
    unsafe {
        for name in [&lower, &upper] {
            assert_eq!(
                spanky_ai_accumulator_add(
                    handle,
                    2, // component index derived by the caller; duplicates still fold
                    name.as_ptr(),
                    name.len() as u32,
                    1.0,
                    1
                ),
                1
            );
        }
        let mut output = vec![0u16; 256];
        let mut length = 0u32;
        assert_eq!(
            spanky_ai_accumulator_text(
                handle,
                output.as_mut_ptr(),
                output.len() as u32,
                &mut length
            ),
            1
        );
        let components = String::from_utf16_lossy(&output[..length as usize]);
        // The first spelling wins and the case-insensitive twin is not repeated.
        assert_eq!(components, "brave");
        spanky_ai_accumulator_destroy(handle);
    }
}
