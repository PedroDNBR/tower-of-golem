# Sandbox: deterministic sim + server authority + client prediction

Isolated vertical slice. Nothing here touches the live game (`Assets/_Project/Scripts`).
The point is to prove the architecture before refactoring anything real.

## Why this exists

The live game is client authoritative (`ClientNetworkTransform` `mode: 1`) plus `NetworkRigidbody`,
which makes every remote ball a **kinematic proxy**. Two players bumping each other therefore both
bounce as if the other were an immovable wall, both are authoritative over themselves, and neither ever
corrects the other. The divergence is permanent.

Determinism alone does not fix that. A collision between two bodies must be resolved by **one simulation
that owns both**. That is what `ServerSim` is.

## Layout

```
Scripts/Sim/     pure C#, no UnityEngine, no float, no PhysX  <- runs headless
Scripts/Net/     Netcode glue (RPCs, input sampling)
Scripts/View/    rendering + visual smoothing
Scripts/Tests/   in-editor runner for the same suite
```

`Scripts/Sim` deliberately has no Unity dependency so the invariants can run in a console.

## The invariants

`SimTestSuite.RunAll()` — runs headless or via `SimTestRunner` in the editor:

| Test | Why it matters |
|---|---|
| Determinism: same inputs give same state | Foundation. Without it nothing below is checkable. |
| Determinism: head-on collision | Contacts are where non-determinism shows up first. |
| Rollback + replay == straight simulation | Rewinding must not change the outcome. |
| **Zero latency causes zero corrections** | The exact bug that made two local editors flicker. |
| **Prediction reproduces the server exactly when inputs are known** | Proves prediction and the server are the *same function*. |
| Converges under 166 ms round trip | 0 late inputs, 0 mismatches, bounded resim. |
| Mirrored input produces mirrored motion | Catches sign bias in the fixed-point math. |
| Rock shoves the player harder than fire | Per-projectile bounce is data, not code. |
| Held input settles at terminal speed | A rolling sphere sheds no friction energy; only the angular cap bounds speed. |
| Releasing input bleeds speed | Without angular drag the ball coasts forever and is uncontrollable. |
| Controls match a fixed camera | W = world +Z and D = world +X from anywhere, not relative to the arena. |

## Movement frame

`SimConfig.Frame` mirrors the live `PlayerMovement.isRoundScenario` split:

| `MovementFrame` | Mirrors | Use when |
|---|---|---|
| `WorldAxis` **(default)** | `NormalMovement` | Camera is fixed. W/S = world ±Z, A/D = world ∓X, always. |
| `RadialAroundCenter` | `AroundMovement` | Camera orbits the tower; input is relative to the arena centre. |

It is `static readonly` rather than an inspector field on purpose: every peer must agree, and a value
that could differ per machine would desync silently instead of failing loudly.

## Tuning

The ball is a rolling sphere, so its top speed is not a free parameter:

```
top speed = MaxAngularSpeed * PlayerRadius     (v = w * r, rolling without slipping)
          = 7 * 0.5 = 3.5 m/s
```

`MaxAngularSpeed` is therefore the single biggest lever on how fast the ball ends up going —
`TorqueAccel` only changes how quickly it *reaches* that speed. Note the cap limits **self-propulsion
only**: it never clamps spin the body already carries, so a ram or shove can roll the ball faster than
3.5 m/s (input just cannot push past it). Clamping the raw magnitude used to drag every knockback back
to walking speed.

### Grip (`RollGrip`)

Physical contact friction can only grip as hard as gravity presses the ball down (`limit = mu * m*g*dt`),
while `TorqueAccel` is huge — so a hard reversal spins the ball faster than the ground catches and it
**peels out** (spins backwards while still sliding forward). `RollGrip` (0..1) is an arcade traction pass
that removes that leftover contact slip after physics: `0` = pure physics (slidey, peels out), `1` =
perfectly locked rolling. It only touches tangential slip while grounded, so momentum and bounces are
untouched. Default `0.5`. Guarded by `Braking rolls instead of peeling out`.

Values mirror the live project so the slice feels like the game:

