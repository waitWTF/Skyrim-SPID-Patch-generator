ScriptName FormList extends Form Hidden
; STUB, NOT THE OFFICIAL SOURCE. Written for the Skyrim SPID Patch Generator from
; the public API signatures. It declares only what the SSPG_ scripts call, so they
; can be syntax-checked on any platform. Never compile release .pex files against
; these stubs: use the real Creation Kit, SKSE64 and PO3 Papyrus Extender sources.

Function AddForm(Form apForm) native
Form Function GetAt(Int aiIndex) native
Int Function GetSize() native
Bool Function HasForm(Form akForm) native
Function Revert() native
