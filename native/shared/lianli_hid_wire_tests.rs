//! Assertions shared by the `lianli_hid` test modules of `Spanky.NativeCore` and
//! `Spanky.RuntimeHost`.
//!
//! Both crates ship their own copy of the module, so each test module includes
//! this file through `#[path]` and passes its own mapping functions in, which
//! keeps a single copy of the managed effect-speed and brightness table.

pub(super) fn assert_effect_speed_and_brightness_mappings(
    normalize_effect_speed: fn(u8) -> u8,
    map_brightness: fn(i32) -> u8,
) {
    assert_eq!(normalize_effect_speed(0), 0x02);
    assert_eq!(normalize_effect_speed(1), 0x01);
    assert_eq!(normalize_effect_speed(2), 0x00);
    assert_eq!(normalize_effect_speed(3), 0xFE);
    assert_eq!(normalize_effect_speed(0x42), 0x42);

    assert_eq!(map_brightness(-10), 0x08);
    assert_eq!(map_brightness(0), 0x08);
    assert_eq!(map_brightness(1), 0x03);
    assert_eq!(map_brightness(25), 0x03);
    assert_eq!(map_brightness(26), 0x02);
    assert_eq!(map_brightness(50), 0x02);
    assert_eq!(map_brightness(51), 0x01);
    assert_eq!(map_brightness(75), 0x01);
    assert_eq!(map_brightness(76), 0x00);
    assert_eq!(map_brightness(100), 0x00);
}
