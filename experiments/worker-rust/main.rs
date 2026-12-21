use std::io::{self, BufRead, Write};
use std::sync::mpsc;
use std::thread;
use std::time::{Duration, Instant};

// Prototipo aislado. El consumidor confirma cada pasada con "done".
fn main() -> io::Result<()> {
    let seconds = std::env::args().nth(1).unwrap_or_else(|| "60".into())
        .parse::<u64>().ok().filter(|v| *v > 0).expect("interval must be positive");
    let (tx, rx) = mpsc::channel();
    thread::spawn(move || {
        for line in io::stdin().lock().lines() {
            if let Ok(line) = line {
                if tx.send(line).is_err() { break; }
            } else { break; }
        }
    });
    let mut running = false;
    let mut pending = false;
    let interval = Duration::from_secs(seconds);
    let mut next_tick = Instant::now() + interval;
    let mut out = io::stdout().lock();
    loop {
        let event = match rx.recv_timeout(next_tick.saturating_duration_since(Instant::now())) {
            Ok(event) => event,
            Err(mpsc::RecvTimeoutError::Timeout) => {
                next_tick = Instant::now() + interval;
                "wake".into()
            },
            Err(mpsc::RecvTimeoutError::Disconnected) => break,
        };
        match event.as_str() {
            "wake" if running => pending = true,
            "wake" => { running = true; writeln!(out, "scan")?; out.flush()?; }
            "done" if running && pending => {
                pending = false; writeln!(out, "scan")?; out.flush()?;
            }
            "done" if running => running = false,
            "quit" => break,
            _ => { writeln!(out, "error")?; out.flush()?; }
        }
    }
    Ok(())
}