| `SimConfig` | Value | Mirrors |
|---|---|---|
| `Gravity` | -9.81 | `DynamicsManager.m_Gravity` |
| `MaxAngularSpeed` | 7 | `DynamicsManager.m_DefaultMaxAngularSpeed` |
| `AngularDamping` | 0.3 | Rolling resistance — **the** deceleration knob (was 0.05, the live drag) |
| `LinearDamping` | 0 | Rigidbody `m_Drag` |
| `PlayerFriction` | 0.6 | Unity default physics material |

Two non-obvious traps, both now covered by tests:

- **Contact friction goes to zero once the ball rolls without slipping.** That is physically correct, so
  `AngularDamping` is the *only* thing that slows a free-rolling ball. Set it to 0 and releasing the
  stick does nothing at all.
- Projectile shove is best tuned as a multiple of the player's own top speed (3.5 m/s). Rock lands
  around 3x that (a real shove), fire around 0.5x (a nudge). Both fall out of
  `(1 + e) * speed / (playerInvMass + projectileInvMass)` — data, not code.

## The rules this slice enforces

1. **One clock.** The sim tick *is* the network tick. Set NetworkManager `TickRate` to 60
   (`SimConfig.TicksPerSecond`). Unity's `Fixed Timestep` is irrelevant here: no PhysX is used.
2. **One writer.** The sim is the only thing that writes state. No `NetworkTransform`,
   no `NetworkRigidbody`, no PhysX auto-step to fight with.
3. **The client leads the server.** Client sim is driven by `NetworkManager.LocalTime`, server by
   `ServerTime`. Without the lead, input for tick T arrives after the server ran T and is discarded —
   the server then simulates a different game and corrects you forever. `ServerSim.LateInputs`
   must stay 0; the runner logs loudly if it does not.
3b. **A host does not predict.** It has zero latency to itself, so it drives and renders the server
   world directly and feeds its own input straight in. Predicting a second copy would duplicate the
   work and make the rendered world wait on a snapshot from itself — which showed up as a moving
   player next to frozen enemies, since only the player was predicted locally.
4. **Compare like for like.** Reconcile the server's state at tick T against the state *this client
   predicted at T*, never against its current state.
5. **Snap the body, smooth the mesh.** `SandboxSimView` eases the visual toward the corrected sim
   position, so a correction reads as drift instead of a flicker.

## Scene setup

1. Empty scene, a `NetworkManager` with `TickRate = 60`. **This sets the game's speed**, see below.
2. A `NetworkObject` with `SandboxSimRunner` + `SandboxInputSource` + `SandboxSimView`.
3. Assign `playerPrefab` / `projectilePrefab` / `enemyPrefab` (plain spheres are fine — they are
   visual only, no colliders and no Rigidbody needed).
4. Host + client. Watch `rollbacks` / `lateInputsOnServer` in the inspector.

### Launching from the real lobby (two machines)

The runner works both from a local `StartHost` and from the Steam lobby flow
(`MultiplayerMenu` → `StartHost`/`StartClient` → `NetworkManager.SceneManager.LoadScene`). To use the lobby:

1. Add the sandbox scene to **Build Settings**.
2. Add its name to `GameSceneName` on the **`MultiplayerMenu`** component (MainMenu scene) so the lobby
   can select it.
3. `TickRate` on the NetworkManager must be **60**. The runner logs an error if it is not.

### TickRate IS the game speed — the trap that cost a week

The sim advances `1/60 s` of simulated time per network tick, so **real speed = `TickRate / 60`**. There is
no correction loop: at `TickRate = 30` the entire game runs in **slow motion at exactly half speed**, and
nothing says so — it just feels wrong in ways that invite tuning the wrong knob.

This actually happened. The sandbox scene's `LocalNetworkManager` is `TickRate = 30` while the lobby's
NetworkManager is 60, so the same build ran at half speed standalone and full speed from the lobby. The
symptoms all got misdiagnosed as feel problems:

- a 200-tick (3.33 s) attack took 6.67 real seconds — "the attack animation is too slow", worked around
  with a `playbackSpeed` bake knob;
- the ball coasted forever, because angular drag also only applied half as often per real second —
  "the ball needs more friction", worked around by raising `AngularDamping` 0.05 → 0.3 (6×).

