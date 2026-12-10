use super::part1::*;
use super::*;

fn check(script: &str) -> (i32, u32, u32) {
    let result = validate_ps_syntax(script);
    (result.status, result.line, result.token_count)
}

#[test]
fn plain_script_is_accepted() {
    let (status, line, tokens) = check("Write-Host 'hello'\nGet-Date");
    assert_eq!(status, PS_SYNTAX_OK);
    assert_eq!(line, 0);
    assert_eq!(tokens, 3);
}

#[test]
fn a_byte_order_mark_is_ignored() {
    assert_eq!(check("\u{feff}Get-Date").0, PS_SYNTAX_OK);
}

#[test]
fn unterminated_strings_report_their_opening_line() {
    assert_eq!(check("a\r\n'b"), (PS_SYNTAX_ERR_UNTERMINATED_STRING, 2, 2));
    assert_eq!(check("\"a\r\nb"), (PS_SYNTAX_ERR_UNTERMINATED_STRING, 1, 1));
}

#[test]
fn doubled_single_quotes_are_escapes() {
    assert_eq!(check("'it''s fine'").0, PS_SYNTAX_OK);
}

#[test]
fn a_backtick_swallows_the_line_break() {
    assert_eq!(check("\"a`\r\nb\"").0, PS_SYNTAX_OK);
    // The escaped newline still counts, so the opening line stays 1.
    assert_eq!(check("\"a`\r\nb").0, PS_SYNTAX_ERR_UNTERMINATED_STRING);
}

#[test]
fn braced_variables_must_close() {
    assert_eq!(check("${env:ProgramFiles(x86)}").0, PS_SYNTAX_OK);
    assert_eq!(check("${open"), (PS_SYNTAX_ERR_UNTERMINATED_VARIABLE, 1, 1));
}

#[test]
fn block_comments_must_close() {
    assert_eq!(check("<# a #> 'x'").0, PS_SYNTAX_OK);
    assert_eq!(
        check("<# open\nmore"),
        (PS_SYNTAX_ERR_UNTERMINATED_BLOCK_COMMENT, 1, 1)
    );
}

#[test]
fn line_comments_hide_quotes() {
    assert_eq!(check("# 'unclosed\n1").0, PS_SYNTAX_OK);
}

#[test]
fn delimiters_must_match() {
    assert_eq!(check("(]").0, PS_SYNTAX_ERR_UNMATCHED_CLOSER);
    assert_eq!(check(")").0, PS_SYNTAX_ERR_UNMATCHED_CLOSER);
    assert_eq!(check("([{}])").0, PS_SYNTAX_OK);
}

#[test]
fn nesting_depth_is_bounded() {
    let deep = "(".repeat(MAX_DELIMITER_DEPTH + 1);
    assert_eq!(check(&deep).0, PS_SYNTAX_ERR_UNCLOSED_DELIMITER);
    let balanced = "(".repeat(MAX_DELIMITER_DEPTH) + &")".repeat(MAX_DELIMITER_DEPTH);
    assert_eq!(check(&balanced).0, PS_SYNTAX_OK);
}

#[test]
fn subexpressions_restore_the_surrounding_string() {
    assert_eq!(check("\"$(1 + 2) tail\"").0, PS_SYNTAX_OK);
    // The restored string is still open, so the string error wins.
    assert_eq!(check("\"$(1 + 2)").0, PS_SYNTAX_ERR_UNTERMINATED_STRING);
}

#[test]
fn here_strings_must_close() {
    assert_eq!(check("@'\nabc\n'@").0, PS_SYNTAX_OK);
    assert_eq!(
        check("@'\nabc"),
        (PS_SYNTAX_ERR_UNTERMINATED_HERE_STRING, 1, 1)
    );
}
