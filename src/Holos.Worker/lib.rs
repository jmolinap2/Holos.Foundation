use std::sync::atomic::{AtomicU32, Ordering::AcqRel};

pub mod runtime;
pub mod abp;
#[cfg(feature = "postgres")]
pub mod postgres;
#[cfg(feature = "postgres")]
pub mod managed;

/// One owner executes scans. Wakes while running request one additional scan.
#[derive(Default)]
#[repr(transparent)]
pub struct ScanGate {
    // 0 idle, 1 active, 2 active with a pending pass.
    state: AtomicU32,
}

impl ScanGate {
    pub fn request(&self) -> bool {
        self.state.fetch_update(AcqRel, std::sync::atomic::Ordering::Acquire,
            |s| Some(if s == 0 { 1 } else { 2 })) == Ok(0)
    }

    /// Called by the owner even after a failed scan. Returns true for another pass.
    pub fn complete(&self) -> bool {
        self.state.fetch_update(AcqRel, std::sync::atomic::Ordering::Acquire,
            |s| Some(s.saturating_sub(1))) == Ok(2)
    }
}

/// # Safety
/// Caller pins an aligned, initially zero u32 for this call. All concurrent
/// accesses must use this ABI. Only the current owner may complete a pass.
#[no_mangle]
pub unsafe extern "C" fn holos_scan_v1(state: *const ScanGate, complete: u32) -> u32 {
    let gate = unsafe { &*state };
    u32::from(if complete == 0 { gate.request() } else { gate.complete() })
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::{Arc, Barrier};
    use std::thread;

    #[test]
    fn burst_has_one_owner_and_one_additional_pass() {
        let gate = Arc::new(ScanGate::default());
        assert!(gate.request());
        let threads: Vec<_> = (0..16).map(|_| {
            let gate = gate.clone();
            thread::spawn(move || {
                for _ in 0..1000 { assert!(!gate.request()); }
            })
        }).collect();
        for t in threads { t.join().unwrap(); }
        assert!(gate.complete());
        assert!(!gate.complete());
        assert!(gate.request());
    }

    #[test]
    fn wake_racing_with_release_is_never_lost() {
        for _ in 0..1000 {
            let gate = Arc::new(ScanGate::default());
            assert!(gate.request());
            let barrier = Arc::new(Barrier::new(2));
            let other = gate.clone();
            let signal = barrier.clone();
            let producer = thread::spawn(move || {
                signal.wait();
                other.request()
            });
            barrier.wait();
            let continuation = gate.complete();
            let new_owner = producer.join().unwrap();
            assert_ne!(continuation, new_owner);
            assert!(!gate.complete());
            assert!(gate.request());
        }
    }

    #[test]
    fn completing_without_owner_is_harmless() {
        let gate = ScanGate::default();
        assert!(!gate.complete());
        assert!(gate.request());
        assert!(!gate.complete());
        assert!(!gate.complete());
        assert!(gate.request());
    }
}
