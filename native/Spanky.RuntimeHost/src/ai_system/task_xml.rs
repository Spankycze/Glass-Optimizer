use crate::time::DotNetDateTime;

use super::TASK_MIN_NEXT_RUN_SECONDS;

#[derive(Debug)]
pub(super) struct XmlTag {
    pub(super) name: String,
    pub(super) parent: Option<usize>,
    pub(super) content_start: usize,
    pub(super) close_start: usize,
}

pub(super) fn parse_task_xml_tags(xml: &str) -> Result<Vec<XmlTag>, String> {
    TaskXmlParser::new(xml).parse()
}

fn is_name_byte(byte: u8) -> bool {
    byte.is_ascii_alphanumeric() || matches!(byte, b'_' | b'-' | b':' | b'.')
}

/// One hand-written scan of a task definition: the tags, the open-element stack
/// and whether the root element was already seen.
struct TaskXmlParser<'a> {
    xml: &'a str,
    bytes: &'a [u8],
    tags: Vec<XmlTag>,
    stack: Vec<usize>,
    root_seen: bool,
}

impl<'a> TaskXmlParser<'a> {
    fn new(xml: &'a str) -> Self {
        Self {
            xml,
            bytes: xml.as_bytes(),
            tags: Vec::new(),
            stack: Vec::new(),
            root_seen: false,
        }
    }

    fn parse(mut self) -> Result<Vec<XmlTag>, String> {
        let mut position = 0_usize;
        while position < self.bytes.len() {
            let Some(start) = self.next_tag_start(position) else {
                break;
            };
            self.reject_declaration(start)?;
            if self.bytes[start..].starts_with(b"<?") {
                position = self.skip_processing_instruction(start)?;
                continue;
            }
            position = self.read_tag(start)?;
        }
        if !self.stack.is_empty() || !self.root_seen {
            return Err("XML není kompletní".to_string());
        }
        Ok(self.tags)
    }

    fn next_tag_start(&self, position: usize) -> Option<usize> {
        self.xml[position..]
            .find('<')
            .map(|relative| position + relative)
    }

    /// Comments, DTDs and declarations are refused outright.
    fn reject_declaration(&self, start: usize) -> Result<(), String> {
        if self.bytes[start..].starts_with(b"<!") {
            return Err("DTD, komentáře a deklarace nejsou povoleny".to_string());
        }
        Ok(())
    }

    /// The position after a `<?...?>`; the header and open elements may carry
    /// one, top-level content may not.
    fn skip_processing_instruction(&self, start: usize) -> Result<usize, String> {
        if !self.stack.is_empty() || self.xml[..start].trim().is_empty() {
            let Some(end) = self.xml[start + 2..].find("?>") else {
                return Err("neplatná XML deklarace".to_string());
            };
            return Ok(start + 2 + end + 2);
        }
        Err("XML processing instruction mimo hlavičku".to_string())
    }

    /// Reads the tag that starts at `start` and answers the position after it.
    fn read_tag(&mut self, start: usize) -> Result<usize, String> {
        let closing = self.bytes.get(start + 1) == Some(&b'/');
        let name_from = start + if closing { 2 } else { 1 };
        let (name, after_name) = self.scan_name(name_from)?;
        if closing {
            return self.close_tag(&name, after_name, start);
        }
        let parent = self.stack.last().copied();
        if parent.is_none() {
            if self.root_seen {
                return Err("XML má více root elementů".to_string());
            }
            self.root_seen = true;
        }
        self.open_tag(name, after_name, parent)
    }

    /// The element name without its namespace prefix, and the position after it.
    fn scan_name(&self, from: usize) -> Result<(String, usize), String> {
        let mut cursor = from;
        while cursor < self.bytes.len() && is_name_byte(self.bytes[cursor]) {
            cursor += 1;
        }
        if cursor == from {
            return Err("neplatný XML tag".to_string());
        }
        let name = self.xml[from..cursor]
            .rsplit(':')
            .next()
            .unwrap_or_default()
            .to_string();
        Ok((name, cursor))
    }

    fn close_tag(&mut self, name: &str, after_name: usize, start: usize) -> Result<usize, String> {
        if self.bytes.get(after_name) != Some(&b'>') {
            return Err("neplatný uzavírací XML tag".to_string());
        }
        let Some(open) = self.stack.pop() else {
            return Err("XML tag nemá odpovídající otevření".to_string());
        };
        if self.tags[open].name != name {
            return Err("XML tagy nejsou správně vnořené".to_string());
        }
        self.tags[open].close_start = start;
        Ok(after_name + 1)
    }

