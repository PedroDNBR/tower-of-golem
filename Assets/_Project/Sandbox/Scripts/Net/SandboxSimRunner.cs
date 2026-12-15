using System.Collections.Generic;
using TW.Sandbox.Sim;
using TW.Sandbox.View;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TW.Sandbox.Net
{
    /// <summary>
    /// Drives the deterministic sim over Netcode. Deliberately uses no PhysX, no NetworkTransform and no
    /// NetworkRigidbody: the sim is the only writer of state and the network tick is the only clock, so
    /// there is nothing left to fight over the same transform.
    ///
    /// Put this on a NetworkObject in the sandbox scene. Set NetworkManager TickRate to
    /// SimConfig.TicksPerSecond (60).
    /// </summary>
    public class SandboxSimRunner : NetworkBehaviour
    {
        [Header("Players")]
        [Tooltip("Player slots the world always has. This is the world LAYOUT and must not depend on who " +
                 "happens to be connected: a client that connects a moment later would otherwise get a " +
                 "different world, or no body at all. Unclaimed slots simply have no owner and are hidden.")]
        [SerializeField, Range(1, 8)] private int maxPlayers = 2;


        [Header("Enemies")]
        [Tooltip("Enemies to spawn at startup, in order. Start with one while testing.")]
        [SerializeField]
        private EnemySpawnConfig[] enemies =
        {
            new EnemySpawnConfig { kind = EnemyArchetypeKind.Melee, position = new Vector2(0f, 8f) },
        };

        [Tooltip("How many enemies may crowd one player before the rest are told to circle.")]
        [SerializeField, Range(1, 8)] private int maxAttackersPerPlayer = 4;

        [Header("Baked attacks")]
        [Tooltip("Attack tables baked by TW > Sandbox > Attack Baker.\n" +
                 "THE ARRAY INDEX IS THE ATTACK ID: element 0 is attack 0, which is what the Melee and " +
                 "Dog archetypes use (EnemyArchetype.AttackId). Each asset carries its own Animator " +
                 "state name, so there is nothing else to wire up.")]
        [SerializeField] private AttackTableAsset[] attackTables;

        [Header("Baked bodies")]
        [Tooltip("Enemy body shapes baked by TW > Sandbox > Hurtbox Baker. Array index is the hurtbox id, " +
                 "referenced per enemy in the Enemies list. Leave empty to use a single sphere.")]
        [SerializeField] private HurtboxSetAsset[] hurtboxSets;

        [Header("Level")]
        [Tooltip("Scenario collision geometry baked by TW > Sandbox > Collision Mesh Baker. Leave empty to " +
                 "fall back to the flat plane + round arena wall.")]
        [SerializeField] private CollisionMeshAsset collisionMesh;

        [Tooltip("Per-kind projectile configs: collision size, speed, damage, lifetime AND the prefab that " +
                 "draws it, authored together so gameplay and the picture cannot drift apart. Any kind " +
                 "left out keeps the sim's built-in defaults.")]
        [SerializeField] private ProjectileConfigAsset[] projectileConfigs;

        [Tooltip("Draw the baked collision triangles when this object is selected, to check the sim's " +
                 "geometry lines up with the visible scenario. Can be heavy on a large mesh.")]
        [SerializeField] private bool drawCollisionGizmo;

        [Header("Bandwidth")]
        [Tooltip("Full-snapshot ANCHOR interval, in ticks. Since Commit 3 the server also sends tiny input " +
                 "frames EVERY tick (the exact inputs each player used), and the client reconciles from " +
                 "those; the full snapshot (~220 bytes/body, RELIABLE) is now just a rare drift anchor + " +
                 "late-joiner bootstrap. So raise this well above the old value of 3 to actually cut " +
                 "bandwidth (input frames carry the fine correction between anchors): ~12-20 is a good " +
                 "range. Higher = less bandwidth but a bigger resim burst per input correction (the client " +
                 "replays from the last anchor), so watch 'resimulated ticks' and the frame rate as you " +
                 "raise it. Too low and you are paying for both a snapshot AND input frames every few ticks.")]
        [SerializeField, Range(1, 60)] private int snapshotInterval = 12;

        [Header("Timing")]
        [Tooltip("How many ticks the client runs AHEAD of the server. The client must lead, or the input " +
                 "it sends for tick T reaches the server after T already ran and is discarded as late - " +
                 "which reads as 'the client cannot move' while the server rubber-bands it. This lead is " +
                 "the jitter buffer: it must exceed the one-way latency in ticks. ~6 (100 ms) is plenty on " +
                 "a LAN; raise it for a laggy connection. Watch 'client lead ticks' - it should sit near " +
                 "this and stay positive.")]
        [SerializeField, Range(1, 20)] private int inputLeadTicks = 6;

        /// <summary>Animator state for an attack, taken from the baked asset. Null when unmapped.</summary>
        public string AttackStateName(int attackId) => TableAsset(attackId)?.ResolveStateName();

        /// <summary>Baked length of an attack in ticks; lets the view map a sim frame onto clip time.</summary>
        public int AttackFrameCount(int attackId) => TableAsset(attackId)?.FrameCount ?? 0;

        public float AttackBlendTime(int attackId) => TableAsset(attackId)?.blendTime ?? 0.05f;

        /// <summary>The clip an attack was baked from (for view-side event replay), and whether it plays backwards.</summary>
        public AnimationClip AttackSourceClip(int attackId, out bool reversed)
        {
            AttackTableAsset table = TableAsset(attackId);
            reversed = table != null && table.reversed;
            return table != null ? table.sourceClip : null;
        }

        private AttackTableAsset TableAsset(int attackId)
        {
            AttackTableAsset[] tables = EffectiveAttackTables;
            return attackId >= 0 && attackId < tables.Length ? tables[attackId] : null;
        }

        private AttackTableAsset[] effectiveAttackTables;

        /// <summary>
        /// The attack library as the sim sees it: the Attack Tables list, then every table an enemy's moveset
        /// uses that the list does not already hold, in spawn order. An attack's id is its index here. The
        /// order depends only on serialized config, so every peer derives the same ids, and a moveset never
        /// needs its attacks hand-copied into the runner's list.
        /// </summary>
        public AttackTableAsset[] EffectiveAttackTables
        {
            get
            {
                if (effectiveAttackTables != null) return effectiveAttackTables;

                var list = new System.Collections.Generic.List<AttackTableAsset>(attackTables ?? new AttackTableAsset[0]);
                void Include(AttackTableAsset table)
                {
                    if (table != null && !list.Contains(table)) list.Add(table);
                }

                if (enemies != null)
                {
                    foreach (EnemySpawnConfig enemy in enemies)
                    {
                        if (enemy.moveset == null) continue;
                        foreach (EnemyMovesetAsset.Move move in enemy.moveset.moves) Include(move.attack);
                        Include(enemy.moveset.recoverWeapon);
                    }
                }

                effectiveAttackTables = list.ToArray();
                return effectiveAttackTables;
            }
        }

        /// <summary>Attack clips for a Playables driver whose prefab lists none: id, clip and direction per table.</summary>
        public AttackClip[] BuildAttackClips()
        {
            AttackTableAsset[] tables = EffectiveAttackTables;
            var clips = new System.Collections.Generic.List<AttackClip>(tables.Length);
            for (int i = 0; i < tables.Length; i++)
            {
                if (tables[i] == null || tables[i].sourceClip == null) continue;
                clips.Add(new AttackClip { attackId = i, clip = tables[i].sourceClip, reversed = tables[i].reversed });
            }
            return clips.ToArray();
        }

        public int MaxPlayers => Mathf.Max(1, maxPlayers);

        /// <summary>
        /// Who owns which slot, decided by the SERVER and replicated: index is the slot (and so the body
        /// slot), value is that owner's clientId or <see cref="NoOwner"/>. A client cannot work this out
        /// from its own connection list - NGO does not promise the same order on both ends, and guessing
        /// wrong means predicting somebody else's ball - so the mapping is sent rather than inferred.
        ///
        /// Always <see cref="MaxPlayers"/> long. Ownership changes as people come and go; the LAYOUT never
        /// does. Sizing the world by "who is connected right now" was a race: a client that connected a
        /// moment after the scene loaded got locked out with no body and no error.
        ///
        /// Allocated in Awake, NOT in a field initializer: a NetworkList wraps a native container, and a
        /// field initializer runs in the constructor - which the editor also invokes for throwaway
        /// instances when opening the scene or reloading the domain. Those never receive OnDestroy, so
        /// their native allocation is reported as a leak. Awake runs only for a real, live object, whose
        /// OnDestroy (NGO disposes NetworkVariables there) cleans it up.
        /// </summary>
        private NetworkList<ulong> roster;

        private void Awake() => roster = new NetworkList<ulong>();

        private void Update()
        {
            // F8 dumps the whole readout as one copyable console line - handier than the inspector, and
            // handier than hunting for the component's context menu. Works in host and client alike.
            if (Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame) LogStats();
        }

        /// <summary>An empty slot: the body exists, nobody drives it.</summary>
        private const ulong NoOwner = ulong.MaxValue;

        /// <summary>
        /// Player bodies in the world. Fixed, so every peer builds the same layout no matter when it
        /// joined - the one thing the whole simulation assumes.
        /// </summary>
        public int PlayerSlots => MaxPlayers;

        /// <summary>Owner slot for a client, or -1 if it is not in the roster (late joiner / spectator).</summary>
        private int OwnerOf(ulong clientId)
        {
            for (int i = 0; i < roster.Count; i++)
                if (roster[i] == clientId) return i;

            return -1;
        }

        [Header("Debug readout")]
        public int lastConfirmedTick = -1;
        public int rollbacks;
        public int resimulatedTicks;

        [Tooltip("Client only: input-frame corrections (a mispredicted remote input, replayed from the last " +
                 "anchor with the exact inputs). This does the work rollbacks used to. If 'resimulated ticks' " +
                 "is exploding, this is why - each correction replays from the anchor, so watch it against " +
                 "the anchor interval (snapshotInterval).")]
        public int inputCorrections;

        public int lateInputsOnServer;

        [Tooltip("Snapshots this peer received. Stuck at 0 on a remote client means the snapshot RPC " +
                 "is not being delivered - look there before suspecting the simulation.")]
        public int snapshotsReceived;

        [Tooltip("Client only: how far the client's sim tick leads the server's. MUST be positive and near " +
                 "'Input Lead Ticks'. Zero or negative means the client is NOT leading, so every input it " +
                 "sends lands late and the server rubber-bands it - the classic 'client can't move'. If it " +
                 "starts right but erodes, the client is dropping frames (check 'measured tick rate').")]
        public int clientLeadTicks;

        [Tooltip("Sim steps actually run per real second. This MUST read ~60. The sim advances 1/60 s per " +
                 "tick, so the game's real speed is exactly this / 60: at 30 everything runs at HALF " +
                 "speed (attacks drag, the ball never stops), at 120 at double. If it is not 60, fix the " +
                 "NetworkManager TickRate - do not compensate by retuning the feel values.")]
        public float measuredTickRate;

        [Tooltip("Server only: remote clients that reported a built world and are being sent snapshots. " +
                 "Stuck at 0 with a client connected means that client never finished joining - look at " +
                 "the roster reaching it, not at the simulation.")]
        public int clientsReceivingSnapshots;

        [Tooltip("Enemies the server brain is currently driving. 0 means the director has no bodies.")]
        public int enemiesDriven;

        [Tooltip("How many enemies are mid-attack right now. If this sticks near enemiesDriven, an attack " +
                 "is looping - check that the attack clip is not longer than the archetype's cooldown.")]
        public int enemiesAttacking;

        private int localOwner = -1;

        /// <summary>Owner id of the player on this machine, or -1 until the roster arrives. Players spawn in
        /// body slot == owner, so this is also the local player's body slot - which is how the view knows
        /// whose camera to switch on. Always resolved before a world exists, so the view never reads -1.</summary>
        public int LocalOwner => localOwner;

        /// <summary>Authoritative sim; server only.</summary>
        private ServerSim server;

        /// <summary>Server-only enemy AI. Its decisions reach clients through the replicated sim state.</summary>
        private EnemyDirector director;

        /// <summary>Predicted sim; every client including the host's own view.</summary>
        private PredictionClient client;

        private ISandboxInputSource inputSource;

        private int ticksSinceSample;
        private float tickRateSampledAt;

        private float waitingSinceTime = -1f;
        private bool waitWarningLogged;

        /// <summary>
        /// Clients that have built a world and can actually USE a snapshot. Server only. Before this
        /// existed the server broadcast full state to everyone from its first tick, including clients
        /// still loading the scene - who threw every packet away (see the null check in SnapshotClientRpc)
        /// while it piled up in the transport's reliable send buffer and killed the join.
        /// </summary>
        private readonly HashSet<ulong> readyClients = new HashSet<ulong>();

        private ulong[] readyTargets;
        private bool readyTargetsDirty = true;

        // Kept so the client can build its world later, once the roster has replicated.
        /// <summary>
        /// Prefab per projectile kind, from the same assets the simulation's sizes came from - so the model
        /// the view draws and the shape gameplay collides with are two halves of one authored thing.
        /// </summary>
        private static GameObject[] BuildProjectilePrefabs(ProjectileConfigAsset[] assets)
        {
            var prefabs = new GameObject[3];
            if (assets == null) return prefabs;

            foreach (ProjectileConfigAsset asset in assets)
            {
                if (asset == null || asset.prefab == null) continue;

                int index = (int)asset.kind;
                if (index >= 0 && index < prefabs.Length) prefabs[index] = asset.prefab;
            }

            return prefabs;
        }

        /// <summary>The model for this projectile kind, or null to fall back to the view's own default.</summary>
        public GameObject ProjectilePrefabFor(ProjectileKind kind)
        {
            int index = (int)kind;
            return projectilePrefabs != null && index >= 0 && index < projectilePrefabs.Length
                ? projectilePrefabs[index]
                : null;
        }

        /// <summary>
        /// How far back from the simulated TIP this projectile's model has to be drawn - the very same
        /// blade length gameplay uses, which is the point: one number, so they cannot disagree.
        /// </summary>
        public float ProjectileTipOffset(ProjectileKind kind) =>
            (projectiles ?? ProjectileLibrary.Default).Get(kind).BladeLength.ToFloat();

        private AttackLibrary attacks;
        private HurtboxLibrary hurtboxes;
        private ProjectileLibrary projectiles;
        private GameObject[] projectilePrefabs;
        private CollisionMesh mesh;

        /// <summary>
        /// The server's world when we are the server. A host has zero latency to itself, so predicting
        /// a second copy of the world would only duplicate work and leave the rendered world waiting on
        /// a snapshot from itself - which is what made enemies look frozen while the player moved.
        /// </summary>
        public SimWorld ViewWorld => IsServer ? server?.World : client?.World;

        /// <summary>True when this peer predicts locally: a client that is not also the server.</summary>
        private bool PredictsLocally => IsClient && !IsServer;

        private bool layoutMismatchReported;

        /// <summary>
        /// Order-sensitive hash of the spawn layout. The whole sim assumes both peers built the same
        /// world before tick 1; if they did not, this makes it a logged error instead of an unexplained
        /// rollback storm.
        /// </summary>
        private int LayoutFingerprint()
        {
            int hash = 17 * 31 + PlayerSlots;

            if (enemies != null)
            {
                foreach (EnemySpawnConfig enemy in enemies)
                    hash = hash * 31 + enemy.Fingerprint();
            }

            return hash;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            inputSource = GetComponent<ISandboxInputSource>() ?? new NullInputSource();

            attacks = AttackTableAsset.BuildLibrary(EffectiveAttackTables);
            hurtboxes = HurtboxSetAsset.BuildLibrary(hurtboxSets);
            projectiles = ProjectileConfigAsset.BuildLibrary(projectileConfigs);
            projectilePrefabs = BuildProjectilePrefabs(projectileConfigs);

            // Built once and shared: it is immutable, read-only, and identical on every peer, so the
            // server and the client's predicted world roll on the very same triangles.
            mesh = collisionMesh != null ? collisionMesh.ToRuntime() : null;

            WarnOnWrongTickRate();

            if (IsServer)
            {
                SeedRoster();
                localOwner = OwnerOf(NetworkManager.LocalClientId);

                SimWorld world = BuildWorld();
                world.Tick = NetworkManager.ServerTime.Tick;

                server = new ServerSim(world, PlayerSlots);
                director = BuildDirector(world);

                NetworkManager.OnClientConnectedCallback += ClaimSlot;
                NetworkManager.OnClientDisconnectCallback += OnClientLeft;
            }

            if (PredictsLocally)
            {
                // The roster is normally already here (it ships with the spawn), but a client must never
                // build a world on a guess: wait for it, then build exactly once.
                roster.OnListChanged += OnRosterChanged;
                TryBuildClientWorld();
            }

            NetworkManager.NetworkTickSystem.Tick += OnTick;
        }

        public override void OnNetworkDespawn()
        {
            NetworkManager.NetworkTickSystem.Tick -= OnTick;
            roster.OnListChanged -= OnRosterChanged;

            if (IsServer)
            {
                NetworkManager.OnClientConnectedCallback -= ClaimSlot;
                NetworkManager.OnClientDisconnectCallback -= OnClientLeft;
            }

            base.OnNetworkDespawn();
        }

        private void OnRosterChanged(NetworkListEvent<ulong> _) => TryBuildClientWorld();

        /// <summary>
        /// Opens every slot, then hands one to each client already connected. Sorted so the assignment
        /// depends on WHO is here, not on the order NGO happened to report them.
        /// </summary>
        private void SeedRoster()
        {
            roster.Clear();
            for (int i = 0; i < MaxPlayers; i++) roster.Add(NoOwner);

            var ids = new List<ulong>(NetworkManager.ConnectedClientsIds);
            ids.Sort();

            foreach (ulong id in ids) ClaimSlot(id);
        }

        /// <summary>
        /// Gives a client the first free slot. Called for everyone already connected when the scene loads
        /// AND for anyone who arrives later, so joining a moment late costs you nothing - the body was
        /// always there waiting, it just had no owner.
        /// </summary>
        private void ClaimSlot(ulong clientId)
        {
            if (OwnerOf(clientId) >= 0) return;

            for (int slot = 0; slot < roster.Count; slot++)
            {
                if (roster[slot] != NoOwner) continue;

                roster[slot] = clientId;
                // Bring the slot into the sim as a fresh player. Only needed for a LATE joiner - at scene
                // load the world is built after the roster, so BuildWorld already left owned slots active.
                // The activation ships to clients in the snapshot (the body simply starts being sent).
                server?.World.RespawnPlayer(slot, PlayerSpawn(slot));
                return;
            }

            Debug.LogWarning(
                $"[Sandbox] Client {clientId} connected but all {MaxPlayers} player slots are taken, so it " +
                "has no body. Raise 'Max Players' on SandboxSimRunner.", this);
        }

        /// <summary>Frees the slot so somebody else (or a reconnect) can take it, and drops its body.</summary>
        private void ReleaseSlot(ulong clientId)
        {
            int slot = OwnerOf(clientId);
            if (slot < 0) return;

            roster[slot] = NoOwner;
            server?.World.DeactivatePlayer(slot);
        }

        /// <summary>
        /// Builds the predicted world once this client knows which body is its own. Called on spawn and
        /// again whenever the roster replicates, so it does not matter which of the two arrives first.
        /// </summary>
        private void TryBuildClientWorld()
        {
            if (client != null || roster.Count == 0) return;

            int owner = OwnerOf(NetworkManager.LocalClientId);
            if (owner < 0) return; // in the scene but not in the roster: nothing to predict

            // Wait for the network clock to sync before fixing the client's tick base. Right after connect
            // ServerTime.Tick is still 0 while the server may be hundreds of ticks in; building then would
            // start the client that far BEHIND, and it never catches up - every input lands late forever.
            // ServerTime.Tick > 0 means the first time-sync has landed. (This is exactly the bug that made
            // a joined client unable to move: it built off LocalTime.Tick, which was 0 pre-sync.)
            if (NetworkManager.ServerTime.Tick <= 0) return;

            localOwner = owner;

            SimWorld world = BuildWorld();

            // Start already leading, so the first ClientTick has almost nothing to catch up. The tick then
            // tracks TargetTick every frame (see ClientTick), which is what actually keeps the lead.
            world.Tick = TargetTick();

            // The client runs its OWN copy of the enemy brain now (Commit 2): enemies are predicted and
            // rolled back like everything else, instead of coasting on the last snapshot's MoveTarget.
            // BuildDirector gives it the same seed + spawn config as the server's director, and the enemy
            // RNG lives in the synced world, so the two intent streams stay together across reconciliation.
            // The snapshot stays lossless anyway - it is what re-anchors the AI state after a mismatch.
            client = new PredictionClient(world, owner, PlayerSlots, BuildDirector(world));

            // Only now can a snapshot be applied, so only now should the server spend bandwidth on us.
            NotifyReadyServerRpc();
        }

        /// <summary>Tells the server this client has a world and can consume snapshots.</summary>
        [ServerRpc(RequireOwnership = false)]
        private void NotifyReadyServerRpc(ServerRpcParams rpcParams = default)
        {
            if (readyClients.Add(rpcParams.Receive.SenderClientId)) readyTargetsDirty = true;
            clientsReceivingSnapshots = readyClients.Count;
        }

        private void OnClientLeft(ulong clientId)
        {
            ReleaseSlot(clientId);

            if (readyClients.Remove(clientId)) readyTargetsDirty = true;
            clientsReceivingSnapshots = readyClients.Count;
        }

        /// <summary>
        /// The sim tick IS the network tick; at any other rate the client leads by the wrong amount and
        /// every input lands late. Easy to get wrong when the scene is launched from the real lobby, whose
        /// NetworkManager was configured for the live game.
        /// </summary>
        private void WarnOnWrongTickRate()
        {
            if (NetworkManager.NetworkConfig.TickRate == SimConfig.TicksPerSecond) return;

            Debug.LogError(
                $"[Sandbox] NetworkManager TickRate is {NetworkManager.NetworkConfig.TickRate}, but the sim " +
                $"runs at {SimConfig.TicksPerSecond}. They must match - set TickRate to " +
                $"{SimConfig.TicksPerSecond} on the NetworkManager, or the simulation and the network " +
                "clock drift apart and every correction reads as lag.", this);
        }

        /// <summary>
        /// A client with no slot builds no world, so it renders nothing AND logs nothing - which is exactly
        /// what "the client could not get into the game" looked like from the outside. Never be silent
        /// about that again: say what is missing and where to look.
        /// </summary>
        private void WarnIfStuckWaiting()
        {
            if (waitWarningLogged) return;

            if (waitingSinceTime < 0f)
            {
                waitingSinceTime = Time.unscaledTime;
                return;
            }

            if (Time.unscaledTime - waitingSinceTime < 3f) return;

            waitWarningLogged = true;

            Debug.LogWarning(
                $"[Sandbox] No player slot after 3s, so nothing will render. Local client id is " +
                $"{NetworkManager.LocalClientId} and the replicated roster has {roster.Count} entries. " +
                "Empty means the runner's roster never replicated to this client; full means every slot is " +
                "taken - raise 'Max Players' on SandboxSimRunner.", this);
        }

        /// <summary>
        /// Wireframe of the baked collision triangles, in the world space they were baked in. If this does
        /// not sit exactly on the visible scenario, the bake used the wrong transform (bake from the scene
        /// instance, not the raw FBX) - the fastest way to catch a scale or pivot mismatch.
        /// </summary>
        private void OnDrawGizmosSelected()
        {
            if (!drawCollisionGizmo || collisionMesh == null || collisionMesh.indices == null) return;

            Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.6f);
            int[] idx = collisionMesh.indices;
            for (int t = 0; t + 2 < idx.Length; t += 3)
            {
                Vector3 a = collisionMesh.VertexFloat(idx[t]);
                Vector3 b = collisionMesh.VertexFloat(idx[t + 1]);
                Vector3 c = collisionMesh.VertexFloat(idx[t + 2]);
                Gizmos.DrawLine(a, b);
                Gizmos.DrawLine(b, c);
                Gizmos.DrawLine(c, a);
            }
        }

        private SimWorld BuildWorld()
        {
            // Same seed, same libraries and same spawn order on every peer, or they start out of
            // sync before tick 1. Players spawn first, so enemy i lands in body slot PlayerSlots + i.
            var world = new SimWorld(seed: 20240607, attacks, hurtboxes, mesh, projectiles);

            // Spawn EVERY slot first so the body layout is identical on every peer and the enemies land at
            // stable indices (PlayerSlots + i). Deactivating unowned slots comes after, so it cannot shift
            // anyone's index.
            for (int i = 0; i < PlayerSlots; i++)
                world.SpawnPlayer(i, PlayerSpawn(i));

            if (enemies != null)
            {
                foreach (EnemySpawnConfig enemy in enemies)
                    world.SpawnEnemy(enemy.ToSimPosition(), enemy.hurtboxId);
            }

            // A slot nobody owns drops out of the simulation: it must not fall off the arena (pegging the
            // substep budget) nor be a target the boss can attack. The roster is the same on every peer
            // here, so the set of deactivated slots is identical - the sim stays in lockstep.
            for (int i = 0; i < PlayerSlots; i++)
                if (i >= roster.Count || roster[i] == NoOwner) world.DeactivatePlayer(i);

            return world;
        }

        /// <summary>Fixed spawn point for a player slot. Deterministic and shared by build and late claim.</summary>
        private static FixVector3 PlayerSpawn(int slot) => new FixVector3(
            Fix64.FromInt(-6 + slot * 3), Fix64.FromFloat(2f), Fix64.Zero);

        private EnemyDirector BuildDirector(SimWorld world)
        {
            // Server-only, so a plain RNG is fine: its output reaches clients through the sim state.
            var director = new EnemyDirector(new SeededWander(0xC0FFEE, SimConfig.ArenaRadius))
            {
                MaxAttackersPerPlayer = Mathf.Max(1, maxAttackersPerPlayer),
            };

            if (enemies == null) return director;

            AttackTableAsset[] tables = EffectiveAttackTables;
            for (int i = 0; i < enemies.Length; i++)
            {
                EnemySpawnConfig enemy = enemies[i];
                EnemyArchetype archetype = enemy.moveset != null
                    ? enemy.moveset.ToRuntime(enemy.kind, table => System.Array.IndexOf(tables, table))
                    : EnemySpawnConfig.ArchetypeFor(enemy.kind);
                director.Add(PlayerSlots + i, archetype);
            }

            return director;
        }

        private void OnTick()
        {
            MeasureTickRate();

            if (PredictsLocally) ClientTick();
            if (IsServer) ServerTick();
        }

        /// <summary>
        /// Counts real sim steps per second. The sim's speed is entirely "how often is this called", so a
        /// wrong TickRate does not look like a network problem - it looks like the whole game is in slow
        /// motion or fast forward, and every feel value gets retuned to hide it. Measured, not assumed.
        /// </summary>
        private void MeasureTickRate()
        {
            ticksSinceSample++;

            float elapsed = Time.unscaledTime - tickRateSampledAt;
            if (elapsed < 1f) return;

            measuredTickRate = ticksSinceSample / elapsed;
            ticksSinceSample = 0;
            tickRateSampledAt = Time.unscaledTime;
        }

        /// <summary>
        /// Dumps the whole debug readout as one copyable console line. Right-click the SandboxSimRunner
        /// component header in the inspector and pick this - far less fiddly than reading fields one by one,
        /// and you can paste the result straight into a bug report.
        /// </summary>
        [ContextMenu("Log Sandbox Stats (copy from console)")]
        private void LogStats()
        {
            string role = IsServer ? (IsClient ? "host" : "server") : "client";
            int serverTick = NetworkManager != null ? NetworkManager.ServerTime.Tick : -1;

            Debug.Log(
                $"[Sandbox stats] role={role} localOwner={localOwner} serverTick={serverTick}\n" +
                $"  measuredTickRate={measuredTickRate:F2}  clientLeadTicks={clientLeadTicks}  inputLeadTicks={inputLeadTicks}\n" +
                $"  lastConfirmedTick={lastConfirmedTick}  rollbacks={rollbacks}  inputCorrections={inputCorrections}  resimulatedTicks={resimulatedTicks}\n" +
                $"  lateInputsOnServer={lateInputsOnServer}  snapshotsReceived={snapshotsReceived}  clientsReceivingSnapshots={clientsReceivingSnapshots}\n" +
                $"  enemiesDriven={enemiesDriven}  enemiesAttacking={enemiesAttacking}",
                this);
        }

        /// <summary>
        /// The tick the client should be predicting: a FIXED small lead above the server. Deliberately NOT
        /// max(LocalTime, ...): when the client is CPU-starved, NGO reads a huge round trip and balloons
        /// LocalTime's lead (seen: +22 ticks on localhost), so the client resimulates ~22 ticks per
        /// snapshot, which starves it further - a death spiral that froze the editor. A bounded lead caps
        /// the per-snapshot resimulation and keeps the client responsive; raise inputLeadTicks if the host
        /// still reports late inputs.
        /// </summary>
        private int TargetTick() => NetworkManager.ServerTime.Tick + Mathf.Max(1, inputLeadTicks);

        private void ClientTick()
        {
            // Build here, inside the tick loop, so ServerTime is already ticking and the client's tick base
            // is set correctly (see TryBuildClientWorld). Retries every tick until the roster + clock are
            // ready.
            if (client == null)
            {
                TryBuildClientWorld();
                if (client == null)
                {
                    WarnIfStuckWaiting();
                    return;
                }
            }

            SimInput input = inputSource.Read();

            // Advance the sim UP TO the leading tick instead of exactly one step. Free-running one tick per
            // frame drifts behind the server whenever our frame rate is a hair under the server's, and once
            // behind, every input is stamped with a tick the server already ran - discarded as late.
            // Chasing a BOUNDED target keeps us leading without running away: the guard caps the catch-up
            // at a handful of ticks per frame, so a hitch cannot trigger a resimulation avalanche.
            int target = TargetTick();
            int guard = 0;
            while (client.World.Tick <= target && guard++ < 8)
            {
                SimInput sent = client.PredictTick(input);
                SubmitInputServerRpc(NetSimInput.From(sent));

                // One-shots fire on a single tick, not on every catch-up step, or one press becomes a burst.
                input.Jump = false;
                input.Dash = false;
                input.Fire = false;
            }

            lastConfirmedTick = client.LastConfirmedTick;
            rollbacks = client.Rollbacks;
            resimulatedTicks = client.ResimulatedTicks;
            inputCorrections = client.InputCorrections;
            clientLeadTicks = client.World.Tick - NetworkManager.ServerTime.Tick;
        }

        private void ServerTick()
        {
            // A host feeds its own input straight in. There is nothing to predict against itself, and
            // going out through an RPC would only add a frame of delay to the local player.
            if (IsClient && localOwner >= 0)
            {
                SimInput input = inputSource.Read();
                input.Tick = server.World.Tick;
                server.ReceiveInput(localOwner, input);
            }

            // Decide, then execute: the brain sets each enemy's intent, then the sim steps deterministically.
            director.Tick(server.World);
            enemiesDriven = director.Brains.Count;

            int attacking = 0;
            foreach (EnemyBrain brain in director.Brains)
                if (server.World.Bodies[brain.BodyIndex].AttackId >= 0) attacking++;
            enemiesAttacking = attacking;

            SimSnapshot snapshot = server.StepTick();

            // Input frames every tick (tiny: a few bytes per player) let the client reconcile with the EXACT
            // inputs each player used instead of guessing the remote ones - so a correction lands on the
            // server's state and stops re-diverging. The full snapshot stays as the rarer, heavier anchor.
            BroadcastInputFrame(snapshot.Tick, snapshot.Inputs);
            if (snapshot.Tick % Mathf.Max(1, snapshotInterval) == 0) BroadcastSnapshot(snapshot);

            WarnOnLateInputs();
        }

        /// <summary>
        /// Late input means the server is simulating without what the client actually did, so every
        /// correction downstream is noise. It is silent by nature, so it gets shouted about here.
        /// </summary>
        private void WarnOnLateInputs()
        {
            if (server.LateInputs == lateInputsOnServer) return;

            lateInputsOnServer = server.LateInputs;

            if (lateInputsOnServer % 60 != 1) return;

            Debug.LogWarning(
                $"[Sandbox] Server discarded {lateInputsOnServer} late inputs. The client is not leading " +
                $"the server by enough. Check NetworkManager TickRate == {SimConfig.TicksPerSecond} and " +
                "that the client sim is driven by LocalTime, not ServerTime.", this);
        }

        /// <summary>
        /// Both peers must have built the same world before tick 1. When they have not, the symptom is
        /// enemies snapping around and endless corrections, which looks exactly like a netcode bug and
        /// is not one - so it is named explicitly, once.
        /// </summary>
        private void ReportLayoutMismatch(int serverLayout)
        {
            if (layoutMismatchReported || serverLayout == LayoutFingerprint()) return;

            layoutMismatchReported = true;

            Debug.LogError(
                "[Sandbox] Enemy/player spawn layout differs between this client and the server. " +
                "The client will be dragged to the server's world every snapshot. Make sure both peers " +
                "run the same scene values for 'Max Players' and the 'Enemies' list on SandboxSimRunner.",
                this);
        }

        [ServerRpc(RequireOwnership = false)]
        private void SubmitInputServerRpc(NetSimInput input, ServerRpcParams rpcParams = default)
        {
            int owner = OwnerOf(rpcParams.Receive.SenderClientId);
            if (owner < 0) return; // not in the frozen roster (late joiner): it has no body to drive

            server.ReceiveInput(owner, input.ToSim());
        }

        /// <summary>
        /// Sends the exact inputs the server used for one tick to every ready client, every tick. Tiny
        /// next to a full snapshot, and it is what lets the client's input-based reconciliation converge on
        /// the server between the (now rarer) full-state anchors. Reliable + ordered, like the snapshot RPC.
        /// </summary>
        private void BroadcastInputFrame(int tick, SimInput[] inputs)
        {
            if (readyClients.Count == 0) return;

            if (readyTargetsDirty)
            {
                readyTargets = new ulong[readyClients.Count];
                readyClients.CopyTo(readyTargets);
                readyTargetsDirty = false;
            }

            var netInputs = new NetSimInput[inputs.Length];
            for (int i = 0; i < inputs.Length; i++) netInputs[i] = NetSimInput.From(inputs[i]);

            InputFrameClientRpc(tick, netInputs,
                new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = readyTargets } });
        }

        [ClientRpc]
        private void InputFrameClientRpc(int tick, NetSimInput[] inputs, ClientRpcParams rpcParams = default)
        {
            // A host renders the server world directly and has no predicted copy to reconcile.
            if (client == null) return;

            var simInputs = new SimInput[inputs.Length];
            for (int i = 0; i < inputs.Length; i++) simInputs[i] = inputs[i].ToSim();

            client.ApplyInputFrame(tick, simInputs);
        }

        private void BroadcastSnapshot(SimSnapshot snapshot)
        {
            // Nobody has a world to apply this to yet. Sending anyway is not merely wasted: it is a
            // reliable full-state stream aimed at a peer that is still loading and cannot drain it, which
            // backs up the transport's send buffer until the connection is dropped mid-join.
            if (readyClients.Count == 0) return;

            if (readyTargetsDirty)
            {
                readyTargets = new ulong[readyClients.Count];
                readyClients.CopyTo(readyTargets);
                readyTargetsDirty = false;
            }

            int count = 0;
            for (int i = 0; i < snapshot.Bodies.Length; i++)
                if (snapshot.Bodies[i].Active) count++;

            var bodies = new NetSimBody[count];
            var slots = 0;
            for (int i = 0; i < snapshot.Bodies.Length; i++)
            {
                if (!snapshot.Bodies[i].Active) continue;
                bodies[slots++] = NetSimBody.From(i, snapshot.Bodies[i]);
            }

            var inputs = new NetSimInput[snapshot.Inputs.Length];
            for (int i = 0; i < snapshot.Inputs.Length; i++)
                inputs[i] = NetSimInput.From(snapshot.Inputs[i]);

            SnapshotClientRpc(
                snapshot.Tick, snapshot.Checksum, snapshot.RandomState, snapshot.EnemyRandomState,
                LayoutFingerprint(), snapshot.Cooldowns, bodies, inputs,
                new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = readyTargets } });
        }

        [ClientRpc]
        private void SnapshotClientRpc(
            int tick, ulong checksum, uint randomState, uint enemyRandomState, int serverLayout,
            int[] cooldowns, NetSimBody[] bodies, NetSimInput[] inputs,
            ClientRpcParams rpcParams = default)
        {
            snapshotsReceived++;

            // A host renders the server world directly and has no predicted copy to reconcile.
            if (client == null) return;

            ReportLayoutMismatch(serverLayout);

            var snapshot = new SimSnapshot
            {
                Tick = tick,
                Checksum = checksum,
                RandomState = randomState,
                EnemyRandomState = enemyRandomState,
                Cooldowns = cooldowns,
                Bodies = new SimBody[SimConfig.MaxBodies],
                Inputs = new SimInput[inputs.Length],
            };

            for (int i = 0; i < bodies.Length; i++)
                snapshot.Bodies[bodies[i].Slot] = bodies[i].ToSim();

            for (int i = 0; i < inputs.Length; i++)
                snapshot.Inputs[i] = inputs[i].ToSim();

            client.ApplySnapshot(snapshot);
        }
    }

    public interface ISandboxInputSource
    {
        SimInput Read();
    }

    public sealed class NullInputSource : ISandboxInputSource
    {
        public SimInput Read() => default;
    }
}
