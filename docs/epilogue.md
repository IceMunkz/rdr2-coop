# The epilogue: a host playing John, a guest playing Arthur

Story co-op puts a guest into the host's story with the game's own menu-less restore (`src/Mod/HostWorld.cs`): the
host's save globals go into the guest's restore slot, with the guest's own slots kept (`WorldLayout.Own`: cash,
honor, horse, outfits, items). The player character itself (`Global_79`, the "model" of a world transfer) is not one
of the guest's own slots: it is the host's.

So when the host plays John (the epilogue) and the guest's save is Arthur's, or the other way round, a join would
give the guest one of two mixes:

| Mix | What the guest's game would get | Why it isn't done |
|---|---|---|
| The host's character (John) with the guest's own slots | John's world, John as the player, Arthur's outfits, horse and items | Outfits are per model: Arthur's clothes on John's model are the kind of mismatch that ends in a crash or an invisible player. The restore has only ever been proven with the same character on both sides. |
| The guest's character (Arthur) in the host's world | Beecher's Hope, John's missions and camp scripts, with Arthur as the player | The epilogue's scripts check who the player is all through; nobody knows what they do with Arthur, and a stuck mission or a crash is likely. |

Neither can be tried from here, and the restore that takes the guest back to their own story would have to switch the
character back too. A guest stuck as John with their saves guarded is a worse outcome than not joining. **So the mod
refuses the host's story when the characters differ**, and says so plainly:

> Co-op: Sam plays John (the epilogue) and you play Arthur, so you keep your own story. You still play together:
> Sam's fast travel, cutscenes and missions take you along. To share their story, load a save with the same character.

What the guest keeps: everything story co-op does that doesn't need the host's story in their game. The 300 m leash,
being taken along through the host's fast travel, sleep, cutscenes (black screen or played in their game), loading
screens and missions, the seat in the host's wagon or train, the copies of the host's NPCs. Their own story's world
state (camp, chapter, map) is their own.

What the mod does since `story-gaps`:

- the refusal comes on the first piece of the host's world, not after the whole transfer, and the line says who plays
  whom and that the guest is still taken along (before: "plays a different character, so you stay in your own story
  for now");
- a host whose story reaches the epilogue while a guest is in it (their stream changes `Global_79`) no longer writes
  John's world into an Arthur game live: the guest's own story comes back, with the same line;
- a host who later loads a save with the guest's character (their ped model changes) is asked again by itself; before,
  one refusal switched the host's story off for the rest of the session.

## Options for later (each needs an in-game test first)

1. **Both play John.** A guest with an epilogue save of their own (John) joins a John host like any other: the
   refusal only fires when the characters differ (not tried in game yet). The cheapest way to play the epilogue
   together.
2. **A stand-in model for the guest.** Keep the guest in their own story but have partners see them as someone from
   the epilogue (`AppearAs=` in `RDR2Coop.ini`, e.g. `CS_charlessmith`). Only what partners see changes;
   no world swap. Safe, but the guest's own world is still Arthur's.
3. **The host's whole player for the guest.** Take the host's own slots too (outfits, horse, items: a second John),
   so nothing of Arthur meets John's model. The restore would have to switch the player model and the way back would
   have to switch it again. Needs a test with saves backed up by hand; the risk is a crash or a guest stuck as John.
4. **Arthur in the epilogue.** Keep `Global_79` as the guest's own. Most likely to break the epilogue's scripts; not
   recommended.
