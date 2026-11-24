use std::mem::size_of;
use std::panic::catch_unwind;

pub const TOP_COUNT: usize = 30;

#[repr(C)]
pub struct ActivityProcessRankCandidate {
    pub mb: i64,
    pub id: i32,
}

const _: () = assert!(size_of::<ActivityProcessRankCandidate>() == 16);

#[derive(Clone, Copy, Default)]
struct Ranked {
    mb: i64,
    index: usize,
}

fn is_worse(left: Ranked, right: Ranked) -> bool {
    left.mb < right.mb || (left.mb == right.mb && left.index > right.index)
}

fn rank_into(candidates: &[ActivityProcessRankCandidate], output: &mut [i32]) -> Option<usize> {
    let mut top = [Ranked::default(); TOP_COUNT];
    let mut count = 0usize;
    let mut smallest = 0usize;

    for (index, candidate) in candidates.iter().enumerate() {
        if candidate.id == 0 {
            continue;
        }
        let item = Ranked {
            mb: candidate.mb,
            index,
        };
        if count < TOP_COUNT {
            top[count] = item;
            count += 1;
            if is_worse(top[count - 1], top[smallest]) {
                smallest = count - 1;
            }
        } else if item.mb > top[smallest].mb {
            top[smallest] = item;
            smallest = 0;
            for k in 1..count {
                if is_worse(top[k], top[smallest]) {
                    smallest = k;
                }
            }
        }
    }

    let selected = &mut top[..count];
    selected.sort_by(|left, right| {
        right
            .mb
            .cmp(&left.mb)
            .then_with(|| left.index.cmp(&right.index))
    });
    if output.len() < count {
        return None;
    }
    for (slot, item) in output.iter_mut().zip(selected.iter()) {
        *slot = i32::try_from(item.index).ok()?;
    }
    Some(count)
}

/// Returns the number of selected input indices, or -1 for invalid buffers.
///
/// # Safety
/// `candidates` must be aligned and readable for `candidate_length` entries.
/// `ranked_indices` must be aligned and writable for `ranked_capacity` entries.
/// The two buffers must not overlap.
#[no_mangle]
pub unsafe extern "C" fn spanky_rank_activity_processes(
    candidates: *const ActivityProcessRankCandidate,
    candidate_length: usize,
    ranked_indices: *mut i32,
    ranked_capacity: usize,
) -> i32 {
    catch_unwind(|| {
        if candidate_length == 0 {
            return 0;
        }
        if candidates.is_null()
            || ranked_indices.is_null()
            || ranked_capacity == 0
            || !(candidates as usize)
                .is_multiple_of(std::mem::align_of::<ActivityProcessRankCandidate>())
            || !(ranked_indices as usize).is_multiple_of(std::mem::align_of::<i32>())
            || candidate_length > i32::MAX as usize
            || candidate_length > isize::MAX as usize / size_of::<ActivityProcessRankCandidate>()
            || ranked_capacity > isize::MAX as usize / size_of::<i32>()
        {
            return -1;
        }

        // SAFETY: the caller guarantees aligned, live buffers for the checked lengths.
        let candidates = unsafe { std::slice::from_raw_parts(candidates, candidate_length) };
        // SAFETY: the caller guarantees an aligned, writable output buffer.
        let output = unsafe { std::slice::from_raw_parts_mut(ranked_indices, ranked_capacity) };
        match rank_into(candidates, output) {
            Some(count) => count as i32,
            None => -1,
        }
    })
    .unwrap_or(-1)
}
