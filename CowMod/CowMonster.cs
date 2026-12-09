using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;
using UnityEngine.AI;

namespace CowMod
{
    /// <summary>
    /// The cow. Host-authoritative: the host walks it around the NavMesh and applies damage;
    /// clients follow the synced transform and play the sound.
    ///
    /// Before the rampage it is a harmless, skittish animal:
    ///   Roam  - grazes, wandering slowly between level points
    ///   Flee  - runs away from any player that gets close (or after being hurt / failed grab)
    ///   Held  - a strong enough player lifted it; it is carried and can be slammed into walls
    ///
    /// After the rampage starts (host timer ran out) every cow turns aggressive:
    ///   Chase - hunts the nearest living player relentlessly and bites
    /// </summary>
    public class CowMonster : MonoBehaviour, IPunObservable
    {
        // Set on the prefab by CowPrefab, copied to every clone.
        public Renderer bodyRenderer;
        public BoxCollider box;

        // Set immediately after a local (singleplayer) Instantiate.
        public bool spawnedLocally;

        private enum State : byte { Roam = 0, Chase = 1, Dead = 2, Flee = 3, Held = 4 }

        private PhotonView _view;
        private AudioSource _audio;
        private Material _material;
        private NavMeshPath _path;
        private Vector3[] _corners;
        private int _cornerIndex;

        private State _state = State.Roam;
        private bool _isTemplate;
        private bool _authority;
        private bool _initDone;

        // Stats (authority sets, clients receive)
        private bool _isMain;
        private int _health;
        private int _maxHealth;
        private bool _rampage;
        private float _age;

        // Brain
        private float _repathTimer;
        private float _roamWait;
        private Vector3 _roamTarget;
        private bool _hasRoamTarget;
        private float _spookUntil;
        private float _calmTimer;
        private float _lastScream = -100f;
        private float _attackCooldown;
        private float _attackPause;
        private float _hitScanTimer;
        private float _stuckTimer;
        private float _stuckSeconds;
        private Vector3 _stuckPosition;
        private Vector3 _moveDirection = Vector3.forward;

        // Holding (authority)
        private PlayerAvatar _holder;
        private int _holderViewId;
        private Vector3 _holdTarget;
        private float _holdYaw;
        private float _holdLastUpdate;
        private float _heldTime;
        private Vector3 _holdVelocity;
        private float _slamCooldown;
        private float _grabLockUntil;
        private readonly RaycastHit[] _castBuffer = new RaycastHit[24];

        // Sound
        private float _nextSound;
        private byte _soundCounter;
        private byte _soundSeen;

        // Hit flash
        private float _flash;
        private byte _hurtCounter;
        private byte _hurtSeen;

        // Damage bookkeeping (authority)
        private readonly Dictionary<Object, float> _hitCooldowns = new Dictionary<Object, float>();
        private readonly Collider[] _overlapBuffer = new Collider[64];

        // Network state (clients)
        private bool _receivedState;
        private Vector3 _netPosition;
        private Quaternion _netRotation;
        private byte _netState;
        private bool _netRampage;
        private int _netHealth;
        private int _netMaxHealth;
        private byte _netSound;
        private byte _netHurt;
        private int _netHolder;

        internal int Health { get { return _authority ? _health : _netHealth; } }
        internal int MaxHealth { get { return _authority ? _maxHealth : _netMaxHealth; } }
        internal float Age { get { return _age; } }
        internal bool Invulnerable { get { return _rampage && CowPlugin.SwarmInvulnerable.Value; } }

        private bool IsNetworked { get { return SemiFunc.IsMultiplayer() && _view != null && _view.ViewID != 0; } }

        // ------------------------------------------------------------------
        // Setup
        // ------------------------------------------------------------------
        public void MarkLocalSpawn()
        {
            spawnedLocally = true;
        }

        /// <summary>Host only; called right after instantiation, before Start.</summary>
        internal void Init(bool isMain, int health)
        {
            _isMain = isMain;
            _health = _maxHealth = Mathf.Max(1, health);
            _initDone = true;
        }