Both were the clock, not the feel. **Watch `measuredTickRate` on the runner** — it counts real sim steps
per second and must read ~60. If it does not, fix the TickRate; never compensate by retuning feel values,
or the tuning silently bakes the bug in. The headless suite always runs a true 60 Hz, which is why it
never caught this — it cannot see the NetworkManager.

**Fixed layout, dynamic ownership.** The world always has `Max Players` player bodies. Ownership lives in a
replicated **roster** (index = slot = body slot, value = clientId or empty). A slot nobody owns is spawned
and then **deactivated** (`DeactivatePlayer`), so it exists for layout purposes but is otherwise gone: the
`!Active` guard everywhere skips it, so it does not render, collide, integrate, get sent in the snapshot,
or show up in the enemy's target search. Claiming a slot brings it back live (`RespawnPlayer`); the change
reaches other clients through the snapshot (the body simply starts being sent). So a high `Max Players` is
free to leave set — the spare slots cost nothing and no boss can lock onto a player who is not there.

> Why *deactivate* and not just *hide*: a hidden-but-simulated body is a trap. Set `Max Players` to 8 with
> two players and the six empty balls still spawn as dynamic bodies, fall off the edge of the arena (no
> ground under them), and accelerate — until they peg `RequiredSubsteps` at its max, so every tick runs 8
> substeps of full collision and the frame rate collapses (a real 80→4 fps drop). They also stayed valid
> collision and AI targets. Inactive removes all of it.

> Sizing the world by "who is connected right now" was a **race**, and it bit a real two-machine test: the
> lobby loaded the scene while only the host had connected (the client's `StartClient` runs off a 1 s
> poll), the world got one player slot, and the friend was locked out — no body, no render, **no error**.
> The layout must not depend on connection timing. A client that connects late now just claims a free
> slot; its body was there all along.

The roster is *replicated, not inferred*. A client cannot derive its own slot from its connection list —
NGO does not promise the same order on both ends, and guessing wrong means predicting somebody else's
ball. The client waits for a slot before building its predicted world; until then it does not tick, and
after 3 s of waiting it logs what is missing rather than staying silent.

### Snapshot bandwidth (why a remote client could not join)

The snapshot carries **every body's complete state** (`NetSimBody` ≈ 220 bytes each) over a **reliable**
channel. At one per tick with ~7 bodies that is ~1.6 KB × 60 = **~96 KB/s per client**. Fine on localhost,
not fine over Steam to another machine: the transport's reliable send buffer (512 KB) fills in seconds
while a client is still **loading the scene and draining nothing**, and the connection dies mid-join. The
old scene has no such stream, which is why only this one failed.

Worse, every one of those packets was thrown away — `SnapshotClientRpc` starts with `if (client == null)
return;`, and a client that has not built its world yet cannot use a snapshot at all.

Two guards:

- **Readiness gate.** A client calls `NotifyReadyServerRpc` once it has built its world; the server
  broadcasts only to those clients (`ClientRpcParams.TargetClientIds`) and skips entirely when nobody is
  ready. Watch `clientsReceivingSnapshots` on the runner — 0 with a client connected means that client
  never finished joining.
- **`Snapshot Interval`** (default 3): send every N ticks. Reconciliation never needed one per tick — the
  client rolls back to whichever tick arrives and replays forward — so this is a straight 3× saving.

Both are stopgaps for a design the README already calls naive; the real fix is input-only networking
(see Roadmap).

**Late joining works** (it claims a free slot), but it does not rewind: the newcomer's world starts from
the current snapshot rather than replaying history. If every slot is taken it gets a logged warning and no
body — raise `Max Players`.

### Player camera

Same shape as the live `PlayerCamera` (minus round-arena facing and occlusion fade). On the **player
prefab**, add a child GameObject with a `Camera` + `SandboxPlayerCamera`. When the view spawns players it
calls `Follow` on the local one (slot == `runner.LocalOwner`) and removes the camera from every other
player, so exactly one camera is live. It detaches from the ball on `Follow` so the cosmetic spin does not
rotate the view, and tracks the player's position with a fixed downward tilt (`height` / `distance` /
`tiltDown` to taste). Disable the scene's default Main Camera so only the player's renders.

### Aiming

Projectiles fire toward the **mouse**, like the live `PlayerSpell.AimToPosition`. `SandboxInputSource`
casts the cursor through the local camera and:

- **over an enemy** → locks onto that enemy's centre. The ray tests the enemy's baked hurtbox **bounding
  sphere** (the whole body volume the gizmos draw), not the small collision sphere — a boss's collision
  radius is far smaller than its visible body, so testing that alone almost always missed. A small
  `EnemyAimAssist` pad makes it forgiving. The live spell raycasts a layer holding both ground and enemies
  for the same reason;
- **otherwise** → aims at the ground point under the cursor (ray vs a horizontal plane through the player).

The result is quantised into `SimInput.AimX/AimY` (a world-XZ direction). Determinism is preserved because
the raycast is float and local-only: only the resulting **direction** crosses the wire, and the sim reads
that single field, so both peers spawn an identical shot. Aim `(0,0)` means "no aim" (no mouse / no camera
yet) and firing falls back to the steering direction, then a default heading — so nothing regresses. Needs
the player camera above (aim reads `SandboxPlayerCamera.Local`).

Shots leave from a **muzzle above the player** (`SimConfig.MuzzleHeight`, ~1.6 above the ground, mirroring
`PlayerSpell.SpellcasterHeightOffset`), not the ball's centre; gravity then arcs the horizontal shot down
into the enemy's height over a good range.

### Animation

The sim drives the Animator, never the other way round. `SandboxSimView` watches `SimBody.AttackId`
for an edge and cross-fades to the mapped state; it also feeds forward/strafe floats.

For anything to actually animate you need, on the **prefab**:
1. The real model with an `Animator` + controller (an empty prefab has nothing to play).
2. States reachable by name from `CrossFade` — mapped in the view's **Attack Animations**
   (`attackId -> stateName`, default `0 -> "Attack"`).
3. Float parameters matching **Speed/Strafe Parameter** (default `vertical` / `horizontal`, same names
   the live `AnimatorController` uses). Missing parameters are detected and skipped, not an error.

If an attack starts with no state mapped, the view logs a warning naming the attack id — the sim is
running the attack either way, since hitboxes come from the baked table, not from the animation.

**The sim is the clock, and the Animator Controller is taken out of the loop.** The Controller is a
second state machine — its own transitions, blend trees, conditions — built for the old design where the
Animator was the authority. In the new design the sim is the authority, so the two fight: force an
attack, its root motion nudges the speed parameter, and a Controller transition drags the visual back to
walk. That is the "hitbox swings while the mesh keeps walking" desync.

The fix is **`SandboxAnimationDriver`**: it plays clips directly through the Playables API, sets each
clip's time by hand (the attack's time *is* the sim frame), and nulls the Animator's controller so
nothing else writes the rig. No second state machine, so the picture cannot disagree with the hitboxes,
and rollback rewinds the animation with the gameplay.

**Setup:** put `SandboxAnimationDriver` on the same object as the Animator (the imported model). Assign:
- **Idle** and **Walk** clips (blended by speed),
- one **Attack** entry per baked attack (`attackId -> clip`).

The Animator Controller is then ignored — it can stay or be cleared. This is real setup, but it is a
flat clip list, not fragile transition wiring, and it is the only thing that makes the animation and the
hitboxes agree by construction. If the driver is absent, the view falls back to poking the Controller,
which is what desynced.

**Root motion: leave it to the sim.** The baker records the root displacement per tick and
`EvaluateAttacks` applies it, so animation-driven movement is deterministic and clients predict it. The
Animator must therefore *not* also apply root motion — two things moving one object is the "one writer"
rule broken. `SandboxSimView` forces `applyRootMotion = false` when it takes over, so this cannot be got
wrong by forgetting a checkbox.

**Rotation windows are honoured.** The `CanRotate` animation events (`intParameter` 1/0) are baked into
a per-frame flag, and the sim only turns the attacker on frames the animator allowed — so a committed
swing cannot be steered onto a player who already dodged it. Frames start allowed, matching the live
`AnimatorController.canRotate = true` default. A table baked before this existed simply allows turning
throughout.

### Seeing what the simulation actually thinks

`SandboxSimView` has a **Draw Gizmos** toggle (on by default). It draws, from the sim itself:

- body spheres (player / enemy / projectile)
- **attack hitboxes** — red and filled while dealing damage, faint grey for the rest of the sweep
- enemy facing, and the line to its current move target

