use super::*;

#[test]
fn blocked_tally_counts_categories_and_usage_buckets() {
    let mut tally = super::blocked::BlockedTally::default();
    tally.absorb_category(CAT_PROTECTED);
    tally.absorb_category(CAT_UNAVAILABLE);
    tally.absorb_category(CAT_UNAVAILABLE);
    tally.absorb_category(CAT_UNREADABLE);
    tally.absorb_category(CAT_OTHER);
    tally.absorb_category(CAT_NONE);
    assert_eq!(tally.protected, 1);
    assert_eq!(tally.unavailable, 2);
    assert_eq!(tally.unreadable, 1);
    assert_eq!(tally.other, 1);

    let service = units("service");
    let none = units("none");
    let passive_blocked = units("Sledování [Multimédia]");
    let mut passive = tally_ev(&passive_blocked, &none);
    passive.kind = &service;
    passive.feat_samples = 45;
    passive.usage = USAGE_IN_USE;
    tally.absorb(&passive);
    passive.usage = USAGE_CANDIDATE;
    tally.absorb(&passive);
    passive.usage = 0;
    tally.absorb(&passive);
    assert_eq!(tally.observed, 3);
    assert_eq!(tally.recently_used, 1);
    assert_eq!(tally.candidates, 1);

    let blocked_unavailable = units("not installed");
    let blocked_other = units("something else");
    tally.absorb(&tally_ev(&blocked_unavailable, &[]));
    tally.absorb(&tally_ev(&blocked_other, &[]));
    assert_eq!(tally.unavailable, 3);
    assert_eq!(tally.other, 2);
}
#[test]
fn blocked_tally_writes_every_output_slot_in_order() {
    let tally = super::blocked::BlockedTally {
        protected: 1,
        unavailable: 2,
        other: 3,
        observed: 4,
        recently_used: 5,
        candidates: 6,
        unreadable: 7,
    };
    let (mut a, mut b, mut c, mut d, mut e, mut f, mut g) = (0, 0, 0, 0, 0, 0, 0);
    let outputs = [&mut a, &mut b, &mut c, &mut d, &mut e, &mut f, &mut g];
    unsafe { tally.write_to(&outputs.map(|slot| slot as *mut i32)) };
    assert_eq!((a, b, c, d, e, f, g), (1, 2, 3, 4, 5, 6, 7));
}
