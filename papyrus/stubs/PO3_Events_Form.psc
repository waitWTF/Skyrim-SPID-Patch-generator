ScriptName PO3_Events_Form Hidden
; STUB, NOT THE OFFICIAL SOURCE. Written for the Skyrim SPID Patch Generator from
; the public API signatures. It declares only what the SSPG_ scripts call, so they
; can be syntax-checked on any platform. Never compile release .pex files against
; these stubs: use the real Creation Kit, SKSE64 and PO3 Papyrus Extender sources.

Function RegisterForCellFullyLoaded(Form akForm) global native
Function UnregisterForCellFullyLoaded(Form akForm) global native

Event OnCellFullyLoaded(Cell akCell)
EndEvent
