use super::*;

#[test]
fn ordering_preferences_and_rotation_follow_documented_tie_breaks() {
    let base = super::ordering::BestApproved {
        offset: 0,
        benefit: 1.0,
        ram: 10.0,
        rollbacks: 1,
        age: 100,
    };
    let more = |offset: i32, benefit: f64, ram: f64, rollbacks: i32, age: i64| {
        approved_is_more_useful(
            &super::ordering::BestApproved {
                offset,
                benefit,
                ram,
                rollbacks,
                age,
            },
            &base,
        )
    };
    assert!(more(1, 1.0, 10.0, 0, 100));
    assert!(!more(1, 1.0, 10.0, 2, 100));
    assert!(more(1, 1.0, 10.0, 1, 50));
    assert!(!more(1, 1.0, 10.0, 1, 150));
    assert!(more(1, 1.0, 20.0, 1, 100));
    assert!(!more(1, 1.0, 5.0, 1, 100));
    assert!(more(1, 2.0, 10.0, 1, 100));
    assert!(!more(1, 0.5, 10.0, 1, 100));

    let mut order = [0, 1, 2, 3];
    fill_rotation(&mut order, 2);
    assert_eq!(order, [2, 3, 0, 1]);
    ordered_single_rotation(&mut order, 2, 4);
    assert_eq!(order, [2, 3, 0, 1]);
    let mut wrapped = [0, 1, 2, 3];
    fill_rotation(&mut wrapped, 3);
    assert_eq!(wrapped, [3, 0, 1, 2]);
    ordered_single_rotation(&mut wrapped, 1, 4);
    assert_eq!(wrapped, [1, 0, 3, 2]);
}
#[test]
fn ordered_args_validate_pointer_and_count_combinations() {
    let mut out = [0i32; 2];
    assert!(ordered_args_valid(
        0,
        std::ptr::null(),
        std::ptr::null(),
        out.as_mut_ptr()
    ));
    assert!(!ordered_args_valid(
        1,
        std::ptr::null(),
        std::ptr::null(),
        out.as_mut_ptr()
    ));
    assert!(!ordered_args_valid(
        2,
        std::ptr::null(),
        std::ptr::null(),
        out.as_mut_ptr()
    ));
    assert!(!ordered_args_valid(
        MAX_ITEMS + 1,
        std::ptr::null(),
        std::ptr::null(),
        out.as_mut_ptr()
    ));
}
