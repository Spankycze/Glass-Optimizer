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

use crate::tool_output::{
    characters_are_provable, contains_ignore_case, is_ascii_digit, is_ascii_letter, literal,
};
use crate::upgrade_table::{is_space, trim};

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

/// `System.Net.HtmlEntities.s_lookupTable`, packed key to decoded unit.
const ENTITIES: [(u64, u16); 253] = [
    (0x0000000000004D75, 0x039C), // Mu
    (0x0000000000004E75, 0x039D), // Nu
    (0x0000000000005069, 0x03A0), // Pi
    (0x0000000000005869, 0x039E), // Xi
    (0x0000000000006765, 0x2265), // ge
    (0x0000000000006774, 0x003E), // gt '>'
    (0x0000000000006C65, 0x2264), // le
    (0x0000000000006C74, 0x003C), // lt '<'
    (0x0000000000006D75, 0x03BC), // mu
    (0x0000000000006E65, 0x2260), // ne
    (0x0000000000006E69, 0x220B), // ni
    (0x0000000000006E75, 0x03BD), // nu
    (0x0000000000006F72, 0x2228), // or
    (0x0000000000007069, 0x03C0), // pi
    (0x0000000000007869, 0x03BE), // xi
    (0x0000000000436869, 0x03A7), // Chi
    (0x0000000000455448, 0x00D0), // ETH
    (0x0000000000457461, 0x0397), // Eta
    (0x0000000000506869, 0x03A6), // Phi
    (0x0000000000507369, 0x03A8), // Psi
    (0x000000000052686F, 0x03A1), // Rho
    (0x0000000000546175, 0x03A4), // Tau
    (0x0000000000616D70, 0x0026), // amp '&'
    (0x0000000000616E64, 0x2227), // and
    (0x0000000000616E67, 0x2220), // ang
    (0x0000000000636170, 0x2229), // cap
    (0x0000000000636869, 0x03C7), // chi
    (0x0000000000637570, 0x222A), // cup
    (0x0000000000646567, 0x00B0), // deg
    (0x0000000000657461, 0x03B7), // eta
    (0x0000000000657468, 0x00F0), // eth
    (0x0000000000696E74, 0x222B), // int
    (0x00000000006C6F7A, 0x25CA), // loz
    (0x00000000006C726D, 0x200E), // lrm
    (0x00000000006E6F74, 0x00AC), // not
    (0x0000000000706869, 0x03C6), // phi
    (0x0000000000706976, 0x03D6), // piv
    (0x0000000000707369, 0x03C8), // psi
    (0x0000000000726567, 0x00AE), // reg
    (0x000000000072686F, 0x03C1), // rho
    (0x0000000000726C6D, 0x200F), // rlm
    (0x0000000000736879, 0x00AD), // shy
    (0x000000000073696D, 0x223C), // sim
    (0x0000000000737562, 0x2282), // sub
    (0x000000000073756D, 0x2211), // sum
    (0x0000000000737570, 0x2283), // sup
    (0x0000000000746175, 0x03C4), // tau
    (0x0000000000756D6C, 0x00A8), // uml
    (0x000000000079656E, 0x00A5), // yen
    (0x00000000007A776A, 0x200D), // zwj
    (0x0000000041756D6C, 0x00C4), // Auml
    (0x0000000042657461, 0x0392), // Beta
    (0x0000000045756D6C, 0x00CB), // Euml
    (0x00000000496F7461, 0x0399), // Iota
    (0x0000000049756D6C, 0x00CF), // Iuml
    (0x000000004F756D6C, 0x00D6), // Ouml
    (0x0000000055756D6C, 0x00DC), // Uuml
    (0x0000000059756D6C, 0x0178), // Yuml
    (0x000000005A657461, 0x0396), // Zeta
    (0x0000000061706F73, 0x0027), // apos '''
    (0x0000000061756D6C, 0x00E4), // auml
    (0x0000000062657461, 0x03B2), // beta
    (0x0000000062756C6C, 0x2022), // bull
    (0x0000000063656E74, 0x00A2), // cent
    (0x0000000063697263, 0x02C6), // circ
    (0x00000000636F6E67, 0x2245), // cong
    (0x00000000636F7079, 0x00A9), // copy
    (0x0000000064417272, 0x21D3), // dArr
    (0x0000000064617272, 0x2193), // darr
    (0x00000000656D7370, 0x2003), // emsp
    (0x00000000656E7370, 0x2002), // ensp
    (0x0000000065756D6C, 0x00EB), // euml
    (0x000000006575726F, 0x20AC), // euro
    (0x00000000666E6F66, 0x0192), // fnof
    (0x0000000068417272, 0x21D4), // hArr
    (0x0000000068617272, 0x2194), // harr
    (0x00000000696F7461, 0x03B9), // iota
    (0x000000006973696E, 0x2208), // isin
    (0x0000000069756D6C, 0x00EF), // iuml
    (0x000000006C417272, 0x21D0), // lArr
    (0x000000006C616E67, 0x2329), // lang
    (0x000000006C617272, 0x2190), // larr
    (0x000000006D616372, 0x00AF), // macr
    (0x000000006E627370, 0x00A0), // nbsp
    (0x000000006E737562, 0x2284), // nsub
    (0x000000006F726466, 0x00AA), // ordf
    (0x000000006F72646D, 0x00BA), // ordm
    (0x000000006F756D6C, 0x00F6), // ouml
    (0x0000000070617261, 0x00B6), // para
    (0x0000000070617274, 0x2202), // part
    (0x0000000070657270, 0x22A5), // perp
    (0x0000000070726F64, 0x220F), // prod
    (0x0000000070726F70, 0x221D), // prop
    (0x0000000071756F74, 0x0022), // quot '"'
    (0x0000000072417272, 0x21D2), // rArr
    (0x0000000072616E67, 0x232A), // rang
    (0x0000000072617272, 0x2192), // rarr
    (0x000000007265616C, 0x211C), // real
    (0x0000000073646F74, 0x22C5), // sdot
    (0x0000000073656374, 0x00A7), // sect
    (0x0000000073756265, 0x2286), // sube
    (0x0000000073757031, 0x00B9), // sup1
    (0x0000000073757032, 0x00B2), // sup2
    (0x0000000073757033, 0x00B3), // sup3
    (0x0000000073757065, 0x2287), // supe
    (0x0000000075417272, 0x21D1), // uArr
    (0x0000000075617272, 0x2191), // uarr
    (0x0000000075756D6C, 0x00FC), // uuml
    (0x0000000079756D6C, 0x00FF), // yuml
    (0x000000007A657461, 0x03B6), // zeta
    (0x000000007A776E6A, 0x200C), // zwnj
    (0x00000041456C6967, 0x00C6), // AElig
    (0x0000004163697263, 0x00C2), // Acirc
    (0x000000416C706861, 0x0391), // Alpha
    (0x0000004172696E67, 0x00C5), // Aring
    (0x00000044656C7461, 0x0394), // Delta
    (0x0000004563697263, 0x00CA), // Ecirc
    (0x00000047616D6D61, 0x0393), // Gamma
    (0x0000004963697263, 0x00CE), // Icirc
    (0x0000004B61707061, 0x039A), // Kappa
    (0x0000004F456C6967, 0x0152), // OElig
    (0x0000004F63697263, 0x00D4), // Ocirc
    (0x0000004F6D656761, 0x03A9), // Omega
    (0x0000005072696D65, 0x2033), // Prime
    (0x0000005369676D61, 0x03A3), // Sigma
    (0x00000054484F524E, 0x00DE), // THORN
    (0x0000005468657461, 0x0398), // Theta
    (0x0000005563697263, 0x00DB), // Ucirc
    (0x0000006163697263, 0x00E2), // acirc
    (0x0000006163757465, 0x00B4), // acute
    (0x00000061656C6967, 0x00E6), // aelig
    (0x000000616C706861, 0x03B1), // alpha
    (0x0000006172696E67, 0x00E5), // aring
    (0x0000006173796D70, 0x2248), // asymp
    (0x000000626471756F, 0x201E), // bdquo
    (0x000000636564696C, 0x00B8), // cedil
    (0x000000636C756273, 0x2663), // clubs
    (0x0000006372617272, 0x21B5), // crarr
    (0x00000064656C7461, 0x03B4), // delta
    (0x0000006469616D73, 0x2666), // diams
    (0x0000006563697263, 0x00EA), // ecirc
    (0x000000656D707479, 0x2205), // empty
    (0x0000006571756976, 0x2261), // equiv
    (0x0000006578697374, 0x2203), // exist
    (0x000000667261736C, 0x2044), // frasl
    (0x00000067616D6D61, 0x03B3), // gamma
    (0x0000006963697263, 0x00EE), // icirc
    (0x000000696578636C, 0x00A1), // iexcl
    (0x000000696D616765, 0x2111), // image
    (0x000000696E66696E, 0x221E), // infin
    (0x0000006B61707061, 0x03BA), // kappa
    (0x0000006C6171756F, 0x00AB), // laquo
    (0x0000006C6365696C, 0x2308), // lceil
    (0x0000006C6471756F, 0x201C), // ldquo
    (0x0000006C7371756F, 0x2018), // lsquo
    (0x0000006D64617368, 0x2014), // mdash
    (0x0000006D6963726F, 0x00B5), // micro
    (0x0000006D696E7573, 0x2212), // minus
    (0x0000006E61626C61, 0x2207), // nabla
    (0x0000006E64617368, 0x2013), // ndash
    (0x0000006E6F74696E, 0x2209), // notin
    (0x0000006F63697263, 0x00F4), // ocirc
    (0x0000006F656C6967, 0x0153), // oelig
    (0x0000006F6C696E65, 0x203E), // oline
    (0x0000006F6D656761, 0x03C9), // omega
    (0x0000006F706C7573, 0x2295), // oplus
    (0x000000706F756E64, 0x00A3), // pound
    (0x0000007072696D65, 0x2032), // prime
    (0x0000007261646963, 0x221A), // radic
    (0x000000726171756F, 0x00BB), // raquo
    (0x000000726365696C, 0x2309), // rceil
    (0x000000726471756F, 0x201D), // rdquo
    (0x000000727371756F, 0x2019), // rsquo
    (0x000000736271756F, 0x201A), // sbquo
    (0x0000007369676D61, 0x03C3), // sigma
    (0x000000737A6C6967, 0x00DF), // szlig
    (0x0000007468657461, 0x03B8), // theta
    (0x00000074686F726E, 0x00FE), // thorn
    (0x00000074696C6465, 0x02DC), // tilde
    (0x00000074696D6573, 0x00D7), // times
    (0x0000007472616465, 0x2122), // trade
    (0x0000007563697263, 0x00FB), // ucirc
    (0x0000007570736968, 0x03D2), // upsih
    (0x0000416163757465, 0x00C1), // Aacute
    (0x0000416772617665, 0x00C0), // Agrave
    (0x00004174696C6465, 0x00C3), // Atilde
    (0x000043636564696C, 0x00C7), // Ccedil
    (0x0000446167676572, 0x2021), // Dagger
    (0x0000456163757465, 0x00C9), // Eacute
    (0x0000456772617665, 0x00C8), // Egrave
    (0x0000496163757465, 0x00CD), // Iacute
    (0x0000496772617665, 0x00CC), // Igrave
    (0x00004C616D626461, 0x039B), // Lambda
    (0x00004E74696C6465, 0x00D1), // Ntilde
    (0x00004F6163757465, 0x00D3), // Oacute
    (0x00004F6772617665, 0x00D2), // Ograve
    (0x00004F736C617368, 0x00D8), // Oslash
    (0x00004F74696C6465, 0x00D5), // Otilde
    (0x0000536361726F6E, 0x0160), // Scaron
    (0x0000556163757465, 0x00DA), // Uacute
    (0x0000556772617665, 0x00D9), // Ugrave
    (0x0000596163757465, 0x00DD), // Yacute
    (0x0000616163757465, 0x00E1), // aacute
    (0x0000616772617665, 0x00E0), // agrave
    (0x00006174696C6465, 0x00E3), // atilde
    (0x0000627276626172, 0x00A6), // brvbar
    (0x000063636564696C, 0x00E7), // ccedil
    (0x000063757272656E, 0x00A4), // curren
    (0x0000646167676572, 0x2020), // dagger
    (0x0000646976696465, 0x00F7), // divide
    (0x0000656163757465, 0x00E9), // eacute
    (0x0000656772617665, 0x00E8), // egrave
    (0x0000666F72616C6C, 0x2200), // forall
    (0x0000667261633132, 0x00BD), // frac12
    (0x0000667261633134, 0x00BC), // frac14
    (0x0000667261633334, 0x00BE), // frac34
    (0x0000686561727473, 0x2665), // hearts
    (0x000068656C6C6970, 0x2026), // hellip
    (0x0000696163757465, 0x00ED), // iacute
    (0x0000696772617665, 0x00EC), // igrave
    (0x0000697175657374, 0x00BF), // iquest
    (0x00006C616D626461, 0x03BB), // lambda
    (0x00006C666C6F6F72, 0x230A), // lfloor
    (0x00006C6F77617374, 0x2217), // lowast
    (0x00006C736171756F, 0x2039), // lsaquo
    (0x00006D6964646F74, 0x00B7), // middot
    (0x00006E74696C6465, 0x00F1), // ntilde
    (0x00006F6163757465, 0x00F3), // oacute
    (0x00006F6772617665, 0x00F2), // ograve
    (0x00006F736C617368, 0x00F8), // oslash
    (0x00006F74696C6465, 0x00F5), // otilde
    (0x00006F74696D6573, 0x2297), // otimes
    (0x00007065726D696C, 0x2030), // permil
    (0x0000706C75736D6E, 0x00B1), // plusmn
    (0x000072666C6F6F72, 0x230B), // rfloor
    (0x000072736171756F, 0x203A), // rsaquo
    (0x0000736361726F6E, 0x0161), // scaron
    (0x00007369676D6166, 0x03C2), // sigmaf
    (0x0000737061646573, 0x2660), // spades
    (0x0000746865726534, 0x2234), // there4
    (0x00007468696E7370, 0x2009), // thinsp
    (0x0000756163757465, 0x00FA), // uacute
    (0x0000756772617665, 0x00F9), // ugrave
    (0x0000776569657270, 0x2118), // weierp
    (0x0000796163757465, 0x00FD), // yacute
    (0x00457073696C6F6E, 0x0395), // Epsilon
    (0x004F6D6963726F6E, 0x039F), // Omicron
    (0x00557073696C6F6E, 0x03A5), // Upsilon
    (0x00616C656673796D, 0x2135), // alefsym
    (0x00657073696C6F6E, 0x03B5), // epsilon
    (0x006F6D6963726F6E, 0x03BF), // omicron
    (0x00757073696C6F6E, 0x03C5), // upsilon
    (0x746865746173796D, 0x03D1), // thetasym
];

