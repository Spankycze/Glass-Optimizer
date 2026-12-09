use super::canonical::*;
use super::keys::*;
use super::metadata::*;
use super::raw::*;
use crate::user_feature_profile::*;

fn pack_utf16(items: &[&str]) -> (Vec<u16>, Vec<i32>, Vec<i32>) {
    let mut buf = Vec::new();
    let mut offs = Vec::with_capacity(items.len());
    let mut lens = Vec::with_capacity(items.len());
    for s in items {
        offs.push(buf.len() as i32);
        let units: Vec<u16> = s.encode_utf16().collect();
        lens.push(units.len() as i32);
        buf.extend_from_slice(&units);
    }
    (buf, offs, lens)
}

fn sample_stamp(exists: bool, identity: u64) -> ProfileMetadataStamp {
    ProfileMetadataStamp {
        last_write_utc_ticks: 638_966_784_000_000_000,
        length: 128,
        creation_utc_ticks: 638_966_748_000_000_000,
        file_identity: identity,
        exists: u8::from(exists),
        _reserved: [0; 7],
    }
}

#[test]
fn repr_c_struct_size_matches_abi() {
    assert_eq!(std::mem::size_of::<ProfileMetadataStamp>(), 40);
}

#[test]
fn metadata_identity_cache_and_edit_snapshot_rules() {
    let valid = sample_stamp(true, 7);
    let no_id = sample_stamp(true, 0);
    let missing = sample_stamp(false, 0);
    let changed = sample_stamp(true, 8);

    unsafe {
        assert_eq!(spanky_user_profile_has_verifiable_identity(&valid), 1);
        assert_eq!(spanky_user_profile_has_verifiable_identity(&missing), 1);
        assert_eq!(spanky_user_profile_has_verifiable_identity(&no_id), 0);
        assert_eq!(
            spanky_user_profile_has_verifiable_identity(std::ptr::null()),
            -1
        );

        // Cache reuse
        assert_eq!(
            spanky_user_profile_can_reuse_cache(1, 0, &valid, &valid, 0),
            1
        );
        assert_eq!(
            spanky_user_profile_can_reuse_cache(1, 0, &no_id, &no_id, 0),
            0
        );
        assert_eq!(
            spanky_user_profile_can_reuse_cache(1, 1, &valid, &valid, 1),
            1
        );
        assert_eq!(
            spanky_user_profile_can_reuse_cache(1, 1, &valid, &valid, 0),
            0
        );
        assert_eq!(
            spanky_user_profile_can_reuse_cache(1, 0, &valid, &changed, 0),
            0
        );
        assert_eq!(
            spanky_user_profile_can_reuse_cache(0, 0, &valid, &valid, 0),
            0
        );

        // Verified edit snapshot
        assert_eq!(
            spanky_user_profile_has_verified_edit_snapshot(0, &valid, &valid, 0),
            1
        );
        assert_eq!(
            spanky_user_profile_has_verified_edit_snapshot(0, &valid, &valid, 1),
            1
        );
        assert_eq!(
            spanky_user_profile_has_verified_edit_snapshot(0, &no_id, &no_id, 0),
            0
        );
        assert_eq!(
            spanky_user_profile_has_verified_edit_snapshot(0, &valid, &changed, 0),
            0
        );
        assert_eq!(
            spanky_user_profile_has_verified_edit_snapshot(0, &missing, &missing, 1),
            0
        );
        assert_eq!(
            spanky_user_profile_has_verified_edit_snapshot(0, &missing, &missing, 0),
            1
        );
        assert_eq!(
            spanky_user_profile_has_verified_edit_snapshot(1, &valid, &valid, 0),
            0
        );
    }
}

