use std::io::ErrorKind;
use std::net::{IpAddr, Ipv4Addr, Ipv6Addr, SocketAddr, UdpSocket};
use std::time::{Duration, Instant};

const MAX_UDP_PAYLOAD: usize = 65_507;

pub enum Outcome {
    Received { len: usize, elapsed_us: u64 },
    Failed { elapsed_us: u64 },
}

pub fn query(
    address: &str,
    port: u16,
    request: &[u8],
    timeout_ms: u32,
    response: &mut [u8],
) -> Option<Outcome> {
    if port == 0 || !(1..=5000).contains(&timeout_ms) || response.len() < MAX_UDP_PAYLOAD {
        return None;
    }
    if !(12..=512).contains(&request.len()) {
        return None;
    }
    let ip = address.parse::<IpAddr>().ok()?;
    let started = Instant::now();
    let socket = match ip {
        IpAddr::V4(_) => UdpSocket::bind((Ipv4Addr::UNSPECIFIED, 0)),
        IpAddr::V6(_) => UdpSocket::bind((Ipv6Addr::UNSPECIFIED, 0)),
    };
    let Ok(socket) = socket else {
        return Some(Outcome::Failed {
            elapsed_us: started.elapsed().as_micros() as u64,
        });
    };
    if socket.connect(SocketAddr::new(ip, port)).is_err()
        || socket
            .set_read_timeout(Some(Duration::from_millis(timeout_ms as u64)))
            .is_err()
        || socket
            .send(request)
            .ok()
            .filter(|sent| *sent == request.len())
            .is_none()
    {
        return Some(Outcome::Failed {
            elapsed_us: started.elapsed().as_micros() as u64,
        });
    }
    match socket.recv(response) {
        Ok(len) => Some(Outcome::Received {
            len,
            elapsed_us: started.elapsed().as_micros() as u64,
        }),
        Err(error) if matches!(error.kind(), ErrorKind::WouldBlock | ErrorKind::TimedOut) => {
            Some(Outcome::Failed {
                elapsed_us: timeout_ms as u64 * 1000,
            })
        }
        Err(_) => Some(Outcome::Failed {
            elapsed_us: started.elapsed().as_micros() as u64,
        }),
    }
}