    fn open_tag(
        &mut self,
        name: String,
        after_name: usize,
        parent: Option<usize>,
    ) -> Result<usize, String> {
        let attributes_end = self.scan_attributes(after_name)?;
        let self_closing = &self.xml[attributes_end - 1..attributes_end] == "/";
        let content_start = attributes_end + 1;
        let close_start = if self_closing {
            content_start
        } else {
            self.xml.len()
        };
        let index = self.tags.len();
        self.tags.push(XmlTag {
            name: name.clone(),
            parent,
            content_start,
            close_start,
        });
        if name == "Task" && parent.is_none() {
            self.root_seen = true;
        }
        if !self_closing {
            self.stack.push(index);
        }
        Ok(attributes_end + 1)
    }

    /// Scans to the `>` that ends the tag, honouring quoted attribute values.
    fn scan_attributes(&self, from: usize) -> Result<usize, String> {
        let mut quote: Option<u8> = None;
        let mut cursor = from;
        while cursor < self.bytes.len() {
            let byte = self.bytes[cursor];
            match quote {
                Some(active) if byte == active => quote = None,
                Some(_) => {}
                None => match byte {
                    b'\'' | b'"' => quote = Some(byte),
                    b'>' => return Ok(cursor),
                    b'<' => return Err("neplatný znak v XML atributu".to_string()),
                    _ => {}
                },
            }
            cursor += 1;
        }
        Err("nedokončený XML tag".to_string())
    }
}

pub(super) fn task_trigger_block_reason(
    xml: &str,
    next_run: Option<DotNetDateTime>,
    now: DotNetDateTime,
) -> Option<String> {
    if xml.trim().is_empty() || xml.len() > 262_144 {
        return Some("definice tasku chybí nebo je příliš velká".to_string());
    }
    let Some(next) = next_run else {
        return Some("příští běh tasku není známý".to_string());
    };
    if next.ticks()
        <= now
            .saturating_add_seconds(TASK_MIN_NEXT_RUN_SECONDS)
            .ticks()
    {
        return Some("task běží brzy, je overdue nebo má neplatný čas".to_string());
    }
    let tags = match parse_task_xml_tags(xml) {
        Ok(tags) => tags,
        Err(error) => return Some(error),
    };
    let Some(root) = tags
        .first()
        .filter(|tag| tag.parent.is_none() && tag.name == "Task")
    else {
        return Some("kořen XML není Task".to_string());
    };
    let triggers: Vec<usize> = tags
        .iter()
        .enumerate()
        .filter(|(index, tag)| tag.parent == Some(0) && tag.name == "Triggers" && *index != 0)
        .map(|(index, _)| index)
        .collect();
    if triggers.len() != 1 || root.name != "Task" {
        return Some("task nemá právě jednu Triggers sekci".to_string());
    }
    let triggers_index = triggers[0];
    let mut schedulable = 0;
    for (index, tag) in tags.iter().enumerate() {
        if tag.parent != Some(triggers_index) {
            continue;
        }
        if !matches!(tag.name.as_str(), "CalendarTrigger" | "TimeTrigger") {
            return Some("nepředvídatelný nebo neznámý trigger".to_string());
        }
        let enabled: Vec<usize> = tags
            .iter()
            .enumerate()
            .filter(|(_, child_tag)| child_tag.parent == Some(index) && child_tag.name == "Enabled")
            .map(|(child, _)| child)
            .collect();
        if enabled.len() > 1 {
            return Some("trigger má více Enabled elementů".to_string());
        }
        if let Some(enabled_index) = enabled.first() {
            let enabled_tag = &tags[*enabled_index];
            let value = xml[enabled_tag.content_start..enabled_tag.close_start].trim();
            if value.eq_ignore_ascii_case("false") {
                continue;
            }
            if !value.eq_ignore_ascii_case("true") {
                return Some("trigger má neplatnou hodnotu Enabled".to_string());
            }
        }
        schedulable += 1;
    }
    if schedulable > 0 {
        None
    } else {
        Some("task nemá povolený předvídatelný trigger".to_string())
    }
}