#[test]
fn raw_utf8_bounds_and_bom() {
    let mut bom = 99usize;
    let plain = b"{\"KeepFeatures\":[\"updates\"]}";
    let with_bom = [0xEFu8, 0xBB, 0xBF, b'{', b'}'];
    let invalid_utf8 = [0x7Bu8, 0x22, 0xFF, 0x22, 0x7D];
    let at_limit = vec![b' '; MAX_PROFILE_BYTES];
    let over_limit = vec![b' '; MAX_PROFILE_BYTES + 1];

    unsafe {
        assert_eq!(
            spanky_user_profile_validate_raw_utf8(plain.as_ptr(), plain.len(), &mut bom),
            PROFILE_RAW_OK
        );
        assert_eq!(bom, 0);

        assert_eq!(
            spanky_user_profile_validate_raw_utf8(with_bom.as_ptr(), with_bom.len(), &mut bom),
            PROFILE_RAW_OK
        );
        assert_eq!(bom, 3);

        assert_eq!(
            spanky_user_profile_validate_raw_utf8(
                invalid_utf8.as_ptr(),
                invalid_utf8.len(),
                &mut bom
            ),
            PROFILE_RAW_INVALID_UTF8
        );

        assert_eq!(
            spanky_user_profile_validate_raw_utf8(at_limit.as_ptr(), at_limit.len(), &mut bom),
            PROFILE_RAW_OK
        );
        assert_eq!(
            spanky_user_profile_validate_raw_utf8(over_limit.as_ptr(), over_limit.len(), &mut bom),
            PROFILE_RAW_TOO_LARGE
        );
    }

    assert_eq!(
        spanky_user_profile_byte_size_allowed(MAX_PROFILE_BYTES as i64),
        1
    );
    assert_eq!(
        spanky_user_profile_byte_size_allowed((MAX_PROFILE_BYTES + 1) as i64),
        0
    );
    assert_eq!(spanky_user_profile_byte_size_allowed(-1), -1);
}

#[test]
fn key_validation_and_keeps_lookup() {
    let valid_key: Vec<u16> = "keepapp:discord\0".encode_utf16().collect();
    let blank_key: Vec<u16> = "  \t\r\n\0".encode_utf16().collect();
    let unicode_only: Vec<u16> = "\u{00A0}\0".encode_utf16().collect();

    unsafe {
        assert_eq!(
            spanky_user_profile_validate_key_utf16(valid_key.as_ptr()),
            1
        );
        assert_eq!(
            spanky_user_profile_validate_key_utf16(blank_key.as_ptr()),
            0
        );
        assert_eq!(spanky_user_profile_validate_key_utf16(std::ptr::null()), 0);
        assert_eq!(
            spanky_user_profile_validate_key_utf16(unicode_only.as_ptr()),
            -1
        );
    }

    let (buf, offs, lens) = pack_utf16(&["updates", "rdp", "keepapp:discord"]);
    let needle_hit: Vec<u16> = "KEEPAPP:DISCORD".encode_utf16().collect();
    let needle_miss: Vec<u16> = "gpu".encode_utf16().collect();

    unsafe {
        assert_eq!(
            spanky_user_profile_keeps_key(
                0,
                buf.as_ptr(),
                buf.len(),
                offs.as_ptr(),
                lens.as_ptr(),
                offs.len(),
                needle_hit.as_ptr(),
                needle_hit.len()
            ),
            1
        );
        assert_eq!(
            spanky_user_profile_keeps_key(
                0,
                buf.as_ptr(),
                buf.len(),
                offs.as_ptr(),
                lens.as_ptr(),
                offs.len(),
                needle_miss.as_ptr(),
                needle_miss.len()
            ),
            0
        );
        // Untrusted profile never keeps anything
        assert_eq!(
            spanky_user_profile_keeps_key(
                1,
                buf.as_ptr(),
                buf.len(),
                offs.as_ptr(),
                lens.as_ptr(),
                offs.len(),
                needle_hit.as_ptr(),
                needle_hit.len()
            ),
            0
        );
    }
}

#[test]
fn canonicalize_keys_matches_clr_ordinal_ignore_case() {
    // Note: '_' (95) sorts AFTER 'a' -> 'A' (65) under .NET StringComparer.OrdinalIgnoreCase!
    let input = ["store", "UPDATES", "_custom", "updates", "alpha"];
    let (buf, offs, lens) = pack_utf16(&input);
    let mut out = [0i32; 5];

    unsafe {
        let n = spanky_user_profile_canonicalize_keys(
            buf.as_ptr(),
            buf.len(),
            offs.as_ptr(),
            lens.as_ptr(),
            input.len(),
            out.as_mut_ptr(),
            out.len(),
        );
        assert_eq!(n, 4);
        let ordered: Vec<&str> = out[..4].iter().map(|&idx| input[idx as usize]).collect();
        // First occurrence "UPDATES" preserved over later "updates"; "_custom" after "UPDATES".
        assert_eq!(ordered, vec!["alpha", "store", "UPDATES", "_custom"]);
    }

    // Whitespace key rejected with PROFILE_CANON_INVALID_KEY
    let bad = ["updates", "   "];
    let (b_buf, b_offs, b_lens) = pack_utf16(&bad);
    let mut b_out = [0i32; 2];
    unsafe {
        assert_eq!(
            spanky_user_profile_canonicalize_keys(
                b_buf.as_ptr(),
                b_buf.len(),
                b_offs.as_ptr(),
                b_lens.as_ptr(),
                bad.len(),
                b_out.as_mut_ptr(),
                b_out.len(),
            ),
            PROFILE_CANON_INVALID_KEY
        );
    }

    // Non-ASCII triggers CLR fallback
    let uni = ["updates", "čeština"];
    let (u_buf, u_offs, u_lens) = pack_utf16(&uni);
    let mut u_out = [0i32; 2];
    unsafe {
        assert_eq!(
            spanky_user_profile_canonicalize_keys(
                u_buf.as_ptr(),
                u_buf.len(),
                u_offs.as_ptr(),
                u_lens.as_ptr(),
                uni.len(),
                u_out.as_mut_ptr(),
                u_out.len(),
            ),
            PROFILE_CANON_FALLBACK
        );
    }
}