The mesh shows the animation; these spheres show what gameplay is really testing against. When a bake
is wrong, this is how you see it — otherwise you are judging by feel.

> Gizmos only render with the **Gizmos toggle enabled** in the Game view toolbar (they always show in
> the Scene view). If nothing appears, that toggle is the first thing to check.

### Animation event spam

The live rig fires `EnableDamageColliders`, `CanRotate`, `ShakeCamera` and friends. In the sandbox
nothing listens, so Unity logs *"has no receiver!"* dozens of times per swing — which buries the
warnings that matter (missing Animator, unmapped attack state).

Add **`SandboxAnimationEventSink`** to the same GameObject as the Animator to absorb them. They are not
being ignored: the baker already read them at import time. Firing them at runtime would be the
animation driving gameplay, which is the thing the bake exists to prevent.

### Sandbox prefabs are not network prefabs

Do **not** register the sandbox visual prefabs in NetworkManager's Network Prefabs list. They are pure
visuals that the view instantiates locally; the sim replicates state, not GameObjects. Registering them
gets *"missing a NetworkObject component"* warnings and buys nothing.

### Damage

| Source | How it works |
|---|---|
| **Ramming** (the player is a rock) | Damage from the closing speed the solver already computes: `(closingSpeed - RamMinSpeed) * RamDamagePerSpeed`. Below `RamMinSpeed` (3 m/s) nothing happens, so drifting into an enemy is harmless. |
| **Enemy attacks** | Baked hitbox spheres deal `AttackDamage` plus knockback. |

`DamagedByMask` makes one ram land **once per tick** — contacts are solved substeps × solver-iterations
times, so without it a single hit would be charged four or more times.

This also closes the authority hole in the live game: `PlayerDealDamageOnCollision` sent a
client-computed velocity to the server (`ReportCollisionVelocityServerRpc`). Here the server derives the
impact from its own simulation, so there is nothing to forge — and no anti-cheat code to write.

**Enemy body (the hurtbox you ram and cannot roll through)** is a set of spheres baked from the prefab's
`Hitbox`-layer colliders, at three levels of fidelity chosen automatically per tick:

| When | Body used |
|---|---|
| **Attacking** (attack baked a body) | per-frame body from the attack table — follows the lunge |
| **Walking** (body baked a gait cycle) | gait poses blended by `GaitPhase` — legs move with the stride |
| **Still** / no gait | the static idle pose |

All three are deterministic: the attack frame and `GaitPhase` are both sim state. `GaitPhase` advances by
**distance walked**, not time, so the same walk is the same stride on every peer and at any frame rate —
and the walk animation is driven by the same phase (distance-matched), so mesh and hurtbox agree.

- **Bake the still + gait body:** in the Hurtbox Baker, assign the **Idle/pose clip** and the **Walk
  clip**, and pick **Gait poses** (your "3 points" = 4 here; 6 is a smooth default).
- **Bake the attack body:** the Attack Baker has **Bake body hurtbox per frame** (on by default).
- Tune the stride with `SimConfig.StrideLength` (metres per gait cycle) if the feet slide or skate.

### Spawn settings (`SandboxSimRunner`)

| Field | What it does |
|---|---|
| **Max Players** | Player slots to spawn. |
| **Enemies** | List of enemies: archetype + ground position. Defaults to a single melee — start here. |
| **Max Attackers Per Player** | How many may crowd one player before the rest are told to circle. |
| **Attack Tables** | Baked `AttackTableAsset`s; array index is the attack id. |
| **Hurtbox Sets** | Baked `HurtboxSetAsset`s; array index is the hurtbox id. Each carries its own `Stride length`. |
| **Collision Mesh** | Baked `CollisionMeshAsset` for the level. Empty = flat plane + arena cylinder. |
| **Draw Collision Gizmo** | When selected, wireframe the baked triangles to check they line up with the visible scenario. |

> Both peers must build the **same** world before tick 1, so these values have to match on host and
> client — they normally do, since both read the same scene asset. If they ever differ, the runner logs
> an error naming the cause instead of leaving you with enemies snapping around and endless corrections,
> which looks exactly like a netcode bug and is not one.

## Level collision