/// `CleanPowerShellMessage`, the text the PowerShell center shows after a run.
pub fn clean_powershell_message(units: &[u16]) -> Option<String> {
    if units.contains(&0) || !characters_are_provable(units) {
        return None;
    }
    let trimmed = trim(units);
    let decoded = if is_clixml(trimmed) {
        let streams = error_output_streams(trimmed);
        if streams.is_empty() {
            trimmed.to_vec()
        } else {
            join_decoded(&streams)?
        }
    } else {
        trimmed.to_vec()
    };
    // No second fold guard is needed: the decoder emits a surrogate unit only as
    // one half of the pair it just built, and every case-insensitive step below
    // looks for a needle of ASCII units, which no case model - per unit or per
    // scalar - maps onto a surrogate half.
    let without_transport = remove_transport_escapes(&decoded);
    let without_marker = remove_clixml_marker(&without_transport);
    let without_control = remove_control_sequences(&without_marker);
    Some(String::from_utf16_lossy(trim(&without_control)))
}

fn is_clixml(units: &[u16]) -> bool {
    contains_ignore_case(units, CLIXML_MARKER) || contains_ignore_case(units, OBJECTS_MARKER)
}

/// `string.Join(Environment.NewLine, captures.Select(HtmlDecode))`.
fn join_decoded(streams: &[Vec<u16>]) -> Option<Vec<u16>> {
    let mut joined: Vec<u16> = Vec::new();
    for (index, stream) in streams.iter().enumerate() {
        if index != 0 {
            joined.extend_from_slice(&LINE_BREAK);
        }
        joined.extend_from_slice(&html_decode(stream)?);
    }
    Some(joined)
}

