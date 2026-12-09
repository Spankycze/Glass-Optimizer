//! Pure PowerShell 7 lexical tokenization, structural syntax pre-validation,
//! `pwsh` parser output classification, and `PATH` candidate normalization for
//! `PowerShellSyntaxService`.

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::{bounded_utf16_or_empty, SEPARATOR};

const MAX_SCRIPT_BYTES: usize = 4 * 1024 * 1024;
const MAX_OUTPUT_BYTES: usize = 2 * 1024 * 1024;
const MAX_PATH_ENV_UNITS: usize = 65_536;
const MAX_FILENAME_UNITS: usize = 512;
const MAX_DELIMITER_DEPTH: usize = 1_024;
pub(crate) const PS_SYNTAX_OK: i32 = 0;
pub(crate) const PS_SYNTAX_ERR_UNTERMINATED_STRING: i32 = 1;
pub(crate) const PS_SYNTAX_ERR_UNTERMINATED_HERE_STRING: i32 = 2;
pub(crate) const PS_SYNTAX_ERR_UNTERMINATED_BLOCK_COMMENT: i32 = 3;
pub(crate) const PS_SYNTAX_ERR_UNMATCHED_CLOSER: i32 = 4;
pub(crate) const PS_SYNTAX_ERR_UNCLOSED_DELIMITER: i32 = 5;
pub(crate) const PS_SYNTAX_ERR_UNTERMINATED_VARIABLE: i32 = 6;
pub(crate) const PS_SYNTAX_ERR_INVALID_UTF8: i32 = 7;
pub(crate) const PS_SYNTAX_ERR_OVERSIZED: i32 = 8;
pub(crate) const PS_PWSH_PARSE_OK: i32 = 0;
pub(crate) const PS_PWSH_PARSE_PROCESS_FAILED: i32 = 1;
pub(crate) const PS_PWSH_PARSE_SYNTAX_INVALID: i32 = 2;
const PWSH_PARSE_OK_MARKER: &str = "SPANKY_PARSE_OK";

mod buffer;
mod delimiters;
mod paths;
mod pwsh_parse;
mod syntax;

#[cfg(test)]
mod tests {
    use super::delimiters::is_quote_boundary;
    use super::paths::spanky_ps_extract_path_candidates_utf8;
    use super::pwsh_parse::spanky_ps_classify_pwsh_parse_output_utf8;
    use super::syntax::spanky_ps_validate_syntax_utf8;
    use super::*;