The sim rolls a body on real level geometry instead of one flat plane. Same impulse response as before —
the ground just is not flat any more.

**Pipeline**

1. **Bake** (`TW > Sandbox > Collision Mesh Baker`). Point it at the scenario *as it sits in the scene*
   (so its world transform and FBX import scale are baked in), read its MeshColliders (or MeshFilters),
   take every vertex to world space, convert to `Fix64` raw longs. Writes a `CollisionMeshAsset`.
2. **Load** — `SandboxSimRunner` calls `asset.ToRuntime()` once and hands the same immutable
   `CollisionMesh` to the server world and the client's predicted world. Static config, identical on
   every peer, so it never goes on the wire.
3. **Broad phase** — a uniform grid over the XZ plane. Each triangle is bucketed into the cells its
   footprint covers; a body only tests the handful under its own little box. The grid ignores Y on
   purpose (a wall is tall but thin in XZ, so it lands in one column and the narrow phase rejects it by
   height). A stamp counter dedups triangles bucketed into several cells without allocating.
4. **Narrow phase** — closest point on each candidate triangle to the sphere centre (Ericson; only dots
   and clamps, no trig). Within the radius ⇒ a contact, whose `(normal, penetration)` go straight into
   the same `ApplyStaticContact` the flat ground used.
5. **Internal edges** — a floor of many triangles shares edges; a ball rolling across a seam finds its
   closest point *on* that edge, and the raw edge-to-centre direction points sideways and snags it. The
   fix without stored adjacency: on an edge/vertex contact, if the centre is clearly in front of the
   face, push along the **face** normal (straight up on a floor); only trust the sideways direction for a
   genuine convex lip. `Shared floor edge pushes up, not sideways` guards this.
6. **Enemy grounding** — enemies are kinematic (mass 0), so contacts never move them. Instead
   `GroundKinematicBodies` snaps each enemy's foot to `Mesh.GroundHeightAt(x, z)` every tick, so they
   follow hills instead of floating at a fixed Y. This is what fixed the "feet under the floor" symptom.