/// `<S S="(?:Error|Output)">(.*?)</S>` with `Singleline | IgnoreCase`, one
/// capture per record, in the order the scan finds them.
fn error_output_streams(units: &[u16]) -> Vec<Vec<u16>> {
    let mut found: Vec<Vec<u16>> = Vec::new();
    let mut start = 0usize;
    while start < units.len() {
        let Some(after_prefix) = literal(units, start, STREAM_PREFIX) else {
            start += 1;
            continue;
        };
        let Some(after_name) = STREAM_NAMES
            .iter()
            .find_map(|name| literal(units, after_prefix, name))
        else {
            start += 1;
            continue;
        };
        let Some(after_infix) = literal(units, after_name, STREAM_INFIX) else {
            start += 1;
            continue;
        };
        // `.*?` is the shortest body that still reaches `</S>`, and under
        // `Singleline` every unit - newline included - is a body character.
        let mut closing = None;
        let mut at = after_infix;
        loop {
            if let Some(end) = literal(units, at, STREAM_SUFFIX) {
                closing = Some((at, end));
                break;
            }
            if at >= units.len() {
                break;
            }
            at += 1;
        }
        let Some((body_end, match_end)) = closing else {
            start += 1;
            continue;
        };
        found.push(units[after_infix..body_end].to_vec());
        start = match_end;
    }
    found
}

