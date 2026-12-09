//! Decodes the message a PowerShell host writes when its error stream is
//! redirected, and cleans what is left of it.
//!
//! `PowerShellCenterService.CleanPowerShellMessage` takes the raw standard
//! error or standard output text that is already in the caller's hand and
//! answers it with the text the UI shows. The rule is a fixed pipeline - detect
//! the CLIXML envelope, pull the `<S S="Error">` and `<S S="Output">` streams
//! out of it, HTML-decode them, drop the `_xHHHH_` transport escapes and the
//! ANSI control sequences, and trim - so it lives here next to the reader that
//! produced the text instead of in a pattern compiled at the call site.
//!
//! The named-entity lookup is the runtime's own table: 253 entries keyed by
//! `HtmlEntities.ToUInt64Key`, which packs at most eight units of 0x00FF or
//! less, most significant first, and answers with a single character. That key
//! is reproduced unit for unit, so an entity whose name starts with a unit
//! above 0x00FF and a name that is shorter by one leading unit land on the same
//! key here exactly as they do in `System.Net.WebUtility`.
//!
//! Everything else is the same fail-closed discipline the tool-output verdicts
//! use. The function answers `None` - and the caller keeps its own pipeline -
//! when:
//!
//! * the text carries NUL anywhere, because the ABI reads a NUL-terminated
//!   string and would see a shorter message than the managed caller did;
//! * the text carries a unit whose case fold the two models could read
//!   differently, which is also why every surrogate unit is a refusal (the
//!   detection and the marker removal are both case-insensitive);
//! * a numeric entity body contains whitespace or a sign, because .NET parses
//!   it with `NumberStyles.Integer`, which accepts both and was not measured
//!   here;
//! * decoding would hand back NUL, which cannot cross the boundary.

const LINE_FEED: u16 = 0x000A;
const CARRIAGE_RETURN: u16 = 0x000D;
const AMPERSAND: u16 = 0x0026;
const SEMICOLON: u16 = 0x003B;
const HASH: u16 = 0x0023;
const UNDERSCORE: u16 = 0x005F;
const OPEN_BRACKET: u16 = 0x005B;
const LOWER_X: u16 = 0x0078;
const UPPER_X: u16 = 0x0058;
const PLUS: u16 = 0x002B;
const HYPHEN: u16 = 0x002D;
const ESCAPE: u16 = 0x001B;
const MAXIMUM_SCALAR: u32 = 0x0010_FFFF;
/// `String.Replace(oldValue, string.Empty, StringComparison.OrdinalIgnoreCase)`
/// and the `#< CLIXML` detection, both over this nine-unit marker.
const CLIXML_MARKER: &str = "#< CLIXML";
/// The second half of the detection: a CLIXML object stream opening tag.
const OBJECTS_MARKER: &str = "<Objs";
/// `<S S="` - the envelope every error and output record is wrapped in.
const STREAM_PREFIX: &str = "<S S=\"";
/// `">` - the end of the attribute that names the stream.
const STREAM_INFIX: &str = "\">";
/// `</S>` - the end of one record.
const STREAM_SUFFIX: &str = "</S>";
/// The two stream names the managed alternation lists, in that order.
const STREAM_NAMES: [&str; 2] = ["Error", "Output"];
/// `Environment.NewLine`, what `string.Join` puts between decoded records.
const LINE_BREAK: [u16; 2] = [CARRIAGE_RETURN, LINE_FEED];

mod clean;
mod entities;
mod html;
mod streams;

pub use clean::clean_powershell_message;
pub(crate) use html::html_decode;

#[cfg(test)]
mod tests {
    use super::clean_powershell_message;

    fn units(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    fn cleaned(text: &str) -> String {
        clean_powershell_message(&units(text)).expect("the shape is provable")
    }

    /// A redirected PowerShell stream: the declaration, the object envelope and
    /// the records inside it.
    fn message(records: &str) -> String {
        format!(
            "#< CLIXML<Objs Version=\"1.1.0.1\" xmlns=\"http://schemas.microsoft.com/powershell/2004/04\">{records}</Objs>"
        )
    }

    #[test]
    fn decodes_named_and_numeric_entities_from_one_error_record() {
        let raw = message(r#"<S S="Error">line &lt;one&gt; &#65;&#x42; &amp;&#x1D600;</S>"#);
        assert_eq!(cleaned(&raw), "line <one> AB &\u{1D600}");
    }

    #[test]
    fn joins_error_and_output_records_on_a_carriage_return_line_feed() {
        let raw = message("<S S=\"Error\">first</S><S S=\"Output\">second</S>");
        assert_eq!(cleaned(&raw), "first\r\nsecond");
    }

    #[test]
    fn keeps_plain_text_and_drops_only_escapes_and_control_sequences() {
        assert_eq!(
            cleaned("  hot _x000D_ item\u{1B}[0m tail  "),
            "hot  item tail"
        );
    }

    #[test]
    fn reads_a_record_with_an_attribute_of_its_own_and_stops_at_the_first_close() {
        // `.*?` is lazy, so a record that closes early ends the capture even when
        // another `</S>` sits later on the same line.
        let raw = message("<S S=\"Error\">kept</S>ignored<S S=\"Output\">also</S>");
        assert_eq!(cleaned(&raw), "kept\r\nalso");
    }

    #[test]
    fn leaves_an_unparsable_or_out_of_range_numeric_entity_as_text() {
        let raw = message("<S S=\"Error\">&#xZZ; &#99999999999 &#xD800; &#;</S>");
        assert_eq!(cleaned(&raw), "&#xZZ; &#99999999999 &#xD800; &#;");
    }

    #[test]
    fn leaves_an_unknown_entity_as_text_and_decodes_a_known_one() {
        let raw = message("<S S=\"Error\">x&nbsp;y &zzz;</S>");
        assert_eq!(cleaned(&raw), "x\u{00A0}y &zzz;");
    }

    #[test]
    fn refuses_a_message_that_cannot_cross_the_boundary() {
        // NUL, a unit the two case models could read differently, and a numeric
        // body the managed parser would take as whitespace.
        assert_eq!(clean_powershell_message(&units("a\u{0}b")), None);
        assert_eq!(
            clean_powershell_message(&units("<S S=\"Error\">İ</S>")),
            None
        );
        assert_eq!(
            clean_powershell_message(&units(&message("<S S=\"Error\">&# 5;</S>"))),
            None
        );
    }

    #[test]
    fn answers_an_empty_message_instead_of_no_verdict() {
        assert_eq!(cleaned("   \u{00A0} "), String::new());
        assert_eq!(
            cleaned(&message("<S S=\"Error\"></S>")),
            String::new(),
            "one empty record is the verdict, not the envelope"
        );
        assert_eq!(
            cleaned("<Objs Version=\"1.1.0.1\"></Objs>"),
            "<Objs Version=\"1.1.0.1\"></Objs>",
            "an envelope with no record of its own stays the text it is"
        );
    }
}