    fn utf16z(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    fn run_validate(script: &str) -> (i32, u32, u32, String) {
        let bytes = script.as_bytes();
        let mut buf = vec![0u8; 256];
        let mut status = -1;
        let mut line = 0;
        let mut tokens = 0;
        let written = unsafe {
            spanky_ps_validate_syntax_utf8(
                bytes.as_ptr(),
                bytes.len(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut status,
                &mut line,
                &mut tokens,
            )
        };
        assert!(written >= 0, "unexpected FFI return {written}");
        let msg = String::from_utf8_lossy(&buf[..written as usize]).into_owned();
        (status, line, tokens, msg)
    }

    #[test]
    fn valid_powershell_constructs_pass_lexical_validation() {
        let script = "\u{feff}<# block comment\nwith (unmatched [stuff \"inside\"\n#>\n\
            # line comment with 'unclosed quote\n\
            $name = \"Hello $(Get-Date -Format 'yyyy-MM-dd') `\"world`\"\"\n\
            $single = 'it''s fine [not a bracket]'\n\
            $braced = ${env:ProgramFiles(x86)}\n\
            $url = https://example.com/#anchor\n\
            Write-Host don't panic\n\
            $here = @'\n\
            unclosed \"quotes\" and {braces}\n\
            '@\n\
            $here2 = @\"\n\
            hello $(1 + 2)\n\
            \"@\n\
            if ($true) { $arr = @(1, 2, 3); $h = @{ a = [int[]]@(1) } }\n";

        let (status, line, tokens, msg) = run_validate(script);
        assert_eq!(status, PS_SYNTAX_OK, "unexpected error: {msg}");
        assert_eq!(line, 0);
        assert!(tokens > 20);
    }

    #[test]
    fn detects_unterminated_strings_comments_and_here_strings() {
        let (status, line, _, _) = run_validate("$x = 'hello\nworld");
        assert_eq!(status, PS_SYNTAX_ERR_UNTERMINATED_STRING);
        assert_eq!(line, 1);

        let (status, line, _, _) = run_validate("$x = \"hello\nworld");
        assert_eq!(status, PS_SYNTAX_ERR_UNTERMINATED_STRING);
        assert_eq!(line, 1);

        let (status, line, _, _) = run_validate("<# comment\nstill open");
        assert_eq!(status, PS_SYNTAX_ERR_UNTERMINATED_BLOCK_COMMENT);
        assert_eq!(line, 1);

        let (status, line, _, _) = run_validate("$x = @'\nline1\n  '@\n");
        assert_eq!(status, PS_SYNTAX_ERR_UNTERMINATED_HERE_STRING);
        assert_eq!(line, 1);

        let (status, line, _, _) = run_validate("$x = ${unterminated");
        assert_eq!(status, PS_SYNTAX_ERR_UNTERMINATED_VARIABLE);
        assert_eq!(line, 1);
    }

    #[test]
    fn detects_mismatched_and_unclosed_delimiters() {
        let (status, line, _, _) = run_validate("if ($true) {\n  $x = (1 + 2]\n}");
        assert_eq!(status, PS_SYNTAX_ERR_UNMATCHED_CLOSER);
        assert_eq!(line, 2);

        let (status, line, _, _) = run_validate("function Foo {\n  Write-Host 'hi'\n");
        assert_eq!(status, PS_SYNTAX_ERR_UNCLOSED_DELIMITER);
        assert_eq!(line, 1);

        let (status, line, _, _) = run_validate("Write-Host 'ok')\n");
        assert_eq!(status, PS_SYNTAX_ERR_UNMATCHED_CLOSER);
        assert_eq!(line, 1);

        // Nested subexpression inside double-quoted string with mismatched bracket.
        let (status, line, _, _) = run_validate("$s = \"val=$(1 + [2)\"");
        assert_eq!(status, PS_SYNTAX_ERR_UNMATCHED_CLOSER);
        assert_eq!(line, 1);
    }

    #[test]
    fn classifies_pwsh_parse_output_and_extracts_path_candidates() {
        let mut buf = vec![0u8; 256];
        let mut status = -1;

        let ok_out = b"  SPANKY_PARSE_OK\r\n";
        let written = unsafe {
            spanky_ps_classify_pwsh_parse_output_utf8(
                1,
                ok_out.as_ptr(),
                ok_out.len(),
                std::ptr::null(),
                0,
                buf.as_mut_ptr(),
                buf.len(),
                &mut status,
            )
        };
        assert_eq!(written, 0);
        assert_eq!(status, PS_PWSH_PARSE_OK);

        let err_out = b"Missing closing '}' in statement block.\n";
        let written = unsafe {
            spanky_ps_classify_pwsh_parse_output_utf8(
                1,
                err_out.as_ptr(),
                err_out.len(),
                std::ptr::null(),
                0,
                buf.as_mut_ptr(),
                buf.len(),
                &mut status,
            )
        };
        assert!(written > 0);
        assert_eq!(status, PS_PWSH_PARSE_SYNTAX_INVALID);
        let msg = String::from_utf8_lossy(&buf[..written as usize]);
        assert_eq!(
            msg,
            "PowerShell script syntax invalid: Missing closing '}' in statement block."
        );

        let stderr = b"pwsh crashed\n";
        let written = unsafe {
            spanky_ps_classify_pwsh_parse_output_utf8(
                0,
                std::ptr::null(),
                0,
                stderr.as_ptr(),
                stderr.len(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut status,
            )
        };
        assert!(written > 0);
        assert_eq!(status, PS_PWSH_PARSE_PROCESS_FAILED);
        let msg = String::from_utf8_lossy(&buf[..written as usize]);
        assert_eq!(msg, "PowerShell 7 parser failed: pwsh crashed");

        let path_env =
            utf16z("  \"C:\\Program Files\\PowerShell\\7\" ; ; C:\\Bad|Dir ; C:\\Tools\\  ");
        let file_name = utf16z("pwsh.exe");
        let written = unsafe {
            spanky_ps_extract_path_candidates_utf8(
                path_env.as_ptr(),
                file_name.as_ptr(),
                buf.as_mut_ptr(),
                buf.len(),
            )
        };
        assert!(written > 0);
        let joined = String::from_utf8_lossy(&buf[..written as usize]);
        assert_eq!(
            joined,
            "C:\\Program Files\\PowerShell\\7\\pwsh.exe\nC:\\Tools\\pwsh.exe"
        );
    }

    #[test]
    fn quote_boundaries_open_strings_only_after_an_operator_or_space() {
        assert!(is_quote_boundary(None));
        for byte in QUOTE_BOUNDARY_SAMPLES {
            assert!(is_quote_boundary(Some(byte)), "{byte}");
        }
        for byte in [
            b'a', b'0', b'_', b'.', b'"', 0x27, b')', b'}', b']', 0x5c, b'$',
        ] {
            assert!(!is_quote_boundary(Some(byte)), "{byte}");
        }
    }

    const QUOTE_BOUNDARY_SAMPLES: [u8; 23] = [
        0x20, 0x09, 0x0d, 0x0a, b'(', b'{', b'[', b',', b';', b'=', b'|', b'&', b':', b'+', b'-',
        b'*', b'/', b'%', b'!', b'?', b'@', b'>', b'<',
    ];
}
