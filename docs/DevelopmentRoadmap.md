# Development roadmap

Ordering is provisional and may be adjusted autonomously according to dependencies. Establish independently useful validated increments, not rigid waterfall. Gates are provisional until human acceptance.

| Package | Deliverable |
|---|---|
| WP00 | Detailed contracts, references, driver/firmware compatibility investigation, qualification plan |
| WP01 | Physical memory, CPU architectural state |
| WP02 | Decoder, operands and addressing |
| WP03 | Scalar arithmetic and logical instructions |
| WP04 | Real mode, segmentation, control transfer |
| WP05 | Protected mode, descriptors, privilege |
| WP06 | Paging, PSE, PAE |
| WP07 | Interrupts, exceptions, tasks, system instructions |
| WP08 | x87 |
| WP09 | Essential motherboard devices and scheduler |
| WP10 | Direct Linux loader and serial CLI |
| WP11 | Stage 1 qualification gate |
| WP12 | ATA PIO and disk backend |
| WP13 | SD-BIOS and cold boot |
| WP14 | Selected Ethernet controller and host backends |
| WP15 | Debian integration |
| WP16 | Stage 2 qualification and owner handoff |

Suggested organization: `src/Turtel.X86/`, `src/SDX86.Core/`, `src/SDX86.Boot/`, `src/SDX86.Cli/`, `firmware/SD-BIOS/`, `tests/`, `tools/`, `fixtures/`, `docs/`. Establish actual solution and projects as appropriate; no empty framework mandated. Pin .NET 10 SDK and test/tool dependencies. Keep firmware build independent. Use ordinary .NET build/test/publish workflows and documented host prerequisites.

G0: detailed scope/architecture and validation plan, independently researched, uncertainties classified. G1: all Stage 1 criteria provisionally qualified. G2: all Stage 2 criteria provisionally qualified, regression and host matrix, owner handoff. Codex may pass provisional gates on evidence, not waive requirements. Human source review and formal publication remain owner decisions. Stage 3/4 require new assignments.