/// `WebUtility.HtmlDecode` over the units of one record.
pub(crate) fn html_decode(units: &[u16]) -> Option<Vec<u16>> {
    let mut out: Vec<u16> = Vec::with_capacity(units.len());
    let mut index = 0usize;
    while index < units.len() {
        if units[index] != AMPERSAND {
            out.push(units[index]);
            index += 1;
            continue;
        }
        let rest = &units[index + 1..];
        let Some(stop) = first_of(rest, AMPERSAND, SEMICOLON) else {
            out.push(AMPERSAND);
            index += 1;
            continue;
        };
        if rest[stop] != SEMICOLON {
            // Another `&` came first, so this one starts no entity and the next
            // one might.
            out.push(AMPERSAND);
            index += 1;
            continue;
        }
        let after_semicolon = index + 1 + stop + 1;
        if stop > 1 && rest[0] == HASH {
            match numeric_scalar(&rest[1..stop])? {
                Some(scalar) => {
                    append_scalar(&mut out, scalar)?;
                    index = after_semicolon;
                    continue;
                }
                None => {
                    out.push(AMPERSAND);
                    index += 1;
                    continue;
                }
            }
        }
        let entity = &rest[..stop];
        match entity_unit(entity) {
            Some(decoded) => out.push(decoded),
            None => {
                out.push(AMPERSAND);
                out.extend_from_slice(entity);
                out.push(SEMICOLON);
            }
        }
        index = after_semicolon;
    }
    Some(out)
}