7. **Jump ground-check** — `IsGrounded` used to compare the foot to the flat `y=0` plane, so on a raised
   floor the player could never jump (and a straight-down height check also misfires on slopes, where the
   ball's lowest point sits above the ground beneath it). It is now a geometric probe: a triangle within
   radius+skin whose normal tilts up past `GroundNormalMinY` (a floor or walkable slope, not a wall).
   Stateless, so server and client decide the jump identically. Guarded by `Player can jump on raised
   terrain`, `Player can jump on a slope`, `No jump while airborne`.

**Checking the bake.** Tick **Draw Collision Gizmo** on the runner and select it: the baked triangles
wireframe in the scene. If they do not sit exactly on the visible scenario, the bake used the wrong
transform — bake from the scene instance, not the raw FBX asset.

**Limits.** Broad phase is a grid, not a BVH (fine until a level is huge or very vertical). Internal
edges use the front-of-face heuristic, not stored edge adjacency (fine for coplanar floor seams; a very
sharp crease could still nick). Both are documented upgrades, not required yet.

## Known gaps — deliberately not solved yet

- **Bandwidth is naive.** Full snapshot every tick (~2.9 KB, ~174 KB/s per client), including constants
  (radius, mass, restitution) that never change after spawn.

  > **Do not fix this by quantising the state on the wire.** It is the obvious optimisation and it
  > silently destroys the exactness the whole design rests on: if the server sends a rounded position,
  > the client restores a *different* state than the server holds, its replay diverges, and it is
  > corrected forever. The tests would still pass while the game rubber-bands. Lossless only.

  The real destination is to stop sending state at all: with a deterministic sim, send the authoritative
  **input stream** (~3 KB/s for 4 players) plus a per-tick checksum for desync detection, and full state
  only on join or desync. `SimWorld.Checksum()` is already the desync detector. This depends on the AI
  being deterministic too — see below.
- ~~**Static world is analytic** (ground plane + arena cylinder).~~ Solved for terrain: the level is
  baked to a fixed-point triangle soup (`CollisionMesh`) and a body rolls on real geometry — slopes,
  steps, walls. See **Level collision** below. Broad phase is a uniform XZ grid (a BVH is a later
  upgrade if a level ever needs it); internal edges use a normal heuristic, not stored adjacency (also
  a later upgrade). Six tests guard it, from *Ball rests on a raised mesh floor* to
  *Shared floor edge pushes up, not sideways*.
- ~~**Discrete collision / tunnelling.**~~ Solved by substepping. The live prefabs are fast — fireball
  speed 30, thrown sword 75 — so at 60 Hz the sword covers 1.25 m per tick against a 0.25 m radius and
  a single step would teleport it clean through a player. `SimWorld.RequiredSubsteps()` derives the
  substep count from the fastest body (identical on every peer, so it cannot desync) and keeps each
  step under half the smallest radius. The CPU headroom pays for it easily.

  Two tests guard it: `Substep budget covers every configured speed` (arithmetic) and
  `A 75 m/s sword cannot pass through a player` (the actual behaviour).

- ~~**NGO codegen is unverified.**~~ Ran host + client in the editor; movement replicated correctly.

- **Enemies** — decide/execute split, sim side done and tested.

  ### How the enemy AI works

  The old project had a class per enemy (Melee, Ranged, Dog, Citizen) each driving a `NavMeshAgent`
  directly — which cannot be predicted by clients. The new split:

  | Half | Where | Deterministic? | Status |
  |---|---|---|---|
  | **Decide** — `EnemyBrain` state machine emits an `EnemyIntent` | `Scripts/Sim` (server-only) | no (output is replicated) | tested |
  | **Execute** — `SimWorld.ExecuteEnemyLocomotion` steers to the intent | `Scripts/Sim` | **yes** | tested |
  | Crowd control — `EnemyDirector` caps chasers, sends overflow to circle (old `AICommander`) | `Scripts/Sim` (server-only) | no | tested |

  The brain reads the (deterministic) sim and produces an intent: *move here, face there, start attack
  A*. The intent updates held body state (`MoveTarget`, `FaceTarget`), which the sim executes every
  tick. Movement is held and safe to reapply; the attack trigger is an edge that fires once, cleared on
  a repeated intent — the same rule player Jump/Dash/Fire already use.

  Because motion is deterministic and driven by held state, a client steers an enemy the same way the
  server does, from the last `MoveTarget` it received. The tradeoff stands: the client is ~1 RTT behind
  on *decisions* and corrected on rollback — transient, not permanent.

  The four families are now data (`EnemyArchetype.Melee/Dog/Ranged/Citizen`), not subclasses. A citizen
  flees when `OnDamaged()` is called; a melee backs off when too close; ranged keeps its distance.

  ### Where things are drawn

  A character prefab is pivoted at its **feet**, but `SimBody.Position` is the collision sphere's
  **centre**, one radius up. So enemies are rendered at the foot point — the same ground-referenced
  origin the bakers record from. Drawing them at the body centre floats the whole boss one radius into
  the air, which looks exactly like "the hitboxes are sunk into the floor" when the mesh is the thing in
  the wrong place. A rolling ball is pivoted at its centre and stays on the body position.

  **To make enemies attack:** bake an attack (see above), drop the `AttackTableAsset` into the
  `SandboxSimRunner`'s *Attack tables* array — array index is the attack id — and the Melee/Dog
  archetypes (which use `AttackId = 0`) will swing when in range. With no table wired they just chase,
  which is safe.

  **Still using a straight-line chase, not `NavMesh`.** Fine for the open arena. Real levels with
  obstacles need pathfinding on the server emitting the *waypoint* as the intent's `MoveTarget`; the
  deterministic steering underneath does not change.

- **Animation-driven attack colliders** — sim side done and tested, baker written but **unrun**.

  ### How the attack bake works

  Animation is not deterministic (blending, root motion, float time), so gameplay never reads a bone.
  Instead a hitbox is frame data: `attack A, tick 12 -> sphere at local offset X, radius R`.

  | Piece | Where | Status |
  |---|---|---|
  | `AttackTable` / `AttackLibrary` | `Scripts/Sim` | tested |
  | `FixBasis` (rotation with no trig) | `Scripts/Sim` | tested |
  | `SimWorld.StartAttack` / `EvaluateAttacks` | `Scripts/Sim` | tested |
  | `AttackTableAsset` (the baked asset) | `Scripts/Net` | compiles only |
  | `AttackBaker` (editor window) | `Editor` | **compiles only — never run** |

  **Usage:** `TW > Sandbox > Attack Baker`. Point it at the boss prefab and an attack clip, press Bake.
  It samples the clip at `SimConfig.TicksPerSecond` via `AnimationMode.SampleAnimationClip` (the same
  API the Animation window uses to preview), records each damage collider's position relative to the
  rig root, and writes an `AttackTableAsset` of Fix64 raw longs.

  **It reuses what you already authored:** the live/dead window per hitbox comes straight from the
  clip's existing animation events (`EnableDamageColliders` / `DisableDamageColliders` plus their
  comma-separated `stringParameter`), and the collider list comes from `EnemyAttackEnableColliders`.
  Nothing to re-author.

  **Three things worth knowing:**
  - *The sim is sphere-only.* Each box/capsule blade is approximated by N spheres along its longest
    axis (`spheresPerCollider`). That is what fighting games do anyway, and it is cheaper than a box test.
  - *Rotation must never use an angle.* `SimBody.Facing` is a unit vector, and `FixBasis` builds
    `right` from it for free. Rotating by an angle would drag in sin/cos, which IEEE does not specify —
    the same attack would land differently per platform. Turning uses nlerp, not Slerp, for the same
    reason.
  - *Root motion is baked too*, in local space, so animation-driven movement stays deterministic and
    the client predicts it.

  **Rig type does not matter.** `SampleAnimationClip` poses humanoid (retargeted) and generic/legacy
  (direct) rigs alike, and the baker only ever reads world positions, so the boss (humanoid) and the
  dog (generic) bake the same way. The prefab's Animator does need a valid Avatar for humanoid clips —
  which it already has if the attack plays.

  **Reference frame (this bit is easy to get wrong, and I did at first).** Offsets are baked in world
  metres, from the rig's foot on the ground, de-rotated by yaw only:
  - **Yaw only, not the full transform** — an imported FBX humanoid usually carries scale in its
    hierarchy, and `InverseTransformPoint` would silently divide every offset by it.
  - **Radius uses `lossyScale`** — the collider's local size ignores the scale of the bone it hangs on.
  - **Height is absolute to the ground**, and the sim places hitboxes from the enemy's *foot point*
    (`body.Position` is the sphere centre, one radius up), so it does not matter whether the rig root
    sits at the feet or the hips.

  > **Re-bake any attack made before this.** The reference frame changed, so old assets place hitboxes
  > in the wrong spot.

  ### Checking a bake in isolation

  Drop **`AttackTablePreview`** on the prefab, assign the baked asset, and scrub **Frame**. It draws the
  baked spheres in the Scene view at edit time — no play mode, no networking, no facing. Open the
  Animation window and scrub the same clip to the matching time: the red spheres should track the weapon
  through the swing. This separates "is the bake right" from "is the runtime placement right", which is
  the only way to debug it without guessing.

