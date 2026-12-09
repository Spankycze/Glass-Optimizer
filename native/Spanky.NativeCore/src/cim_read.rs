//! Read-only CIM (WMI) queries executed through the raw `IWbemServices` COM API.
//!
//! Every entry point is a pure read against a local namespace. Nothing here
//! mutates a class instance, so a failed query degrades to "unknown" instead of
//! a partial write.
mod adapters;
mod apartment;
mod cells;
mod datetime;
mod queries;
mod rows;

pub(crate) use adapters::{
    disabled_binding_rows_tsv, net_adapter_cim_tsv, nic_advanced_properties_tsv,
    nic_link_settings_tsv, nic_media_connect_state, wql_literal,
};
pub(crate) use apartment::{
    connect, wide_null_terminated, ComApartment, QUERY_TIMEOUT_MS, S_FALSE, S_OK, WBEM_S_TIMEDOUT,
};
pub(crate) use cells::{join_cells, read_cells, CELL_SEPARATOR};
pub(crate) use datetime::cim_datetime_to_unix_ms;
pub(crate) use queries::{
    memory_compression_state, namespace_available, optional_feature_states_tsv,
    system_restore_records_tsv, tcp_global_state,
};
pub(crate) use rows::{
    all_rows, clean, coded_bool, column, first_row, read_bool, read_nested, read_str, read_u32,
    NO_ROW, READ_UNAVAILABLE,
};