#[test]
fn read_failure_classification() {
    let mut use_defaults = 0u8;
    let mut is_untrusted = 0u8;
    let mut stable_invalid = 0u8;
    unsafe {
        assert_eq!(
            spanky_user_profile_classify_read_failure(
                PROFILE_FAILURE_NOT_FOUND,
                &mut use_defaults,
                &mut is_untrusted,
                &mut stable_invalid
            ),
            1
        );
        assert_eq!((use_defaults, is_untrusted, stable_invalid), (1, 0, 0));

        for stable in [
            PROFILE_FAILURE_JSON,
            PROFILE_FAILURE_INVALID_DATA,
            PROFILE_FAILURE_INVALID_UTF8,
        ] {
            assert_eq!(
                spanky_user_profile_classify_read_failure(
                    stable,
                    &mut use_defaults,
                    &mut is_untrusted,
                    &mut stable_invalid
                ),
                1
            );
            assert_eq!((use_defaults, is_untrusted, stable_invalid), (0, 1, 1));
        }

        assert_eq!(
            spanky_user_profile_classify_read_failure(
                PROFILE_FAILURE_TRANSIENT_IO,
                &mut use_defaults,
                &mut is_untrusted,
                &mut stable_invalid
            ),
            1
        );
        assert_eq!((use_defaults, is_untrusted, stable_invalid), (0, 1, 0));

        assert_eq!(
            spanky_user_profile_classify_read_failure(
                99,
                &mut use_defaults,
                &mut is_untrusted,
                &mut stable_invalid
            ),
            -1
        );
    }
}

#[test]
fn a_key_is_folded_only_when_it_is_ascii_and_not_blank() {
    let data: Vec<u16> = "Feature.Name".encode_utf16().collect();
    assert_eq!(
        canonical_key(&data, 0, data.len() as i32),
        Ok(b"FEATURE.NAME".to_vec())
    );
    // A key of nothing but whitespace is invalid, not deferred.
    let blank: Vec<u16> = "   ".encode_utf16().collect();
    assert_eq!(canonical_key(&blank, 0, 3), Err(PROFILE_CANON_INVALID_KEY));
    assert_eq!(canonical_key(&data, 0, -1), Err(PROFILE_CANON_INVALID_KEY));
    // A non-ASCII key is the CLR's call.
    let non_ascii: Vec<u16> = "Klíč".encode_utf16().collect();
    assert_eq!(
        canonical_key(&non_ascii, 0, non_ascii.len() as i32),
        Err(PROFILE_CANON_FALLBACK)
    );
    // Offsets that leave the buffer defer as well.
    assert_eq!(canonical_key(&data, -1, 3), Err(PROFILE_CANON_FALLBACK));
    assert_eq!(canonical_key(&data, 4, 100), Err(PROFILE_CANON_FALLBACK));
    assert_eq!(
        canonical_key(&data, i32::MAX, i32::MAX),
        Err(PROFILE_CANON_FALLBACK)
    );
}

#[test]
fn the_fold_is_the_uppercase_ascii_byte_of_each_unit() {
    let units: Vec<u16> = "Abz~".encode_utf16().collect();
    assert_eq!(fold_key(&units), b"ABZ~".to_vec());
    assert_eq!(fold_key(&[]), Vec::<u8>::new());
}

#[test]
fn the_export_dedupes_and_sorts_by_the_folded_bytes() {
    let (buf, offs, lens) = pack_utf16(&["beta", "Alpha", "ALPHA"]);
    let mut out = [0i32; 3];
    // SAFETY: every pointer is a live local with the length passed beside it.
    let written = unsafe {
        spanky_user_profile_canonicalize_keys(
            buf.as_ptr(),
            buf.len(),
            offs.as_ptr(),
            lens.as_ptr(),
            3,
            out.as_mut_ptr(),
            3,
        )
    };
    assert_eq!(written, 2);
    // "Alpha" folds to "ALPHA" and sorts before "beta" → "BETA"; the later
    // duplicate is dropped, so the first occurrence keeps its index.
    assert_eq!(&out[..2], &[1, 0]);
}

