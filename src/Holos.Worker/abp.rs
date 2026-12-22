//! ABP-compatible retry calculation. This does not claim or execute jobs.
use std::time::{Duration, SystemTime};

#[derive(Clone, Copy, Debug)]
pub struct RetryPolicy {
    pub first_wait: Duration,
    pub wait_factor: f64,
    pub timeout: Duration,
}

impl Default for RetryPolicy {
    fn default() -> Self {
        Self { first_wait: Duration::from_secs(60), wait_factor: 2.0, timeout: Duration::from_secs(172_800) }
    }
}

impl RetryPolicy {
    /// Returns the next retry time, or None if it exceeds the allowed lifetime.
    /// ABP increments try_count before executing the job.
    pub fn next_retry(&self, creation: SystemTime, last_try: SystemTime, try_count: u32) -> Option<SystemTime> {
        if try_count == 0 || try_count > i32::MAX as u32
            || !self.wait_factor.is_finite() || self.wait_factor <= 0.0 { return None; }
        let seconds = self.first_wait.as_secs_f64() * self.wait_factor.powi((try_count - 1) as i32);
        let wait = Duration::try_from_secs_f64(seconds).ok()?;
        let next = last_try.checked_add(wait)?;
        if next.duration_since(creation).unwrap_or_default() > self.timeout { None } else { Some(next) }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn matches_default_backoff_and_two_day_boundary() {
        let p = RetryPolicy::default();
        let start = SystemTime::UNIX_EPOCH + Duration::from_secs(1_000_000);
        assert_eq!(p.next_retry(start, start, 1), Some(start + Duration::from_secs(60)));
        assert_eq!(p.next_retry(start, start, 2), Some(start + Duration::from_secs(120)));
        assert_eq!(p.next_retry(start, start + Duration::from_secs(172_740), 1),
            Some(start + Duration::from_secs(172_800)));
        assert_eq!(p.next_retry(start, start + Duration::from_secs(172_741), 1), None);
        assert_eq!(p.next_retry(start, start, 0), None);
        assert_eq!(p.next_retry(start, start, u32::MAX), None);
        let custom = RetryPolicy { wait_factor: 1.5, ..p };
        assert_eq!(custom.next_retry(start, start, 2), Some(start + Duration::from_secs(90)));
    }
}
