//! Read-only CIM (WMI) queries executed through the raw `IWbemServices` COM API.
//!
//! Every entry point is a pure read against a local namespace. Nothing here
//! mutates a class instance, so a failed query degrades to "unknown" instead of
//! a partial write.
//!
//! Split along its seams: the COM apartment and namespace connection, query
//! execution with the typed property readers, cell encoding for the TSV ABI,
//! CIM datetimes, the system row producers and the network-adapter readers.
//! Every export and the TSV shape it returns are unchanged.

mod adapters;
mod apartment;
mod cells;
mod datetime;
mod queries;
mod rows;

pub(crate) use adapters::{
    disabled_binding_rows_tsv, net_adapter_cim_tsv, nic_advanced_properties_tsv,
    nic_link_settings_tsv, nic_media_connect_state,
};
pub(crate) use apartment::{connect, ComApartment};
pub(crate) use queries::READ_UNAVAILABLE;
pub(crate) use rows::{
    memory_compression_state, namespace_available, optional_feature_states_tsv,
    system_restore_records_tsv, tcp_global_state,
};

#[cfg(test)]
mod tests;
