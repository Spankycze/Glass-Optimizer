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
    let bytes = xml.as_bytes();
    let mut tags: Vec<XmlTag> = Vec::new();
    let mut stack: Vec<usize> = Vec::new();
    let mut position = 0_usize;
    let mut root_seen = false;
    while position < bytes.len() {
        let Some(relative) = xml[position..].find('<') else {
            break;
        };
        let start = position + relative;
        if bytes[start..].starts_with(b"<!--") || bytes[start..].starts_with(b"<!") {
            return Err("DTD, komentáře a deklarace nejsou povoleny".to_string());
        }
        if bytes[start..].starts_with(b"<?") {
            if !stack.is_empty() || xml[..start].trim().is_empty() {
                let Some(end) = xml[start + 2..].find("?>") else {
                    return Err("neplatná XML deklarace".to_string());
                };
                position = start + 2 + end + 2;
                continue;
            }
            return Err("XML processing instruction mimo hlavičku".to_string());
        }
        let closing = bytes.get(start + 1) == Some(&b'/');
        let mut cursor = start + if closing { 2 } else { 1 };
        let name_start = cursor;
        while cursor < bytes.len()
            && (bytes[cursor].is_ascii_alphanumeric()
                || matches!(bytes[cursor], b'_' | b'-' | b':' | b'.'))
        {
            cursor += 1;
        }
        if cursor == name_start {
            return Err("neplatný XML tag".to_string());
        }
        let name = xml[name_start..cursor]
            .rsplit(':')
            .next()
            .unwrap_or_default()
            .to_string();
        if closing {
            if bytes.get(cursor) != Some(&b'>') {
                return Err("neplatný uzavírací XML tag".to_string());
            }
            let Some(open) = stack.pop() else {
                return Err("XML tag nemá odpovídající otevření".to_string());
            };
            if tags[open].name != name {
                return Err("XML tagy nejsou správně vnořené".to_string());
            }
            tags[open].close_start = start;
            position = cursor + 1;
            continue;
        }
        let parent = stack.last().copied();
        if parent.is_none() {
            if root_seen {
                return Err("XML má více root elementů".to_string());
            }
            root_seen = true;
        }
        let mut quote = None;
        while cursor < bytes.len() {
            let byte = bytes[cursor];
            if let Some(active) = quote {
                if byte == active {
                    quote = None;
                }
            } else {
                match byte {
                    b'\'' | b'"' => quote = Some(byte),
                    b'>' => break,
                    b'<' => return Err("neplatný znak v XML atributu".to_string()),
                    _ => {}
                }
            }
            cursor += 1;
        }
        if cursor >= bytes.len() || quote.is_some() {
            return Err("nedokončený XML tag".to_string());
        }
        let trimmed = &xml[cursor.saturating_sub(1)..cursor];
        let self_closing = trimmed == "/";
        let content_start = cursor + 1;
        let index = tags.len();
        tags.push(XmlTag {
            name: name.clone(),
            parent,
            content_start,
            close_start: if self_closing {
                content_start
            } else {
                xml.len()
            },
        });
        if name == "Task" && parent.is_none() {
            root_seen = true;
        }
        if !self_closing {
            stack.push(index);
        }
        position = cursor + 1;
    }
    if !stack.is_empty() || !root_seen {
        return Err("XML není kompletní".to_string());
    }
    Ok(tags)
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
