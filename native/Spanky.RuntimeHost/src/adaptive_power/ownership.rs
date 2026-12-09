mod journal;
mod mutate;
mod restore;
mod state;

pub(super) use journal::is_setting_suppressed;
pub(super) use mutate::{apply_mode, ensure_base_settings};
pub(super) use restore::restore_all;
pub(super) use state::{active_spanky_scheme, read_ac_setting};

pub(super) const CPU_SUBGROUP: &str = "54533251-82be-4824-96c1-47b60b740d00";
pub(super) const EPP_SETTING: &str = "36687f9e-e3a5-4dbf-b1dc-15eb381c6863";
pub(super) const BOOST_SETTING: &str = "be337238-0d82-4146-a960-4f3749d470c7";
/// Práh, od kterého Windows začínají zvyšovat takt, a délka kroku, v němž se
/// zatížení přepočítává. Spolu s dobou držení taktu tvoří náběhovou rampu.
pub(super) const PERF_INC_THRESHOLD_SETTING: &str = "06cadf0e-64ed-448a-8927-ce7bf90eb35d";
pub(super) const PERF_CHECK_SETTING: &str = "4d2b0152-7d5c-498b-88e2-34345392a2c5";
/// Počet po za sebou jdoucích krocích pod poklesovým prahem, než se takt skutečně
/// sníží. Windows ho udávají v násobcích `PERF_CHECK_SETTING`, ne v milisekundách.
pub(super) const PERF_DEC_TIME_SETTING: &str = "d8edeb9b-95cf-4f95-a73c-b061973693c8";
pub(super) const CORE_PARK_MIN_SETTING: &str = "0cc5b647-c1df-4637-891a-dec35c318583";
pub(super) const MAX_OWNERSHIP_BYTES: u64 = 4 * 1024 * 1024;

#[cfg(test)]
mod tests;
