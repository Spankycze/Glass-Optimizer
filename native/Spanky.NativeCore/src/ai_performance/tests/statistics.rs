use std::cmp::Ordering;

use super::super::statistics::{
    median, number_order, spanky_ai_performance_median, spanky_ai_performance_window_median,
};
use super::super::MAX_SAMPLES;
use super::{units, window_at};

#[test]
fn median_orders_values_and_averages_the_middle_pair() {
    assert_eq!(median(&mut [3.0, 1.0, 2.0]), 2.0);
    assert_eq!(median(&mut [4.0, 1.0, 3.0, 2.0]), 2.5);
    assert_eq!(median(&mut [7.0]), 7.0);
}

#[test]
fn median_reports_empty_input_as_nan_and_orders_nan_first() {
    assert!(median(&mut []).is_nan());
    assert_eq!(median(&mut [2.0, f64::NAN, 1.0]), 1.0);
    assert_eq!(number_order(&1.0, &1.0), Ordering::Equal);
}

#[test]
fn performance_median_copies_small_inputs_onto_the_stack() {
    let input = [9.0, 1.0, 5.0, 3.0, 7.0];
    let mut output = 0.0;
    assert_eq!(
        unsafe { spanky_ai_performance_median(input.as_ptr(), input.len() as u32, &mut output) },
        1
    );
    assert_eq!(output, 5.0);

    let large: Vec<f64> = (0..33).map(f64::from).collect();
    assert_eq!(
        unsafe { spanky_ai_performance_median(large.as_ptr(), large.len() as u32, &mut output) },
        1
    );
    assert_eq!(output, 16.0);
}

#[test]
fn performance_median_reports_an_empty_window_as_nan() {
    let mut output = 0.0;
    assert_eq!(
        unsafe { spanky_ai_performance_median(std::ptr::null(), 0, &mut output) },
        1
    );
    assert!(output.is_nan());
}

#[test]
fn performance_median_rejects_unreadable_output_and_oversized_input() {
    let input = [1.0];
    let mut output = 0.0;
    assert_eq!(
        unsafe { spanky_ai_performance_median(input.as_ptr(), 1, std::ptr::null_mut()) },
        0
    );
    assert_eq!(
        unsafe {
            spanky_ai_performance_median(input.as_ptr(), MAX_SAMPLES as u32 + 1, &mut output)
        },
        0
    );
}

#[test]
fn performance_window_median_uses_the_requested_metric() {
    let workload = units("game");
    let mut window = window_at(&workload, 0, 6, 10.0, 20.0);
    for (index, sample) in window.iter_mut().enumerate() {
        sample.fixed_work = 10.0 + index as f64;
    }
    let mut output = 0.0;
    assert_eq!(
        unsafe { spanky_ai_performance_window_median(window.as_ptr(), 6, 0, &mut output) },
        1
    );
    assert_eq!(output, 12.5);
    assert_eq!(
        unsafe { spanky_ai_performance_window_median(window.as_ptr(), 6, 6, &mut output) },
        0
    );
}

#[test]
fn performance_window_median_refuses_an_absent_temperature() {
    let workload = units("game");
    let mut window = window_at(&workload, 0, 6, 10.0, 20.0);
    window[5].temperature_present = 0;
    let mut output = 0.0;
    assert_eq!(
        unsafe { spanky_ai_performance_window_median(window.as_ptr(), 6, 4, &mut output) },
        0
    );
}
