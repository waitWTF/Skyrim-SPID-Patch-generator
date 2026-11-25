ScriptName SSPG_OutfitResetSpell extends ActiveMagicEffect
{Skyrim SPID Patch Generator - "Refresh outfits nearby" lesser power.

Attached to the magic effect of the lesser power. When the player casts it,
the outfit reset quest is asked to run a pass over every loaded actor. The
pass is forced, so actors that were already reset are refreshed again.

The work runs on the quest, not here, so it continues even after this short
magic effect has ended.}

SSPG_OutfitResetQuest Property ResetQuest Auto
{The outfit reset quest (SSPG_OutfitResetQuest) created by the app.}

Bool Property ShowNotification = True Auto
{Show a short on-screen message when the power is cast.}

Event OnEffectStart(Actor akTarget, Actor akCaster)
	If ResetQuest == None
		Debug.Trace("[SSPG_OutfitReset] The ResetQuest property of the lesser power is not set.")
		Return
	EndIf
	If ShowNotification
		Debug.Notification("Refreshing outfits nearby...")
	EndIf
	ResetQuest.RequestPass(True, "lesser power")
EndEvent
