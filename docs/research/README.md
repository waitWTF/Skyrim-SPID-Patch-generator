# Research (Phase 0), 2026-11-24

| File | Topic | Key takeaways |
|---|---|---|
| [00-codebase-map.md](00-codebase-map.md) | Existing app (v0.4.12, WPF) | ~10.5k lines; domain logic portable but WPF-coupled; GPL/MIT conflict; 6 bugs (incl. inverted sex check) |
| [01-spid.md](01-spid.md) | SPID 7.3.3 grammar & outfit semantics | First-wins (≥7.2), files in case-sensitive ASCII order; `c_k = p_k/(1−Σp_j)`; `!` stable chance (≥7.3), `FinalOutfit` (≥7.2); only `0xID~Plugin` FormIDs; whole-line comments only |
| [02-visibility.md](02-visibility.md) | Naked/invisible NPCs | Race coverage is the main cause; a female-only ARMA makes men invisible; a male-only ARMA is used for women too; 25-row detection/fix table; reset-script API |
| [03-mod-managers.md](03-mod-managers.md) | MO2 / Vortex / Data / Wine / Proton | Virtual Data from modlist priorities; `vortex.deployment.json`; CrossOver/Whisky/Proton paths; drive-letter translation |
| [04-npc-taxonomy.md](04-npc-taxonomy.md) | NPC categories | 92-leaf tree with verified IDs; tags vs categories; two-stage scoring; thresholds 0.75 / 0.40 |
| [05-ux-patterns.md](05-ux-patterns.md) | UX inspiration | 25 adopted patterns, 15 anti-patterns, glossary, weighted-share slider behaviour |
| [07-stack-and-platforms.md](07-stack-and-platforms.md) | Cross-platform port | Core library + Avalonia 12 + CLI; Mutagen net10; .NET 10 SDK on macOS arm64; `.pex` must be compiled on Windows |

Caveats: Nexus pages blocked automated fetches, so Nexus-specific claims come from search snippets or repo copies and are marked in each file. Items marked "verify" / "[unverified]" need checking on a real install.
