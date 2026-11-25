ScriptName Actor extends ObjectReference Hidden
; STUB, NOT THE OFFICIAL SOURCE. Written for the Skyrim SPID Patch Generator from
; the public API signatures. It declares only what the SSPG_ scripts call, so they
; can be syntax-checked on any platform. Never compile release .pex files against
; these stubs: use the real Creation Kit, SKSE64 and PO3 Papyrus Extender sources.

Function SetOutfit(Outfit akOutfit, Bool abSleepOutfit = False) native
ActorBase Function GetLeveledActorBase() native
Race Function GetRace() native
Bool Function IsDead() native
Bool Function IsChild() native
Bool Function IsCommandedActor() native
Bool Function IsPlayerTeammate() native
Bool Function IsEssential() native
Bool Function IsOnMount() native
Int Function GetFactionRank(Faction akFaction) native
Form Function GetWornForm(Int slotMask) native
Bool Function AddSpell(Spell akSpell, Bool abVerbose = True) native
Bool Function HasSpell(Form akForm) native
