# LimbLoss spec

1. Parts: ArmL, ArmR, LegL, LegR, Torso (body_top + body_bot). The head never comes off.
2. Trigger: any damage actually taken by the local player (PlayerHealth.Hurt: compare health before/after, so
   invincibility/godmode hits don't count; covers explosions, enemies, thrown physics objects; also cover the
   HurtOther path if it doesn't end in Hurt). If the player survives, roll once: chance by damage, piecewise linear
   (0,0) (10,0.10) (30,0.40) (60,0.80), capped 0.80; config multiplier. One part per hit, weighted arms/legs 22 each,
   torso 12, only among still-attached parts.
3. The part vanishes from the player's body (all clients, including its cosmetics) and becomes a networked grabbable
   physics object flung away with random impulse and spin. It should look like that player's own part (copy mesh +
   current materials/colours + cosmetics on it). Host spawns it (InstantiateRoomObject of a runtime template registered
   in MultiplayerPool.ResourceCache on every client before spawn; pass actorNumber + part in instantiationData so each
   client dresses it; singleplayer plain Instantiate). Clone the plainest vanilla valuable and make it
   NotValuableObject (no value, unbreakable), light mass, sensible box collider with PhysGrabObjectCollider. If it
   falls out of the map or gets destroyed while still needed, host respawns it next to the owner.
4. Reattach: a player holding a limb object presses E (InputKey.Interact) while the object is within ~1.5 m (config)
   of its owner's body -> it reattaches and the object is removed. Show an on-screen prompt 'E - reattach' when valid,
   and a short reason when not ('needs another player', 'torso first'). Self-reattach is allowed only when the player
   has at least one arm, at least one leg and the torso: i.e. one missing arm or one missing leg you fix yourself;
   BOTH arms, BOTH legs, or torso require another player (another player may always reattach any part). Arms/legs
   can't be attached while the torso is missing. Owner client validates the request and broadcasts the new state.
5. Effects, local to the victim:
   - one arm gone: still can grab (ArmL missing also disables flashlight; ArmR missing hides the grabber arm visual).
   - both arms gone: cannot grab or use/equip items at all, drop held object.
   - one leg gone: ~60% speed, no sprint.
   - both legs gone: crawl only, very slow, no jump, camera lowered and body visual rests on the floor.
   - torso gone: the torso comes off WITH whatever arms are still attached (those arms return when the torso is
     reattached) and any remaining legs drop as separate objects; the player is a living head on the floor: camera
     near floor level, very slow, small hop on jump, can't grab; other players see only the head on the floor.
     They remain alive and can still die/talk normally.
6. State = per-player bitmask owned by that player's client, synced by RaiseEvent (grep existing mods under
   r2modmanPlus-local\REPO\profiles for used codes; 141-149 look free). Full reset (parts restored, objects destroyed)
   on death, revive, level change, leaving. Restore every renderer/override you touched. Never leave a player stuck.
   All players need the mod.
7. Visual hiding must survive the game's per-frame animation and ApplyLocalVisibility (re-assert in a
   PlayerAvatarVisuals.LateUpdate postfix; skip menu avatars). Also handle the ragdoll/tumble state (same visuals).
8. Config: chance multiplier, reattach distance, DebugKeys Enabled=true (F6 = detach a random part from yourself;
   F4 = restore all), rebindable. Log every roll, detach, reattach, state change and any missing member/transform so
   LogOutput.log diagnoses a playtest. Install Harmony patches with the kit SafePatcher.

## Implementation notes

- State int: bits 0-4 = missing parts (ArmL 1, ArmR 2, LegL 4, LegR 8, Torso 16); bits 5-6 = arms that left with
  the torso (they are on the torso object, not separate objects).
- RaiseEvent codes: 145 state, 146 reattach request.
  State payload: [actor, state, reason, n, n * (part, px, py, pz, qx, qy, qz, qw)].
  Request payload: [ownerActor, part, holderActor, px, py, pz].
- Limb object instantiationData: [actor, part, carriedArms]. Pool path: "LimbLoss/Limb".
