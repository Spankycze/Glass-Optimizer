use super::*;

#[test]
fn measured_oldest_clamps_before_the_first_week() {
    assert_eq!(measured_oldest(0), 0);
    assert_eq!(measured_oldest(7 * 24 * 3600 * TPS - 1), 0);
    assert_eq!(measured_oldest(7 * 24 * 3600 * TPS), 0);
    assert_eq!(measured_oldest(7 * 24 * 3600 * TPS + 500), 500);
}
#[test]
fn measured_counts_split_managed_kinds_and_blocked_items() {
    let service = units("service");
    let task = units("task");
    let driver = units("driver");
    let none = units("none");
    let mut counts = super::measured::MeasuredCounts::default();
    let mut managed_service = tally_ev(&[], &none);
    managed_service.kind = &service;
    managed_service.managed = true;
    managed_service.sleeping = true;
    measured_counts_absorb(&mut counts, &managed_service, true, false);
    let mut managed_task = tally_ev(&[], &none);
    managed_task.kind = &task;
    managed_task.managed = true;
    measured_counts_absorb(&mut counts, &managed_task, false, true);
    let mut managed_driver = tally_ev(&[], &none);
    managed_driver.kind = &driver;
    managed_driver.managed = true;
    measured_counts_absorb(&mut counts, &managed_driver, false, false);
    let blocked = units("AI learned protection");
    measured_counts_absorb(&mut counts, &tally_ev(&blocked, &[]), false, false);
    assert_eq!(counts.managed, 3);
    assert_eq!(counts.sleeping, 1);
    assert_eq!(counts.managed_services, 1);
    assert_eq!(counts.managed_tasks, 1);
    assert_eq!(counts.managed_drivers, 1);
    assert_eq!(counts.blocked, 1);
}
#[test]
fn measured_item_tally_tracks_active_recent_and_latest_proof() {
    let service = units("service");
    let id = units("svc-1");
    let now = 639_000_000_000_000_000;
    let oldest = measured_oldest(now);
    let item = |proof_ticks: i64, sleeping: bool, percent: f64| {
        let mut ev = tally_ev(&[], &[]);
        ev.kind = &service;
        ev.id = &id;
        ev.managed = true;
        ev.sleeping = sleeping;
        ev.perf_verified = true;
        ev.benefit_abs = 1.0;
        ev.benefit_percent = percent;
        ev.proof = Some((proof_ticks, KIND_UTC));
        ev.ram = Some(12.34);
        ev
    };
    let mut tally = super::measured::MeasuredTally::default();
    measured_item_absorb(
        &mut tally,
        &item(now - 100, true, 25.0),
        true,
        false,
        now,
        oldest,
    );
    assert_eq!(tally.active, 1);
    assert_eq!(tally.recent, 1);
    assert_eq!(tally.latest.kind, Some("service"));
    assert_eq!(tally.latest.id, Some(&id[..]));
    assert_eq!(tally.latest.ram, None);

    measured_item_absorb(
        &mut tally,
        &item(now - 500, false, 25.0),
        true,
        false,
        now,
        oldest,
    );
    assert_eq!(tally.recent, 2);
    assert_eq!(tally.active, 1);
    assert_eq!(tally.latest.proof, Some((now - 100, KIND_UTC)));

    measured_item_absorb(
        &mut tally,
        &item(oldest - 1, true, 25.0),
        true,
        false,
        now,
        oldest,
    );
    assert_eq!(tally.recent, 2);
    assert_eq!(tally.active, 2);

    measured_item_absorb(
        &mut tally,
        &item(now - 100, true, -1.0),
        true,
        false,
        now,
        oldest,
    );
    assert_eq!(tally.recent, 2);

    let blank = units("   ");
    let mut blank_id = item(now - 100, true, 25.0);
    blank_id.id = &blank;
    measured_item_absorb(&mut tally, &blank_id, true, false, now, oldest);
    assert_eq!(tally.recent, 2);

    measured_item_absorb(
        &mut tally,
        &item(now - 100, true, 25.0),
        false,
        false,
        now,
        oldest,
    );
    assert_eq!(tally.recent, 2);
}
#[test]
fn measured_target_reuses_previous_text_and_respects_capacity() {
    let mut reuse = 0u8;
    let mut written = 0u32;
    let mut buffer = [0u16; 32];
    let mut out = super::measured::MeasuredOutputs {
        active: std::ptr::null_mut(),
        recent: std::ptr::null_mut(),
        pp: std::ptr::null_mut(),
        percent: std::ptr::null_mut(),
        target_reuse: &mut reuse,
        target: buffer.as_mut_ptr(),
        target_cap: buffer.len() as u32,
        target_len: &mut written,
        date_present: std::ptr::null_mut(),
        date_ticks: std::ptr::null_mut(),
        date_kind: std::ptr::null_mut(),
        ram_present: std::ptr::null_mut(),
        ram: std::ptr::null_mut(),
        managed: std::ptr::null_mut(),
        sleeping: std::ptr::null_mut(),
        blocked: std::ptr::null_mut(),
        managed_services: std::ptr::null_mut(),
        managed_tasks: std::ptr::null_mut(),
        managed_drivers: std::ptr::null_mut(),
    };
    let id = units("svc-1");
    let mut previous: Vec<u16> = units("service svc-1");
    unsafe {
        assert_eq!(
            super::measured::measured_write_target(&out, &previous, Some("service"), Some(&id)),
            0
        );
    }
    assert_eq!(reuse, 1);
    assert_eq!(written, 0);
    previous.clear();
    unsafe {
        assert_eq!(
            super::measured::measured_write_target(&out, &previous, Some("service"), Some(&id)),
            0
        );
    }
    assert_eq!(reuse, 0);
    assert_eq!(written, 13);
    assert_eq!(
        String::from_utf16_lossy(&buffer[..written as usize]),
        "service svc-1"
    );
    out.target_cap = 3;
    unsafe {
        assert_eq!(
            super::measured::measured_write_target(&out, &previous, Some("service"), Some(&id)),
            -1
        );
        assert_eq!(
            super::measured::measured_write_target(&out, &previous, None, None),
            0
        );
    }
    assert_eq!(written, 0);
}