        private void Start()
        {
            _view = GetComponent<PhotonView>();
            _audio = GetComponent<AudioSource>();
            _path = new NavMeshPath();

            bool hasNetworkView = _view != null && _view.ViewID != 0;

            // The un-instantiated template has no view id; keep it dormant far below the map.
            _isTemplate = !spawnedLocally && !hasNetworkView;
            _authority = spawnedLocally || (hasNetworkView && _view.IsMine);

            if (_isTemplate)
            {
                transform.position = new Vector3(0f, -5000f, 0f);
                return;
            }

            if (bodyRenderer != null)
                _material = bodyRenderer.material; // per-cow instance so the hit flash is independent

            _netPosition = transform.position;
            _netRotation = transform.rotation;
            _stuckPosition = transform.position;

            CowDirector.Register(this);

            if (_authority)
            {
                if (!_initDone)
                    Init(false, CowPlugin.HealthPerPlayer.Value);

                // Stagger sound so a swarm does not all start on the same frame.
                _nextSound = Time.time + Random.Range(0.3f, 2.5f);
                CowPlugin.Log.LogInfo($"Cow active (main={_isMain}, host={_authority}, multiplayer={SemiFunc.IsMultiplayer()}).");
            }
        }

        private void OnDestroy()
        {
            if (_audio != null)
                _audio.Stop();

            if (!_isTemplate)
                CowDirector.Unregister(this);
        }

        // ------------------------------------------------------------------
        // Update
        // ------------------------------------------------------------------
        private void Update()
        {
            if (_isTemplate || _state == State.Dead)
                return;

            float dt = Time.deltaTime;

            if (_authority)
                UpdateAuthority(dt);
            else
                UpdateRemote(dt);

            // A held cow must not shove the player carrying it.
            if (box != null)
            {
                bool wantCollider = _state != State.Held;
                if (box.enabled != wantCollider)
                    box.enabled = wantCollider;
            }

            UpdateSound();
            UpdateFlash(dt);
        }

        private void UpdateAuthority(float dt)
        {
            _age += dt;
            _attackCooldown -= dt;
            _slamCooldown -= dt;

            if (_isMain && !_rampage && _age >= CowPlugin.RampageSeconds.Value)
                CowDirector.StartRampage();

            _hitScanTimer -= dt;
            if (_hitScanTimer <= 0f)
            {
                _hitScanTimer = 0.05f;
                ScanForHurtColliders();
            }

            if (_state == State.Dead)
                return;

            if (_state == State.Held)
            {
                UpdateHeld(dt);
                return;
            }

            if (_attackPause > 0f)
            {
                _attackPause -= dt;
                return;
            }

            PlayerAvatar target = FindNearestTarget();

            if (_rampage)
            {
                _state = State.Chase;

                if (target == null)
                {
                    UpdateRoam(dt);
                    return;
                }

                Vector3 targetPos = PlayerPosition(target);
                Vector3 delta = targetPos - transform.position;
                float flat = new Vector2(delta.x, delta.z).magnitude;

                UpdateChase(dt, target, targetPos, flat, delta.y);
                UpdateStuck(dt, flat);
                return;
            }

            UpdateSkittish(dt, target);
        }

        private void UpdateRemote(float dt)
        {
            if (!_receivedState)
                return;

            if ((transform.position - _netPosition).sqrMagnitude > 144f)
                transform.position = _netPosition;
            else
                transform.position = Vector3.Lerp(transform.position, _netPosition, 1f - Mathf.Exp(-18f * dt));

            transform.rotation = Quaternion.Slerp(transform.rotation, _netRotation, 1f - Mathf.Exp(-18f * dt));

            _state = (State)_netState;

            if (_netRampage && !_rampage)
            {
                _rampage = true;
                if (!CowDirector.RampageActive)
                    CowDirector.OnRampageSeen();
            }

            if (_netHurt != _hurtSeen)
            {
                _hurtSeen = _netHurt;
                _flash = 0.18f;
            }
        }

