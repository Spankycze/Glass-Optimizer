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
