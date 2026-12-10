use super::*;

pub(super) fn read_identity() -> io::Result<CpuIdentity> {
    let leaf0 = cpuid(0, 0);
    let vendor = cpuid_vendor(leaf0);
    let leaf1 = cpuid(1, 0);
    let base_family = (leaf1.eax >> 8) & 0x0F;
    let family = if base_family == 0x0F {
        ((leaf1.eax >> 20) & 0xFF) + base_family
    } else {
        base_family
    };
    let base_model = (leaf1.eax >> 4) & 0x0F;
    let model = if matches!(base_family, 0x06 | 0x0F) {
        ((leaf1.eax >> 16) & 0x0F) << 4 | base_model
    } else {
        base_model
    };
    let (processors, topology_reliable) = logical_processors(&vendor)?;
    if processors.is_empty() {
        return Err(io::Error::other(
            "Windows nevrátil žádný aktivní logický procesor",
        ));
    }
    let thermal_features = if leaf0.eax >= 6 { cpuid(6, 0).eax } else { 0 };
    let name = cpuid_brand_name().unwrap_or_else(|| {
        if vendor.is_empty() {
            format!("CPU rodiny {family}, model {model}")
        } else {
            format!("{vendor} rodiny {family}, model {model}")
        }
    });
    Ok(CpuIdentity {
        name,
        vendor,
        family,
        model,
        processors,
        basic_leaf_max: leaf0.eax,
        msr_supported: leaf1.edx & (1 << 5) != 0,
        thermal_features,
        topology_reliable,
    })
}

pub(super) fn logical_processors(vendor: &str) -> io::Result<(Vec<LogicalProcessor>, bool)> {
    // SAFETY: API nepřijímá ukazatele a vrací počet aktivních processor skupin.
    let group_count = unsafe { GetActiveProcessorGroupCount() };
    if group_count == 0 {
        return Err(io::Error::last_os_error());
    }
    let mut processors = Vec::new();
    let mut topology_reliable = true;
    for group in 0..group_count {
        // SAFETY: Číslo skupiny pochází z platného rozsahu GetActiveProcessorGroupCount.
        let count = unsafe { GetActiveProcessorCount(group) };
        for index in 0..count {
            let _affinity = ThreadAffinity::set(group, index)?;
            let (processor, reliable) = if vendor == "AuthenticAMD" {
                let topology = cpuid(0x8000_001E, 0);
                (
                    LogicalProcessor {
                        group,
                        index,
                        node_id: topology.ecx & 0xFF,
                        core_id: topology.ebx & 0xFF,
                    },
                    true,
                )
            } else if vendor == "GenuineIntel" {
                intel_logical_processor(group, index)
            } else {
                (
                    LogicalProcessor {
                        group,
                        index,
                        node_id: 0,
                        core_id: cpuid(1, 0).ebx >> 24,
                    },
                    false,
                )
            };
            topology_reliable &= reliable;
            processors.push(processor);
        }
    }
    Ok((processors, topology_reliable))
}

pub(super) fn intel_logical_processor(group: u16, index: u32) -> (LogicalProcessor, bool) {
    let basic_leaf_max = cpuid(0, 0).eax;
    let apic_id = cpuid(1, 0).ebx >> 24;
    if basic_leaf_max >= 0x1F {
        for subleaf in 0..16 {
            let leaf = cpuid(0x1F, subleaf);
            match (leaf.ebx >> 24) & 0xFF {
                0 => break,
                1 => {}
                2 => {
                    let package_shift = leaf.eax & 0x1F;
                    if package_shift < 32 {
                        return (
                            LogicalProcessor {
                                group,
                                index,
                                node_id: leaf.edx >> package_shift,
                                core_id: leaf.edx,
                            },
                            true,
                        );
                    }
                }
                _ => {}
            }
        }
    }
    if basic_leaf_max >= 0x0B {
        let mut core_id = None;
        for subleaf in 0..8 {
            let leaf = cpuid(0x0B, subleaf);
            let level_type = leaf.ebx & 0xFF;
            if level_type == 0 {
                break;
            }
            if level_type == 1 {
                core_id = Some(leaf.edx);
            } else if level_type == 2 {
                if let Some(core_id) = core_id {
                    return (
                        LogicalProcessor {
                            group,
                            index,
                            node_id: leaf.edx,
                            core_id,
                        },
                        true,
                    );
                }
            }
        }
    }
    (
        LogicalProcessor {
            group,
            index,
            node_id: 0,
            core_id: apic_id,
        },
        false,
    )
}

pub(super) fn cpuid_vendor(leaf: Cpuid) -> String {
    let mut bytes = Vec::with_capacity(12);
    for value in [leaf.ebx, leaf.edx, leaf.ecx] {
        bytes.extend_from_slice(&value.to_le_bytes());
    }
    String::from_utf8_lossy(&bytes).trim().to_string()
}

pub(super) fn cpuid_brand_name() -> Option<String> {
    let maximum = __cpuid(0x8000_0000).eax;
    if maximum < 0x8000_0004 {
        return None;
    }
    let mut bytes = Vec::with_capacity(48);
    for leaf in 0x8000_0002..=0x8000_0004 {
        let value = __cpuid(leaf);
        for register in [value.eax, value.ebx, value.ecx, value.edx] {
            bytes.extend_from_slice(&register.to_le_bytes());
        }
    }
    let name = String::from_utf8_lossy(&bytes)
        .trim_matches('\0')
        .trim()
        .to_string();
    (!name.is_empty()).then_some(name)
}

pub(crate) fn cpuid(leaf: u32, subleaf: u32) -> Cpuid {
    let value = __cpuid_count(leaf, subleaf);
    Cpuid {
        eax: value.eax,
        ebx: value.ebx,
        ecx: value.ecx,
        edx: value.edx,
    }
}

impl ThreadAffinity {
    pub(crate) fn set(group: u16, index: u32) -> io::Result<Self> {
        if index >= 64 {
            return Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                "Index logického procesoru překračuje 64bitovou masku",
            ));
        }
        let affinity = GROUP_AFFINITY {
            Group: group,
            Mask: 1_usize << index,
            Reserved: [0; 3],
        };
        let mut previous = GROUP_AFFINITY::default();
        // SAFETY: Ukazatele směřují na platné struktury; pseudo-handle identifikuje aktuální vlákno.
        let result =
            unsafe { SetThreadGroupAffinity(GetCurrentThread(), &affinity, Some(&mut previous)) };
        if !result.as_bool() {
            return Err(io::Error::last_os_error());
        }
        Ok(Self {
            previous,
            _thread_affine: PhantomData,
        })
    }
}

impl Drop for ThreadAffinity {
    fn drop(&mut self) {
        // SAFETY: Předchozí affinitu vrátil SetThreadGroupAffinity pro stejné vlákno.
        let _ = unsafe { SetThreadGroupAffinity(GetCurrentThread(), &self.previous, None) };
    }
}