- ~~**Sticky projectiles**~~ (thrown sword lodging in a player) — done. Not a special case: plain body
  state (`Sticky`, `AttachedTo`, `AttachOffset`, `AttachTicksLeft`) inside the sim. Because rollback
  restores the whole body array and the checksum covers those fields, a mispredicted stick unsticks
  itself for free, with no bespoke reconciliation. This is the kind of thing that is impossible while
  two machines each own their own truth.

## Next steps, in order

1. ~~**Level geometry**~~ — done. Fixed-point triangle soup (`CollisionMesh`) + XZ-grid broad phase +
   sphere-vs-triangle with a front-of-face internal-edge heuristic. Six headless tests. Remaining
   upgrades if a real level demands them: a BVH (for huge/vertical meshes) and stored edge adjacency
   (for sharp creases). See **Level collision**.
2. **Boss attacks as baked hitbox tables** — see above. Unlocks client-side prediction of boss attacks.
3. **Enemy waypoints as inputs** — unlocks both enemy prediction and input-only networking.
4. **Input-only networking** — depends on 2 and 3. ~174 KB/s to ~3 KB/s.
5. **Migrate the live game**, one system at a time. `PlayerDealDamageOnCollision` disappears entirely
   once the sim is authoritative: the server already knows the impact velocity.