/// `uint.TryParse` with `NumberStyles.AllowHexSpecifier` for the `x` form and
/// `NumberStyles.Integer` for the plain one, then the scalar validity check.
///
/// `Some(None)` is what the managed parse answers as a failure or as a value
/// that is not a Unicode scalar: the `&` is text after all. `None` is this
/// codec's own refusal, held back for the bodies whose parse was not measured.
fn numeric_scalar(body: &[u16]) -> Option<Option<u32>> {
    let hexadecimal = matches!(body[0], LOWER_X | UPPER_X);
    let digits = &body[if hexadecimal { 1 } else { 0 }..];
    if digits
        .iter()
        .any(|&unit| is_space(unit) || unit == PLUS || unit == HYPHEN)
    {
        // `NumberStyles.Integer` accepts leading and trailing whitespace and a
        // leading sign; none of that is measured here, so the message keeps the
        // managed pipeline rather than guess at it.
        return None;
    }
    let radix = if hexadecimal { 16 } else { 10 };
    if digits.is_empty()
        || !digits.iter().all(|&unit| {
            if hexadecimal {
                is_ascii_hex(unit)
            } else {
                is_ascii_digit(unit)
            }
        })
    {
        return Some(None);
    }
    let mut value: u64 = 0;
    for unit in digits {
        let Some(digit) = digit_value(*unit) else {
            return Some(None);
        };
        let Some(scaled) = value.checked_mul(radix) else {
            return Some(None);
        };
        let Some(next) = scaled.checked_add(u64::from(digit)) else {
            return Some(None);
        };
        value = next;
    }
    if value > u64::from(u32::MAX) {
        return Some(None);
    }
    let scalar = value as u32;
    if scalar > MAXIMUM_SCALAR || (0xD800..=0xDFFF).contains(&scalar) {
        return Some(None);
    }
    Some(Some(scalar))
}

