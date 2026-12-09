//! Fan tray icon, hover card and message window for the fan agent.
//!
//! The module is split by responsibility: the model types the fan agent
//! exchanges, tooltip text, the agent-facing handle, the hidden owner window
//! state, the hover card with its painting and placement, tray icons, the
//! context menu and the raw Win32 bindings they share.

pub use handle::{open_fans, TrayHandle};
pub use model::{FanTrayState, TrayCommand, TrayUpdate};
pub use tooltip::{build_tooltip, clip_shell_tooltip, format_fan_rpms};

mod handle;
mod hover;
mod hover_layout;
mod icons;
mod menu;
mod message_loop;
mod model;
mod paint;
mod tooltip;
mod win32;
mod window;

#[cfg(test)]
mod tests;