#[test]
fn the_export_refuses_arguments_it_cannot_read() {
    let mut out = [0i32; 2];
    // SAFETY: the pointers are null or sized; the call refuses them before any
    // read or write.
    unsafe {
        assert_eq!(
            spanky_user_profile_canonicalize_keys(
                std::ptr::null(),
                0,
                std::ptr::null(),
                std::ptr::null(),
                2,
                out.as_mut_ptr(),
                2,
            ),
            PROFILE_CANON_FALLBACK
        );
        // No keys is a valid, empty answer.
        assert_eq!(
            spanky_user_profile_canonicalize_keys(
                std::ptr::null(),
                0,
                std::ptr::null(),
                std::ptr::null(),
                0,
                std::ptr::null_mut(),
                0,
            ),
            0
        );
    }
}

#[test]
fn a_kept_key_matches_across_the_packed_features() {
    let (buf, offs, lens) = pack_utf16(&["alpha", "beta"]);
    let key: Vec<u16> = "BETA".encode_utf16().collect();
    assert_eq!(keeps_key(0, &buf, &offs, &lens, &key), Kept::Yes);
    let missing: Vec<u16> = "gamma".encode_utf16().collect();
    assert_eq!(keeps_key(0, &buf, &offs, &lens, &missing), Kept::No);
    // Untrusted profiles keep nothing; no features keep nothing either.
    assert_eq!(keeps_key(1, &buf, &offs, &lens, &key), Kept::No);
    assert_eq!(keeps_key(0, &buf, &[], &[], &key), Kept::No);
    // A length that no feature has is a miss, not a deferral.
    let longer: Vec<u16> = "alphas".encode_utf16().collect();
    assert_eq!(keeps_key(0, &buf, &offs, &lens, &longer), Kept::No);
}

#[test]
fn a_non_ascii_side_defers_the_answer_to_the_clr() {
    let (buf, offs, lens) = pack_utf16(&["fóo"]);
    let ascii_key: Vec<u16> = "foo".encode_utf16().collect();
    assert_eq!(keeps_key(0, &buf, &offs, &lens, &ascii_key), Kept::Deferred);
    // The exact unit run still answers "kept" without the CLR.
    let non_ascii_key: Vec<u16> = "fóo".encode_utf16().collect();
    assert_eq!(keeps_key(0, &buf, &offs, &lens, &non_ascii_key), Kept::Yes);
    let other: Vec<u16> = "bár".encode_utf16().collect();
    assert_eq!(keeps_key(0, &buf, &offs, &lens, &other), Kept::Deferred);
}

#[test]
fn a_packed_span_that_leaves_the_buffer_is_a_bad_argument() {
    let features = [0x41u16, 0x42, 0x43];
    assert_eq!(feature_span(&features, 1, 2), Some(&features[1..3]));
    assert_eq!(feature_span(&features, 0, 0), Some(&[] as &[u16]));
    assert_eq!(feature_span(&features, 2, 2), None);
    assert_eq!(feature_span(&features, -1, 1), None);
    assert_eq!(feature_span(&features, 0, -1), None);
    assert_eq!(feature_span(&features, i32::MAX, i32::MAX), None);

    // A bad span refuses the whole lookup instead of answering "not kept".
    let (buf, mut offs, lens) = pack_utf16(&["alpha"]);
    let key: Vec<u16> = "alpha".encode_utf16().collect();
    offs[0] = 4;
    assert_eq!(keeps_key(0, &buf, &offs, &lens, &key), Kept::Deferred);
}

#[test]
fn one_candidate_compares_only_same_length_ascii_pairs_here() {
    let candidate: Vec<u16> = "Beta".encode_utf16().collect();
    let key: Vec<u16> = "BETA".encode_utf16().collect();
    assert_eq!(compare_candidate(&candidate, &key, true), Compared::Same);
    let other: Vec<u16> = "Beto".encode_utf16().collect();
    assert_eq!(compare_candidate(&other, &key, true), Compared::Different);
    let non_ascii: Vec<u16> = "Bét".encode_utf16().collect();
    assert_eq!(
        compare_candidate(&non_ascii, &key, true),
        Compared::NeedsClr
    );
    assert_eq!(
        compare_candidate(&candidate, &candidate, false),
        Compared::Same
    );
    assert_eq!(
        compare_candidate(&candidate, &key, false),
        Compared::NeedsClr
    );
}
