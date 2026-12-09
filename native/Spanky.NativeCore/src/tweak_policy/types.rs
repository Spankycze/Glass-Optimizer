//! `#[repr(C)]` inputs and outputs shared with the managed side.

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct TweakPolicyInput {
    pub execution_state: i32,
    pub risk: i32,
    pub view_mode: i32,
    pub is_loaded: u8,
    pub recommended: u8,
    pub lazy_detect: u8,
    pub needs_revalidation: u8,
    pub has_last_error: u8,
    pub _reserved: [u8; 3],
}

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct TweakPolicyEval {
    pub verdict_code: i32,
    pub can_edit: u8,
    pub supported: u8,
    pub pending_lazy_check: u8,
    pub revalidate: u8,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct TweakVersionMatrixResult {
    pub supported: u8,
    pub tested: u8,
    pub status_code: u8,
    pub _reserved: u8,
    pub tested_through_build: i32,
}