/// `output.Append((char)parsed)` for the basic plane, the surrogate pair for
/// everything above it.
fn append_scalar(out: &mut Vec<u16>, scalar: u32) -> Option<()> {
    if scalar == 0 {
        // The managed text really does carry NUL here, and the ABI reads a
        // NUL-terminated string, so this message cannot cross the boundary.
        return None;
    }
    if scalar <= u32::from(u16::MAX) {
        out.push(scalar as u16);
        return Some(());
    }
    let shifted = scalar - 0x0001_0000;
    out.push(0xD800 + (shifted >> 10) as u16);
    out.push(0xDC00 + (shifted & 0x03FF) as u16);
    Some(())
}

/// `HtmlEntities.Lookup`: the packed key of at most eight units, none above
/// 0x00FF, answered by the table the runtime itself holds.
fn entity_unit(entity: &[u16]) -> Option<u16> {
    if entity.len() > 8 {
        return None;
    }
    let mut key: u64 = 0;
    for &unit in entity {
        if unit > 0x00FF {
            key = 0;
            break;
        }
        key = (key << 8) | u64::from(unit);
    }
    ENTITIES
        .binary_search_by_key(&key, |(entry, _)| *entry)
        .ok()
        .map(|found| ENTITIES[found].1)
}

/// `Regex.Replace(value, "_x[0-9A-Fa-f]{4}_", string.Empty)` - the transport
/// escape PowerShell puts around control characters it cannot emit.
fn remove_transport_escapes(units: &[u16]) -> Vec<u16> {
    let mut out: Vec<u16> = Vec::with_capacity(units.len());
    let mut index = 0usize;
    while index < units.len() {
        if units[index] == UNDERSCORE
            && units.get(index + 1) == Some(&LOWER_X)
            && units.len() - index >= 7
            && units[index + 2..index + 6]
                .iter()
                .all(|&unit| is_ascii_hex(unit))
            && units[index + 6] == UNDERSCORE
        {
            index += 7;
            continue;
        }
        out.push(units[index]);
        index += 1;
    }
    out
}

/// `value.Replace("#< CLIXML", string.Empty, StringComparison.OrdinalIgnoreCase)`,
/// which drops the declaration while the records it headed are already decoded.
fn remove_clixml_marker(units: &[u16]) -> Vec<u16> {
    let mut out: Vec<u16> = Vec::with_capacity(units.len());
    let mut index = 0usize;
    while index < units.len() {
        if let Some(end) = literal(units, index, CLIXML_MARKER) {
            index = end;
            continue;
        }
        out.push(units[index]);
        index += 1;
    }
    out
}

/// `Regex.Replace(value, "\u001B\\[[0-9;]*[A-Za-z]", string.Empty)` - the ANSI
/// control sequences a terminal-formatted host leaves behind.
fn remove_control_sequences(units: &[u16]) -> Vec<u16> {
    let mut out: Vec<u16> = Vec::with_capacity(units.len());
    let mut index = 0usize;
    while index < units.len() {
        if units[index] == ESCAPE && units.get(index + 1) == Some(&OPEN_BRACKET) {
            let parameters = index + 2;
            let mut run = parameters;
            while run < units.len() && (is_ascii_digit(units[run]) || units[run] == SEMICOLON) {
                run += 1;
            }
            // The greedy `[0-9;]*` gives units back until the letter fits, so
            // the longest parameter run that still ends on a letter wins.
            let mut at = run;
            let mut ended = None;
            loop {
                if units.get(at).is_some_and(|&unit| is_ascii_letter(unit)) {
                    ended = Some(at + 1);
                    break;
                }
                if at == parameters {
                    break;
                }
                at -= 1;
            }
            if let Some(end) = ended {
                index = end;
                continue;
            }
        }
        out.push(units[index]);
        index += 1;
    }
    out
}

/// The earlier of the two units the managed scan stops on.
fn first_of(units: &[u16], first: u16, second: u16) -> Option<usize> {
    units
        .iter()
        .position(|&unit| unit == first || unit == second)
}

fn is_ascii_hex(unit: u16) -> bool {
    is_ascii_digit(unit) || matches!(unit, 0x0041..=0x0046 | 0x0061..=0x0066)
}

fn digit_value(unit: u16) -> Option<u32> {
    if is_ascii_digit(unit) {
        return Some(u32::from(unit - 0x0030));
    }
    match unit {
        0x0041..=0x0046 => Some(u32::from(unit - 0x0041) + 10),
        0x0061..=0x0066 => Some(u32::from(unit - 0x0061) + 10),
        _ => None,
    }
}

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
