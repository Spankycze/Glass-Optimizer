use super::*;

impl AdaptivePowerEppTuner {
    pub(crate) fn opportunity_status(&self) -> &str {
        &self.opportunity
    }

    pub(crate) fn stable_balanced_window(
        &self,
        desired_balanced: bool,
        actual_balanced: bool,
        transition_stamp: i64,
        now_stamp: i64,
        frequency: i64,
    ) -> bool {
        self.functions.is_some_and(|functions| {
            // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
            unsafe {
                (functions.epp_opportunity_timing)(
                    2,
                    transition_stamp,
                    now_stamp,
                    frequency,
                    u8::from(desired_balanced),
                    u8::from(actual_balanced),
                    0,
                    0,
                ) == 1
            }
        })
    }

    pub(crate) fn status_text(&self) -> String {
        let Some(functions) = self.functions else {
            return "EPP: výchozí režim".to_owned();
        };
        if let Some(phase) = self.phase {
            return format!("EPP A/B/A: {}", phase.as_str());
        }
        let now = DotNetDateTime::utc_now().ticks();
        if self.is_approved(functions, &self.current_plan, now) {
            return "EPP A/B/A: zlepšení ověřeno".to_owned();
        }
        if functions.evidence(5, &self.saved.evidence) == 1 {
            return "EPP A/B/A: přerušeno, automatické opakování s prodlevou".to_owned();
        }
        if functions.evidence(1, &self.saved.evidence) == 1 {
            return "EPP A/B/A: neporovnatelné zatížení, opakování po zklidnění".to_owned();
        }
        "EPP: výchozí režim".to_owned()
    }
}


pub(crate) fn store_path() -> PathBuf {
    paths::program_data_root().join("ai-verified-epp.json")
}

#[expect(
    clippy::too_many_arguments,
    reason = "Příznaky odpovídají EPP opportunity policy."
)]
pub(crate) fn opportunity_flags(
    enabled: bool,
    balanced: bool,
    game: bool,
    idle: bool,
    scheme: bool,
    stable: bool,
    cooldown: bool,
    trial: bool,
    temperature: Option<f64>,
) -> u32 {
    u32::from(enabled)
        | (u32::from(balanced) << 1)
        | (u32::from(game) << 2)
        | (u32::from(idle) << 3)
        | (u32::from(scheme) << 4)
        | (u32::from(stable) << 5)
        | (u32::from(cooldown) << 6)
        | (u32::from(trial) << 7)
        | (u32::from(temperature.is_some()) << 8)
}

pub(crate) fn describe_opportunity(code: i32) -> String {
    match code {
        0 => "EPP učení: připraveno k vratnému A/B/A měření",
        1 => "EPP učení: plán Optimizeru není aktivní",
        2 => "EPP učení: AI Smart nebo ochrana prostředků nedovoluje měření",
        3 => "EPP učení: probíhá hra, měření chráněno",
        4 => "EPP učení: vyčkává na režim Balanced; Performance je aktivní",
        5 => "EPP učení: chybí aktivní srovnatelná práce",
        6 => "EPP učení: aktuální CPU není v měřitelném rozsahu 3–35 %",
        7 => "EPP učení: čeká na bezpečné měření teploty",
        8 => "EPP učení: probíhá vratné A/B/A měření",
        9 => "EPP učení: platí omezená ochranná prodleva",
        10 => "EPP učení: ověřuje 15 sekund stabilního Balanced",
        _ => "EPP učení: nativní vyhodnocení není dostupné",
    }
    .to_owned()
}

pub(crate) fn plans_equal(left: &str, right: &str) -> bool {
    left.eq_ignore_ascii_case(right)
        || left
            .chars()
            .flat_map(char::to_lowercase)
            .eq(right.chars().flat_map(char::to_lowercase))
}