        // ------------------------------------------------------------------
        // Pre-rampage brain: skittish
        // ------------------------------------------------------------------
        private void UpdateSkittish(float dt, PlayerAvatar target)
        {
            float nearest = float.MaxValue;
            if (target != null)
            {
                Vector3 d = PlayerPosition(target) - transform.position;
                nearest = new Vector2(d.x, d.z).magnitude;
            }

            float spookRange = CowPlugin.SpookRange.Value * (_state == State.Flee ? 1.4f : 1f);
            bool spooked = nearest <= spookRange || Time.time < _spookUntil;

            if (spooked && _state != State.Flee)
            {
                _state = State.Flee;
                _corners = null;
                _repathTimer = 0f;
                _calmTimer = 0f;

                // A startled bellow, but not every time it gets spooked.
                if (Time.time - _lastScream > 12f)
                {
                    _lastScream = Time.time;
                    _nextSound = Mathf.Min(_nextSound, Time.time + 0.15f);
                }
            }
            else if (!spooked && _state == State.Flee)
            {
                _calmTimer += dt;
                if (_calmTimer > 3f)
                {
                    _state = State.Roam;
                    _hasRoamTarget = false;
                    _roamWait = Random.Range(1f, 3f);
                    _corners = null;
                    _calmTimer = 0f;
                }
            }
            else
            {
                _calmTimer = 0f;
            }

            if (_state == State.Flee)
            {
                UpdateFlee(dt);
                UpdateStuck(dt, 999f);
            }
            else
            {
                UpdateRoam(dt);
            }
        }

        private void UpdateFlee(float dt)
        {
            _repathTimer -= dt;
            if (_repathTimer <= 0f || _corners == null || _cornerIndex >= _corners.Length)
            {
                _repathTimer = 0.8f;
                Vector3 destination = PickFleeTarget();
                RecalculatePath(destination);
            }

            FollowPath(CowPlugin.FleeSpeed.Value, dt);
            RotateTowardsMovement(dt, 9f);
        }

        // Pick a spot far from every player and not too far from the cow.
        private Vector3 PickFleeTarget()
        {
            LevelGenerator level = LevelGenerator.Instance;
            List<LevelPoint> points = level != null ? level.LevelPathPoints : null;

            Vector3 best = Vector3.zero;
            float bestScore = float.MinValue;
            bool found = false;

            if (points != null && points.Count > 0)
            {
                for (int i = 0; i < 14; i++)
                {
                    LevelPoint point = points[Random.Range(0, points.Count)];
                    if (point == null || point.Truck)
                        continue;

                    Vector3 position = point.transform.position;
                    float fromCow = Vector3.Distance(position, transform.position);
                    if (fromCow < 6f)
                        continue;

                    if (!NavMesh.SamplePosition(position, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                        continue;

                    float score = CowDirector.NearestPlayerDistance(hit.position) - 0.25f * fromCow;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = hit.position;
                        found = true;
                    }
                }
            }

            if (found)
                return best;

            // No level points: just run directly away from the nearest player.
            PlayerAvatar threat = FindNearestTarget();
            Vector3 away = threat != null ? transform.position - PlayerPosition(threat) : transform.forward;
            away.y = 0f;
            if (away.sqrMagnitude < 0.01f)
                away = Random.insideUnitSphere;
            away.y = 0f;

            Vector3 candidate = transform.position + away.normalized * 15f;
            return NavMesh.SamplePosition(candidate, out NavMeshHit fallback, 8f, NavMesh.AllAreas) ? fallback.position : transform.position;
        }

        // ------------------------------------------------------------------
        // Rampage brain: aggressive
        // ------------------------------------------------------------------
        private PlayerAvatar FindNearestTarget()
        {
            List<PlayerAvatar> players = SemiFunc.PlayerGetAll();
            if (players == null)
                return null;

            PlayerAvatar best = null;
            float bestDistance = float.MaxValue;

            foreach (PlayerAvatar player in players)
            {
                if (player == null || player.isDisabled)
                    continue;

                if (player.playerHealth != null && player.playerHealth.health <= 0)
                    continue;

                float distance = (PlayerPosition(player) - transform.position).sqrMagnitude;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = player;
                }
            }

            return best;
        }

        private static Vector3 PlayerPosition(PlayerAvatar player)
        {
            return player.playerTransform != null ? player.playerTransform.position : player.transform.position;
        }

        private void UpdateChase(float dt, PlayerAvatar target, Vector3 targetPos, float flat, float dy)
        {
            float attackRange = CowPlugin.AttackRange.Value;

            if (flat <= attackRange && Mathf.Abs(dy) < 2.5f)
            {
                FaceTowards(targetPos, dt, 10f);

                if (_attackCooldown <= 0f)
                {
                    _attackCooldown = CowPlugin.AttackCooldown.Value;
                    _attackPause = 0.25f;
                    HurtPlayer(target);
                }

                return;
            }

            _repathTimer -= dt;
            if (_repathTimer <= 0f || _corners == null || _cornerIndex >= _corners.Length)
            {
                _repathTimer = 0.35f;
                RecalculatePath(targetPos);
            }

            // Do not push into the player's face once close.
            if (flat <= attackRange * 0.6f)
                return;

            float speed = CowPlugin.RampageSpeed.Value;
            if (!FollowPath(speed, dt) && flat < 6f)
                MoveDirect(targetPos, speed, dt);

            RotateTowardsMovement(dt, 8f);
        }

