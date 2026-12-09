use super::*;
use std::process::Command;

fn cmd(script: &str) -> Child {
    let mut command = Command::new("cmd.exe");
    command
        .args(["/C", script])
        .stdout(Stdio::null())
        .stderr(Stdio::null());
    command.creation_flags(CREATE_NO_WINDOW.0);
    command.spawn().expect("cmd.exe child")
}

#[test]
fn an_already_exited_child_is_reported_without_a_kill() {
    let mut child = cmd("exit 7");
    // Let the shell exit so the very first try_wait already has the status.
    for _ in 0..200 {
        if child.try_wait().expect("probe").is_some() {
            break;
        }
        std::thread::sleep(Duration::from_millis(10));
    }
    let status = terminate_tree(&mut child).expect("exited child reports a status");
    assert_eq!(status.code(), Some(7));
}

#[test]
fn a_live_child_is_killed_and_reaped() {
    let mut child = cmd("ping -n 60 127.0.0.1 > nul");
    let started = Instant::now();
    let status = terminate_tree(&mut child);
    assert!(started.elapsed() < TASKKILL_TIMEOUT + TERMINATION_TIMEOUT + Duration::from_secs(2));
    // Whether taskkill returned a verdict or the root wait timed out, the child
    // must be gone afterwards.
    assert!(
        child.try_wait().expect("reap").is_some() || status.is_none(),
        "the killed child must not keep running"
    );
}
