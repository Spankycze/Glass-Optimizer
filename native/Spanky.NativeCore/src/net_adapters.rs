//! Native network-adapter FFI: TCP global state, firewall profiles, DNS
//! upstream parsing and cache flush, adapter and NIC CIM snapshots, MTU, and
//! the ICMP and DNS probes the managed network services call.
//!
//! Split along its seams: TCP global state in `tcp`, firewall profiles in
//! `firewall_state`, DNS document parsing and the cache flush in `dns`,
//! adapter and NIC CIM snapshots in `adapters`, MTU discovery and application
//! in `mtu`, and the live probes in `probes`. Every export and its ABI stays
//! unchanged.

mod adapters;
mod dns;
mod firewall_state;
mod mtu;
mod probes;
mod tcp;