        private void UpdateRoam(float dt)
        {
            if (_roamWait > 0f)
            {
                _roamWait -= dt;
                return;
            }

            if (!_hasRoamTarget)
            {
                if (!PickRoamTarget(out _roamTarget))
                {
                    _roamWait = 2f;
                    return;
                }

                _hasRoamTarget = true;
                RecalculatePath(_roamTarget);
            }

            if (!FollowPath(CowPlugin.RoamSpeed.Value, dt))
            {
                _hasRoamTarget = false;
                _roamWait = Random.Range(2f, 6f);
                return;
            }

            RotateTowardsMovement(dt, 3f);
        }

        private bool PickRoamTarget(out Vector3 result)
        {
            result = Vector3.zero;

            LevelGenerator level = LevelGenerator.Instance;
            List<LevelPoint> points = level != null ? level.LevelPathPoints : null;

            if (points != null && points.Count > 0)
            {
                for (int i = 0; i < 12; i++)
                {
                    LevelPoint point = points[Random.Range(0, points.Count)];
                    if (point == null || point.Truck)
                        continue;

                    float distance = Vector3.Distance(point.transform.position, transform.position);
                    if (distance < 6f || distance > 40f)
                        continue;

                    if (NavMesh.SamplePosition(point.transform.position, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                    {
                        result = hit.position;
                        return true;
                    }
                }
            }

            Vector2 circle = Random.insideUnitCircle.normalized * Random.Range(6f, 14f);
            Vector3 candidate = transform.position + new Vector3(circle.x, 0f, circle.y);
            if (NavMesh.SamplePosition(candidate, out NavMeshHit fallback, 6f, NavMesh.AllAreas))
            {
                result = fallback.position;
                return true;
            }

            return false;
        }

        // Detects "cow cannot get anywhere" and unsticks it. Rampage cows teleport near their prey.
        private void UpdateStuck(float dt, float flatToTarget)
        {
            _stuckTimer += dt;
            if (_stuckTimer < 1f)
                return;

            _stuckTimer = 0f;
            float moved = (transform.position - _stuckPosition).magnitude;
            _stuckPosition = transform.position;

            bool shouldBeMoving = (_state == State.Chase && flatToTarget > CowPlugin.AttackRange.Value + 1f) || _state == State.Flee;
            if (!shouldBeMoving || moved > 0.3f)
            {
                _stuckSeconds = 0f;
                return;
            }

            _stuckSeconds += 1f;

            if (_stuckSeconds >= 2f)
            {
                _corners = null;
                _repathTimer = 0f;
            }

            if (_stuckSeconds >= 6f)
            {
                _stuckSeconds = 0f;

                if (_rampage)
                    TeleportNearTarget();
                else
                {
                    // Cornered with nowhere to run: calm down and wander elsewhere.
                    _state = State.Roam;
                    _hasRoamTarget = false;
                }
            }
        }

        private void TeleportNearTarget()
        {
            PlayerAvatar target = FindNearestTarget();
            if (target == null)
                return;

            Vector3 center = PlayerPosition(target);
            for (int i = 0; i < 16; i++)
            {
                Vector2 circle = Random.insideUnitCircle.normalized * Random.Range(10f, 16f);
                Vector3 candidate = center + new Vector3(circle.x, 0f, circle.y);
                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                {
                    transform.position = hit.position;
                    _corners = null;
                    _repathTimer = 0f;
                    CowPlugin.Log.LogInfo("A stuck cow teleported next to its prey.");
                    return;
                }
            }
        }

        private void HurtPlayer(PlayerAvatar player)
        {
            if (player == null || player.playerHealth == null)
                return;

            int damage = CowPlugin.AttackDamage.Value;

            try
            {
                if (player.isLocal)
                {
                    player.playerHealth.Hurt(damage, false, -1, false);
                    SemiFunc.CameraShake(1.5f, 0.25f);
                }
                else
                {
                    // Networked: asks the victim's own client to apply the damage.
                    player.playerHealth.HurtOther(damage, transform.position, false, -1, false);
                }
            }
            catch (System.Exception e)
            {
                CowPlugin.Log.LogError($"Failed to hurt player:\n{e}");
            }
        }

        // ------------------------------------------------------------------
        // Being grabbed
        // ------------------------------------------------------------------
        internal bool HeldBy(PlayerAvatar player)
        {
            if (player == null || _state != State.Held)
                return false;

            if (_authority)
                return _holder == player;

            return _netHolder != 0 && player.photonView != null && player.photonView.ViewID == _netHolder;
        }

        /// <summary>Called by the grabbing player's client.</summary>
        internal void RequestGrab(PlayerAvatar player)
        {
            if (_authority)
            {
                TryBeginHold(player);
                return;
            }

            if (_view != null && player != null && player.photonView != null)
                _view.RPC(nameof(RPCGrabRequest), RpcTarget.MasterClient, player.photonView.ViewID);
        }

        internal void SendHoldTarget(Vector3 target, float yaw)
        {
            if (_authority)
            {
                _holdTarget = target;
                _holdYaw = yaw;
                _holdLastUpdate = Time.time;
                return;
            }

            if (_view != null)
                _view.RPC(nameof(RPCHoldTarget), RpcTarget.MasterClient, target, yaw);
        }

        internal void ReleaseGrab(PlayerAvatar player)
        {
            if (_authority)
            {
                if (_state == State.Held && _holder == player)
                    EndHold(false);
                return;
            }

            if (_view != null)
                _view.RPC(nameof(RPCGrabRelease), RpcTarget.MasterClient);
        }

        /// <summary>A failed grab or a scare: bolt, regardless of range.</summary>
        internal void Spook()
        {
            if (_authority)
                _spookUntil = Time.time + 6f;
            else if (_view != null)
                _view.RPC(nameof(RPCSpook), RpcTarget.MasterClient);
        }

        [PunRPC]
        public void RPCGrabRequest(int playerViewId)
        {
            if (!_authority)
                return;

            PhotonView found = PhotonView.Find(playerViewId);
            PlayerAvatar player = found != null ? found.GetComponent<PlayerAvatar>() : null;
            if (player == null && found != null)
                player = found.GetComponentInParent<PlayerAvatar>();

            if (player != null)
                TryBeginHold(player);
        }

        [PunRPC]
        public void RPCHoldTarget(Vector3 target, float yaw)
        {
            if (!_authority || _state != State.Held)
                return;

            _holdTarget = target;
            _holdYaw = yaw;
            _holdLastUpdate = Time.time;
        }

        [PunRPC]
        public void RPCGrabRelease()
        {
            if (_authority && _state == State.Held)
                EndHold(false);
        }

        [PunRPC]
        public void RPCSpook()
        {
            if (_authority)
                _spookUntil = Time.time + 6f;
        }

        private void TryBeginHold(PlayerAvatar player)
        {
            if (_state == State.Held || _state == State.Dead || Invulnerable || Time.time < _grabLockUntil)
                return;

            _holder = player;
            _holderViewId = player.photonView != null ? player.photonView.ViewID : 0;
            _state = State.Held;
            _heldTime = 0f;
            _holdLastUpdate = Time.time;
            _holdVelocity = Vector3.zero;
            _slamCooldown = 0.3f;
            _corners = null;
            _hasRoamTarget = false;

            Vector3 center = transform.TransformPoint(box != null ? box.center : Vector3.up);
            _holdTarget = center;
            _holdYaw = transform.eulerAngles.y;

            CowPlugin.Log.LogInfo($"{player.playerName} picked up the cow.");
        }

        private void EndHold(bool wriggledFree)
        {
            if (_state != State.Held)
                return;

            _holder = null;
            _holderViewId = 0;
            _holdVelocity = Vector3.zero;
            _state = State.Flee;
            _grabLockUntil = Time.time + (wriggledFree ? 2.5f : 1.2f);
            _spookUntil = Time.time + 8f;
            _corners = null;
            _repathTimer = 0f;
            _lastScream = Time.time;
            _nextSound = Mathf.Min(_nextSound, Time.time + 0.15f);

            // Make sure it ends up on the navmesh rather than hanging in mid-air.
            if (NavMesh.SamplePosition(transform.position, out NavMeshHit hit, 6f, NavMesh.AllAreas))
                transform.position = hit.position;
        }

        private void UpdateHeld(float dt)
        {
            bool holderGone = _holder == null || _holder.isDisabled
                || (_holder.playerHealth != null && _holder.playerHealth.health <= 0);

            _heldTime += dt;

            if (holderGone || Time.time - _holdLastUpdate > 0.8f)
            {
                EndHold(false);
                return;
            }

            if (_heldTime >= CowPlugin.MaxHoldSeconds.Value)
            {
                CowPlugin.Log.LogInfo("The cow wriggled free.");
                EndHold(true);
                return;
            }

            Vector3 centerOffset = box != null ? box.center : new Vector3(0f, 0.9f, 0f);
            Vector3 position = transform.position;

            // Where the root must be so the cow's body centre sits on the hold point.
            Vector3 desired = _holdTarget - new Vector3(0f, centerOffset.y, 0f);
            Vector3 next = Vector3.SmoothDamp(position, desired, ref _holdVelocity, 0.08f, 45f, dt);
            Vector3 delta = next - position;
            float distance = delta.magnitude;

            if (distance > 0.0001f)
            {
                Vector3 direction = delta / distance;
                float approachSpeed = distance / Mathf.Max(dt, 0.0001f);

                if (TryFindWall(position, centerOffset, direction, distance, out float hitDistance))
                {
                    next = position + direction * Mathf.Max(0f, hitDistance - 0.03f);
                    _holdVelocity = Vector3.zero;

                    if (approachSpeed >= CowPlugin.SlamMinSpeed.Value && _slamCooldown <= 0f)
                        Slam(approachSpeed);
                }

                transform.position = next;
            }

            // Hang facing the same way as the player.
            Quaternion look = Quaternion.Euler(0f, _holdYaw, 0f);
            transform.rotation = Quaternion.Slerp(transform.rotation, look, 1f - Mathf.Exp(-10f * dt));
        }

        // Sweeps the cow's body along its movement so it cannot be carried through walls.
        private bool TryFindWall(Vector3 rootPosition, Vector3 centerOffset, Vector3 direction, float distance, out float hitDistance)
        {
            hitDistance = 0f;

            Vector3 half = box != null ? box.size * 0.5f * 0.92f : new Vector3(0.5f, 0.8f, 1.4f);
            Vector3 center = rootPosition + transform.rotation * centerOffset;

            int count = Physics.BoxCastNonAlloc(center, half, direction, _castBuffer, transform.rotation, distance + 0.03f, ~0, QueryTriggerInteraction.Ignore);

            float nearest = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _castBuffer[i];
                Collider col = hit.collider;
                if (col == null || col.isTrigger || col.transform.IsChildOf(transform))
                    continue;

                // Players, other cows and loose physics props do not count as walls.
                if (col.GetComponentInParent<PlayerAvatar>() != null || col.GetComponentInParent<CowMonster>() != null)
                    continue;

                if (hit.rigidbody != null && !hit.rigidbody.isKinematic)
                    continue;

                if (hit.distance < nearest)
                    nearest = hit.distance;
            }

            if (nearest == float.MaxValue)
                return false;

            hitDistance = nearest;
            return true;
        }

        private void Slam(float speed)
        {
            _slamCooldown = 0.6f;

            int damage = Mathf.RoundToInt(CowPlugin.SlamDamage.Value + (speed - CowPlugin.SlamMinSpeed.Value) * CowPlugin.SlamSpeedBonus.Value);
            CowPlugin.Log.LogInfo($"Cow slammed at {speed:0.0} m/s for {damage}.");

            if (_holder != null && _holder.isLocal)
                SemiFunc.CameraShake(1.2f, 0.2f);

            TakeDamage(damage);
        }

        // ------------------------------------------------------------------
        // Taking damage (host only)
        // ------------------------------------------------------------------
        public void TakeDamage(int damage)
        {
            if (!_authority || _state == State.Dead || damage <= 0 || Invulnerable)
                return;

            _health -= damage;
            _hurtCounter++;
            _flash = 0.18f;

            // Getting hurt sends it bolting.
            _spookUntil = Time.time + 8f;

            CowPlugin.Log.LogInfo($"Cow took {damage} damage ({Mathf.Max(0, _health)}/{_maxHealth}).");

            if (_health <= 0)
                Die();
        }

        private void Die()
        {
            if (_state == State.Dead)
                return;

            _state = State.Dead;
            if (_audio != null)
                _audio.Stop();

            CowPlugin.Log.LogInfo("The cow has been slain.");
            if (_isMain)
                CowDirector.OnCowKilled(this);

            if (IsNetworked)
                PhotonNetwork.Destroy(gameObject);
            else
                Destroy(gameObject);
        }

        // Weapons: any enabled HurtCollider that is allowed to hurt enemies and overlaps the cow.
        private void ScanForHurtColliders()
        {
            if (box == null || Invulnerable)
                return;

            Transform t = transform;
            Vector3 center = t.TransformPoint(box.center);
            Vector3 half = box.size * 0.5f;

            int count = Physics.OverlapBoxNonAlloc(center, half, _overlapBuffer, t.rotation, ~0, QueryTriggerInteraction.Collide);

            for (int i = 0; i < count; i++)
            {
                Collider other = _overlapBuffer[i];
                if (other == null || other.transform.IsChildOf(t))
                    continue;

                HurtCollider hurt = other.GetComponent<HurtCollider>();
                if (hurt == null)
                    hurt = other.GetComponentInParent<HurtCollider>();

                if (hurt == null || !hurt.enabled || !hurt.gameObject.activeInHierarchy)
                    continue;

                // enemyHost is set on colliders that belong to another enemy's attack.
                if (!hurt.enemyLogic || hurt.enemyHost != null || hurt.enemyDamage <= 0)
                    continue;

                if (_hitCooldowns.TryGetValue(hurt, out float readyAt) && Time.time < readyAt)
                    continue;

                _hitCooldowns[hurt] = Time.time + Mathf.Max(0.35f, hurt.enemyDamageCooldown);
                TakeDamage(hurt.enemyDamage);

                if (_state == State.Dead)
                    return;
            }

            if (_hitCooldowns.Count > 64)
            {
                var stale = new List<Object>();
                foreach (var pair in _hitCooldowns)
                {
                    if (pair.Key == null || Time.time > pair.Value)
                        stale.Add(pair.Key);
                }
                foreach (Object key in stale)
                    _hitCooldowns.Remove(key);
            }
        }

        // Thrown / dropped objects: damage from impact speed and mass.
        private void OnCollisionEnter(Collision collision)
        {
            if (_isTemplate || !_authority || _state == State.Dead || _state == State.Held || Invulnerable)
                return;

            float multiplier = CowPlugin.ImpactDamageMultiplier.Value;
            if (multiplier <= 0f)
                return;

            PhysGrabObject grab = collision.collider.GetComponentInParent<PhysGrabObject>();
            if (grab == null || grab.isEnemy)
                return;

            float speed = collision.relativeVelocity.magnitude;
            if (speed < CowPlugin.ImpactMinSpeed.Value)
                return;

            if (_hitCooldowns.TryGetValue(grab, out float readyAt) && Time.time < readyAt)
                return;

            float mass = collision.rigidbody != null ? collision.rigidbody.mass : 1f;
            int damage = Mathf.Clamp(Mathf.RoundToInt((speed - CowPlugin.ImpactMinSpeed.Value + 1f) * (1f + mass) * 2f * multiplier), 1, 80);

            _hitCooldowns[grab] = Time.time + 0.5f;
            TakeDamage(damage);
        }

        // ------------------------------------------------------------------
        // Rampage
        // ------------------------------------------------------------------
        internal void EnterRampage()
        {
            if (_rampage)
                return;

            if (_state == State.Held)
                EndHold(false);

            _rampage = true;
            _state = State.Chase;
            _corners = null;
            _repathTimer = 0f;
            _nextSound = Time.time; // roar straight away
        }

        // ------------------------------------------------------------------
        // Pathing (same approach as the Clapper)
        // ------------------------------------------------------------------
        private void RecalculatePath(Vector3 destination)
        {
            if (_path == null)
                _path = new NavMeshPath();

            // Snap the destination to the navmesh so a player standing on a prop still has a path.
            if (NavMesh.SamplePosition(destination, out NavMeshHit snap, 4f, NavMesh.AllAreas))
                destination = snap.position;

            if (NavMesh.CalculatePath(transform.position, destination, NavMesh.AllAreas, _path)
                && _path.status != NavMeshPathStatus.PathInvalid
                && _path.corners != null
                && _path.corners.Length > 0)
            {
                _corners = _path.corners;
                _cornerIndex = _corners.Length > 1 ? 1 : 0;
            }
            else
            {
                _corners = null;
                _cornerIndex = 0;
            }
        }

        private bool FollowPath(float speed, float dt)
        {
            if (_corners == null || _corners.Length == 0 || _cornerIndex >= _corners.Length)
                return false;

            Vector3 target = _corners[_cornerIndex];
            Vector3 before = transform.position;
            Vector3 after = Vector3.MoveTowards(before, target, speed * dt);
            Vector3 delta = after - before;
            delta.y = 0f;

            if (delta.sqrMagnitude < 0.000001f)
            {
                _cornerIndex++;
                return true;
            }

            transform.position = after;
            _moveDirection = delta.normalized;

            if (Vector3.Distance(after, target) < 0.2f)
                _cornerIndex++;

            return true;
        }

        private void MoveDirect(Vector3 target, float speed, float dt)
        {
            Vector3 before = transform.position;
            Vector3 flat = target - before;
            flat.y = 0f;

            if (flat.sqrMagnitude < 0.0001f)
                return;

            Vector3 direction = flat.normalized;
            transform.position = before + direction * (speed * dt);
            _moveDirection = direction;
        }

        private void RotateTowardsMovement(float dt, float rate)
        {
            Vector3 flat = _moveDirection;
            flat.y = 0f;
            if (flat.sqrMagnitude < 0.001f)
                return;

            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat.normalized, Vector3.up), rate * dt);
        }

