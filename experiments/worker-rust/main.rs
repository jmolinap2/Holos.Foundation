use std::io::{self, Read, Write};
use std::sync::mpsc;
use std::thread;
use std::time::{Duration, Instant};
mod gate;
use gate::ScanGate;

// Prototipo aislado. El consumidor confirma cada pasada con "done".
fn main() -> io::Result<()> {
    let seconds = std::env::args().nth(1).unwrap_or_else(|| "60".into())
        .parse::<u64>().ok().filter(|v| *v > 0).expect("interval must be positive");
    let (tx, rx) = mpsc::sync_channel(64);
    thread::spawn(move || {
        let mut input = io::stdin().lock();
        let mut line = Vec::with_capacity(16);
        let mut byte = [0u8; 1];
        let mut invalid = false;
        while let Ok(1) = input.read(&mut byte) {
            if byte[0] == b'\n' {
                let event = if invalid { "invalid".into() }
                    else { String::from_utf8_lossy(&line).trim_end_matches('\r').to_owned() };
                if tx.send(event).is_err() { break; }
                line.clear();
                invalid = false;
            } else if line.len() < 16 {
                line.push(byte[0]);
            } else {
                invalid = true;
            }
        }
    });
    let gate = ScanGate::default();
    let interval = Duration::from_secs(seconds);
    let mut next_tick = Instant::now() + interval;
    let mut out = io::stdout().lock();
    loop {
        if Instant::now() >= next_tick {
            next_tick = Instant::now() + interval;
            if gate.request() { writeln!(out, "scan")?; out.flush()?; }
        }
        let event = match rx.recv_timeout(next_tick.saturating_duration_since(Instant::now())) {
            Ok(event) => event,
            Err(mpsc::RecvTimeoutError::Timeout) => {
                next_tick = Instant::now() + interval;
                "wake".into()
            },
            Err(mpsc::RecvTimeoutError::Disconnected) => break,
        };
        match event.as_str() {
            "wake" => {
                if gate.request() { writeln!(out, "scan")?; out.flush()?; }
            },
            "done" => {
                if gate.complete() { writeln!(out, "scan")?; out.flush()?; }
            },
            "quit" => break,
            _ => { writeln!(out, "error")?; out.flush()?; }
        }
    }
    Ok(())
}