        private void FaceTowards(Vector3 point, float dt, float rate)
        {
            Vector3 flat = point - transform.position;
            flat.y = 0f;
            if (flat.sqrMagnitude < 0.001f)
                return;

            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat.normalized, Vector3.up), rate * dt);
        }

        // ------------------------------------------------------------------
        // Audio / hit flash
        // ------------------------------------------------------------------
        private void UpdateSound()
        {
            if (_audio == null)
                _audio = GetComponent<AudioSource>();
            if (_audio == null)
                return;

            if (_authority)
            {
                if (Time.time >= _nextSound && CowPlugin.CowClip != null)
                {
                    float pause = Random.Range(CowPlugin.SoundPauseMin.Value, Mathf.Max(CowPlugin.SoundPauseMin.Value, CowPlugin.SoundPauseMax.Value));
                    _nextSound = Time.time + CowPlugin.CowClip.length + pause;
                    _soundCounter++;
                    PlayLocal();
                }
            }
            else if (_netSound != _soundSeen)
            {
                if (CowPlugin.CowClip != null)
                {
                    _soundSeen = _netSound;
                    PlayLocal();
                }
            }
        }

        private void PlayLocal()
        {
            if (_audio == null || CowPlugin.CowClip == null)
                return;

            _audio.Stop();
            _audio.clip = CowPlugin.CowClip;
            _audio.volume = CowPlugin.SoundVolume.Value;
            _audio.Play();
        }

        private void UpdateFlash(float dt)
        {
            if (_material == null || !_material.HasProperty("_Color"))
                return;

            if (_flash > 0f)
                _flash = Mathf.Max(0f, _flash - dt);

            _material.color = Color.Lerp(Color.white, new Color(1f, 0.25f, 0.25f), _flash / 0.18f);
        }

        // ------------------------------------------------------------------
        // Photon
        // ------------------------------------------------------------------
        public void OnPhotonSerializeView(PhotonStream stream, PhotonMessageInfo info)
        {
            if (_isTemplate)
                return;

            if (stream.IsWriting)
            {
                stream.SendNext((byte)_state);
                stream.SendNext(transform.position);
                stream.SendNext(transform.rotation);
                stream.SendNext(_rampage);
                stream.SendNext(_health);
                stream.SendNext(_maxHealth);
                stream.SendNext(_soundCounter);
                stream.SendNext(_hurtCounter);
                stream.SendNext(_holderViewId);
            }
            else
            {
                _netState = (byte)stream.ReceiveNext();
                _netPosition = (Vector3)stream.ReceiveNext();
                _netRotation = (Quaternion)stream.ReceiveNext();
                _netRampage = (bool)stream.ReceiveNext();
                _netHealth = (int)stream.ReceiveNext();
                _netMaxHealth = (int)stream.ReceiveNext();
                _netSound = (byte)stream.ReceiveNext();
                _netHurt = (byte)stream.ReceiveNext();
                _netHolder = (int)stream.ReceiveNext();
                _receivedState = true;
            }
        }
    }
}
