using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace MattMod
{
    public class MattBrain : MonoBehaviour
    {
        public static readonly List<MattBrain> ActiveMatts = new List<MattBrain>();

        private enum AIState
        {
            Spawn,
            Roam,
            Warning,
            Charge,
            Swing,
            WalkAway
        }

        public Enemy Enemy { get; private set; }
        public EnemyParent EnemyParent { get; private set; }
        public MattVisualController Visuals { get; private set; }
        public int ViewID => Enemy != null && Enemy.PhotonView != null ? Enemy.PhotonView.ViewID : 0;
        public Transform BodyTransform => Enemy != null && Enemy.Rigidbody != null ? Enemy.Rigidbody.transform : transform;

        private AIState _state = AIState.Spawn;
        private float _stateTimer;
        private float _visionPollTimer;
        private float _losLostTimer;
        private float _globalTargetCooldown;
        private bool _swingHitSent;
        private int _roamPickCounter;

        private PlayerAvatar _target;
        private Vector3 _lastTargetPos;
        private Vector3 _roamDest;
        private bool _hasRoamDest;
        private string _lastBlockReason = "";

        private readonly Dictionary<int, float> _playerCooldowns = new Dictionary<int, float>();
        private Collider[] _ownColliders;
        private LayerMask _sightMask;
        private int _playerLayer = -1;
        private int _ignoreRaycastLayer = -1;

        private Vector3 _lastVisualPos;

        private void Awake()
        {
            EnemyParent = GetComponentInParent<EnemyParent>();
            Enemy = EnemyParent != null ? EnemyParent.Enemy : GetComponent<Enemy>();
            Visuals = EnemyParent != null ? EnemyParent.GetComponentInChildren<MattVisualController>(true) : GetComponentInChildren<MattVisualController>(true);
            _ownColliders = EnemyParent != null ? EnemyParent.GetComponentsInChildren<Collider>(true) : GetComponentsInChildren<Collider>(true);
            _playerLayer = LayerMask.NameToLayer("Player");
            _ignoreRaycastLayer = LayerMask.NameToLayer("Ignore Raycast");
        }

        private void OnEnable()
        {
            if (!ActiveMatts.Contains(this))
                ActiveMatts.Add(this);
            _lastVisualPos = BodyTransform.position;
            _state = AIState.Spawn;
            _stateTimer = 0f;
            _losLostTimer = 0f;
            _swingHitSent = false;
            _target = null;
            _hasRoamDest = false;
            if (Visuals != null)
                Visuals.SetAnimState(MattAnimState.Roam);
        }

        private void OnDisable()
        {
            ActiveMatts.Remove(this);
        }

        private void Start()
        {
            if (Visuals == null && EnemyParent != null)
                Visuals = EnemyParent.GetComponentInChildren<MattVisualController>(true);
            if (_ownColliders == null || _ownColliders.Length == 0)
                _ownColliders = EnemyParent != null ? EnemyParent.GetComponentsInChildren<Collider>(true) : GetComponentsInChildren<Collider>(true);

            // Use R.E.P.O.'s own Enemy.VisionMask (only walls/solid obstacles, never player capsules or triggers!)
            if (Enemy != null && Enemy.VisionMask.value != 0)
            {
                _sightMask = Enemy.VisionMask;
            }
            else
            {
                _sightMask = LayerMask.GetMask("Default", "PhysGrabObject", "PhysGrabObjectHinge", "StaticGrabObject");
                if (_sightMask.value == 0)
                    _sightMask = 1; // Default layer only
            }
            // Strip Player & Ignore Raycast layers from sight mask just in case
            if (_playerLayer >= 0) _sightMask &= ~(1 << _playerLayer);
            if (_ignoreRaycastLayer >= 0) _sightMask &= ~(1 << _ignoreRaycastLayer);

            var animalAnim = EnemyParent != null ? EnemyParent.GetComponentInChildren<EnemyAnimalAnim>(true) : null;
            if (animalAnim != null)
                animalAnim.enabled = false;

            if (SemiFunc.IsMasterClientOrSingleplayer())
            {
                EnterState(AIState.Spawn);
                Plugin.Log.LogInfo($"[Matt] Spawned and active at {BodyTransform.position} (viewId={ViewID}, sightMask=0x{_sightMask.value:X})");
            }
        }

        public void ApplySyncedVisualState(MattAnimState animState)
        {
            if (Visuals != null)
                Visuals.SetAnimState(animState);
        }

        public void TriggerSwingVisual()
        {
            if (Visuals != null)
                Visuals.TriggerSwing();
        }

        private void Update()
        {
            if (Enemy == null) return;

            float dt = Time.deltaTime;
            if (Visuals != null && dt > 0.0001f)
            {
                Vector3 curPos = BodyTransform.position;
                Vector3 delta = curPos - _lastVisualPos;
                delta.y = 0f;
                float horizSpeed = delta.magnitude / dt;
                _lastVisualPos = curPos;
                Visuals.TickVisual(horizSpeed, dt);
            }

            if (!SemiFunc.IsMasterClientOrSingleplayer()) return;
            if (Enemy.Health != null && Enemy.Health.dead) return;
            if (Enemy.IsStunned()) return;
            if (Enemy.Rigidbody != null && Enemy.Rigidbody.grabbed) return;
            if (Enemy.NavMeshAgent == null || Enemy.NavMeshAgent.Agent == null) return;

            _stateTimer += dt;
            if (_globalTargetCooldown > 0f)
                _globalTargetCooldown -= dt;

            switch (_state)
            {
                case AIState.Spawn:
                    TickSpawn();
                    break;
                case AIState.Roam:
                    TickRoam(dt);
                    break;
                case AIState.Warning:
                    TickWarning(dt);
                    break;
                case AIState.Charge:
                    TickCharge(dt);
                    break;
                case AIState.Swing:
                    TickSwing();
                    break;
                case AIState.WalkAway:
                    TickWalkAway(dt);
                    break;
            }
        }

        private void EnterState(AIState next)
        {
            AIState prev = _state;
            _state = next;
            _stateTimer = 0f;
            _losLostTimer = 0f;
            _swingHitSent = false;

            Plugin.Log.LogInfo($"[Matt:{ViewID}] State: {prev} -> {next}" + (_target != null ? $" (target={_target.playerName})" : ""));

            MattAnimState animState = next switch
            {
                AIState.Warning => MattAnimState.Warning,
                AIState.Charge => MattAnimState.Charge,
                AIState.Swing => MattAnimState.Swing,
                AIState.WalkAway => MattAnimState.WalkAway,
                _ => MattAnimState.Roam
            };
            // Always update local visuals immediately (works in both SP with viewId=0 and MP)
            ApplySyncedVisualState(animState);
            MattNetwork.SendMattState(this, animState);

            switch (next)
            {
                case AIState.Roam:
                    _target = null;
                    _hasRoamDest = false;
                    Enemy.CurrentState = EnemyState.Roaming;
                    PickNewRoamPoint(awayFrom: null);
                    break;

                case AIState.Warning:
                    Enemy.CurrentState = EnemyState.ChaseBegin;
                    if (Enemy.NavMeshAgent.Agent.isOnNavMesh)
                    {
                        Enemy.NavMeshAgent.ResetPath();
                        Enemy.NavMeshAgent.Stop(0.25f);
                    }
                    if (_target != null)
                        _lastTargetPos = GetPlayerCenter(_target);
                    MattNetwork.SendNiceShot(this, BodyTransform.position);
                    break;

                case AIState.Charge:
                    Enemy.CurrentState = EnemyState.Chase;
                    if (_target != null)
                        Enemy.SetChaseTarget(_target);
                    break;

                case AIState.Swing:
                    Enemy.CurrentState = EnemyState.Chase;
                    if (Enemy.NavMeshAgent.Agent.isOnNavMesh)
                    {
                        Enemy.NavMeshAgent.ResetPath();
                        Enemy.NavMeshAgent.Stop(0.5f);
                    }
                    break;

                case AIState.WalkAway:
                    Vector3 awayOrigin = _target != null ? GetPlayerCenter(_target) : BodyTransform.position;
                    _target = null;
                    _hasRoamDest = false;
                    Enemy.CurrentState = EnemyState.Roaming;
                    PickNewRoamPoint(awayFrom: awayOrigin);
                    break;
            }
        }

        private void TickSpawn()
        {
            if (_stateTimer >= 0.6f)
                EnterState(AIState.Roam);
        }

        private void TickRoam(float dt)
        {
            float roamSpd = MattConfig.RoamSpeed.Value;
            Enemy.NavMeshAgent.OverrideAgent(roamSpd, 10f, 0.2f);

            if (!_hasRoamDest || _stateTimer > 11f)
            {
                PickNewRoamPoint(awayFrom: null);
                _stateTimer = 0f;
            }

            if (_hasRoamDest && Enemy.NavMeshAgent.Agent.isOnNavMesh)
            {
                Enemy.NavMeshAgent.SetDestination(_roamDest);
                FaceMovementOrPoint(_roamDest, dt, 7f);

                Vector3 flat = _roamDest - BodyTransform.position;
                flat.y = 0f;
                if (flat.sqrMagnitude < 1.8f * 1.8f)
                {
                    PickNewRoamPoint(awayFrom: null);
                    _stateTimer = 0f;
                }
            }

            // Aggressive player scan
            if (_globalTargetCooldown <= 0f)
            {
                _visionPollTimer += dt;
                if (_visionPollTimer >= 0.12f)
                {
                    _visionPollTimer = 0f;
                    var seen = FindVisiblePlayer();
                    if (seen != null)
                    {
                        _target = seen;
                        EnterState(AIState.Warning);
                    }
                }
            }
        }

        private void TickWarning(float dt)
        {
            if (Enemy.NavMeshAgent.Agent.isOnNavMesh)
                Enemy.NavMeshAgent.Stop(0.15f);

            if (_target == null || _target.isDisabled)
            {
                EnterState(AIState.WalkAway);
                return;
            }

            bool visibleNow = CanSeePlayer(_target, checkHiding: true, checkFov: false);
            if (visibleNow)
                _lastTargetPos = GetPlayerCenter(_target);

            if (Enemy.Rigidbody != null)
                Enemy.Rigidbody.OverrideFollowRotation(0.25f, 14f);
            FacePoint(_lastTargetPos, dt, 14f);

            if (_stateTimer >= MattConfig.WarningDuration.Value)
            {
                bool stillVisible = CanSeePlayer(_target, checkHiding: true, checkFov: false);
                float dist = Vector3.Distance(BodyTransform.position, GetPlayerCenter(_target));
                if (stillVisible)
                {
                    Plugin.Log.LogInfo($"[Matt:{ViewID}] 3s warning expired — '{_target.playerName}' STILL IN SIGHT (dist={dist:F1}m)! CHARGING!");
                    EnterState(AIState.Charge);
                }
                else
                {
                    Plugin.Log.LogInfo($"[Matt:{ViewID}] 3s warning expired — '{_target.playerName}' hid in time (dist={dist:F1}m, reason={_lastBlockReason}). Walking away.");
                    SetPlayerCooldown(_target, 4.0f);
                    _globalTargetCooldown = 1.5f;
                    EnterState(AIState.WalkAway);
                }
            }
        }

        private void TickCharge(float dt)
        {
            if (_target == null || _target.isDisabled)
            {
                EnterState(AIState.WalkAway);
                return;
            }

            float chargeSpd = MattConfig.ChargeSpeed.Value;
            Enemy.NavMeshAgent.OverrideAgent(chargeSpd, 35f, 0.25f);
            if (Enemy.Rigidbody != null)
            {
                Enemy.Rigidbody.OverrideFollowPosition(0.25f, chargeSpd * 1.4f, 22f);
                Enemy.Rigidbody.OverrideFollowRotation(0.25f, 18f);
            }

            Vector3 targetPos = GetPlayerCenter(_target);
            Vector3 myPos = BodyTransform.position;

            // Continuously pursue target's live position
            Vector3 navGoal = targetPos;
            if (NavMesh.SamplePosition(targetPos, out NavMeshHit hit, 3.5f, NavMesh.AllAreas))
                navGoal = hit.position;
            if (Enemy.NavMeshAgent.Agent.isOnNavMesh)
                Enemy.NavMeshAgent.SetDestination(navGoal);
            FacePoint(targetPos, dt, 18f);

            // Check bat swing reach
            Vector3 toTarget = targetPos - myPos;
            float horizDist = new Vector2(toTarget.x, toTarget.z).magnitude;
            float vertDist = Mathf.Abs(toTarget.y);

            if (horizDist <= MattConfig.BatHitRange.Value && vertDist <= 2.3f)
            {
                EnterState(AIState.Swing);
                return;
            }

            // Track LOS during chase
            if (CanSeePlayer(_target, checkHiding: false, checkFov: false))
                _losLostTimer = 0f;
            else
                _losLostTimer += dt;

            if (_stateTimer >= MattConfig.ChargeTimeout.Value || _losLostTimer >= 5.0f)
            {
                Plugin.Log.LogInfo($"[Matt:{ViewID}] Charge gave up (t={_stateTimer:F1}s, losLost={_losLostTimer:F1}s, dist={horizDist:F1}m). Walking away.");
                SetPlayerCooldown(_target, 5.0f);
                EnterState(AIState.WalkAway);
            }
        }

        private void TickSwing()
        {
            if (Enemy.NavMeshAgent.Agent.isOnNavMesh)
                Enemy.NavMeshAgent.Stop(0.15f);

            if (Enemy.Rigidbody != null)
                Enemy.Rigidbody.OverrideFollowRotation(0.25f, 18f);
            if (_target != null && !_target.isDisabled)
                FacePoint(GetPlayerCenter(_target), Time.deltaTime, 20f);

            // Trigger bat impact right at 0.08s into the swing
            if (!_swingHitSent && _stateTimer >= 0.08f)
            {
                _swingHitSent = true;
                if (_target != null && !_target.isDisabled)
                {
                    Vector3 targetPos = GetPlayerCenter(_target);
                    Vector3 myPos = BodyTransform.position;
                    Vector3 flatDir = targetPos - myPos;
                    flatDir.y = 0f;
                    if (flatDir.sqrMagnitude < 0.001f)
                        flatDir = BodyTransform.forward;
                    flatDir.Normalize();

                    Vector3 launchDir = (flatDir + Vector3.up * 0.45f).normalized;
                    int targetViewId = _target.photonView != null ? _target.photonView.ViewID : 0;

                    Plugin.Log.LogInfo($"[Matt:{ViewID}] BAT HIT on '{_target.playerName}' (viewId={targetViewId})! launchDir={launchDir}");
                    TriggerSwingVisual();
                    MattNetwork.SendSwingHit(this, _target, targetViewId, targetPos, launchDir);
                    SetPlayerCooldown(_target, MattConfig.PostHitPlayerCooldown.Value);
                    _globalTargetCooldown = 5.0f;
                }
            }

            if (_stateTimer >= 0.72f)
            {
                EnterState(AIState.WalkAway);
            }
        }

        private void TickWalkAway(float dt)
        {
            float roamSpd = MattConfig.RoamSpeed.Value;
            Enemy.NavMeshAgent.OverrideAgent(roamSpd, 10f, 0.2f);

            if (_hasRoamDest && Enemy.NavMeshAgent.Agent.isOnNavMesh)
            {
                Enemy.NavMeshAgent.SetDestination(_roamDest);
                FaceMovementOrPoint(_roamDest, dt, 6f);
            }

            Vector3 flat = _roamDest - BodyTransform.position;
            flat.y = 0f;
            if (_stateTimer >= MattConfig.WalkAwayDuration.Value || (_hasRoamDest && flat.sqrMagnitude < 2.0f * 2.0f && _stateTimer >= 2.5f))
            {
                EnterState(AIState.Roam);
            }
        }

        private PlayerAvatar FindVisiblePlayer()
        {
            var players = SemiFunc.PlayerGetAll();
            if (players == null || players.Count == 0) return null;

            PlayerAvatar best = null;
            float bestDistSq = float.MaxValue;
            Vector3 myPos = BodyTransform.position;

            foreach (var p in players)
            {
                if (p == null || p.isDisabled) continue;
                if (IsPlayerOnCooldown(p)) continue;

                float dSq = (GetPlayerCenter(p) - myPos).sqrMagnitude;
                if (dSq >= bestDistSq) continue;

                if (CanSeePlayer(p, checkHiding: true, checkFov: true))
                {
                    best = p;
                    bestDistSq = dSq;
                }
            }
            return best;
        }

        private bool CanSeePlayer(PlayerAvatar player, bool checkHiding, bool checkFov)
        {
            _lastBlockReason = "none";
            if (player == null || player.isDisabled)
            {
                _lastBlockReason = "player_disabled";
                return false;
            }

            Vector3 eyePos = BodyTransform.position + Vector3.up * 1.35f;
            Vector3 headPos = GetPlayerVisionPoint(player);
            Vector3 toPlayer = headPos - eyePos;
            float dist = toPlayer.magnitude;

            float maxRange = checkFov ? MattConfig.VisionRange.Value : MattConfig.VisionRange.Value * 1.35f;
            if (dist > maxRange)
            {
                _lastBlockReason = $"out_of_range({dist:F1}m>{maxRange:F1}m)";
                return false;
            }

            // Aggressive wide awareness: 360 deg within 8m, wide 210 deg cone beyond 8m
            if (checkFov && dist > 8.0f)
            {
                Vector3 fwd = BodyTransform.forward;
                fwd.y = 0f;
                Vector3 flatTo = new Vector3(toPlayer.x, 0f, toPlayer.z);
                if (fwd.sqrMagnitude > 0.001f && flatTo.sqrMagnitude > 0.001f)
                {
                    float dot = Vector3.Dot(fwd.normalized, flatTo.normalized);
                    if (dot < -0.25f)
                    {
                        _lastBlockReason = $"outside_fov(dot={dot:F2})";
                        return false;
                    }
                }
            }

            // If checking hiding: crawling/crouching tucked directly underneath solid furniture/table (0.15m..0.85m above head) hides you!
            if (checkHiding && (player.isCrawling || player.isCrouching) && dist > 2.5f)
            {
                if (HasOverheadCover(headPos, player, out string coverName))
                {
                    _lastBlockReason = $"overhead_cover('{coverName}')";
                    return false;
                }
            }

            // Check clear ray to head/vision point
            if (HasClearRay(eyePos, headPos, player, out string block1))
                return true;

            // Also check chest and waist if not crawling (so partial cover that doesn't hide your body won't save you)
            if (!player.isCrawling && player.playerTransform != null)
            {
                Vector3 basePos = player.playerTransform.position;
                Vector3 chestPos = basePos + Vector3.up * (player.isCrouching ? 0.5f : 0.95f);
                if (HasClearRay(eyePos, chestPos, player, out string block2))
                    return true;

                if (!player.isCrouching)
                {
                    Vector3 waistPos = basePos + Vector3.up * 0.45f;
                    if (HasClearRay(eyePos, waistPos, player, out string block3))
                        return true;
                }
            }

            _lastBlockReason = block1;
            return false;
        }

        private bool HasOverheadCover(Vector3 playerHeadPos, PlayerAvatar player, out string coverName)
        {
            coverName = "";
            Vector3 origin = playerHeadPos + Vector3.up * 0.12f;
            var hits = Physics.RaycastAll(origin, Vector3.up, 0.80f, _sightMask, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
            {
                if (h.collider == null) continue;
                if (IsIgnoredSightCollider(h.collider, player)) continue;
                coverName = h.collider.name;
                return true;
            }
            return false;
        }

        private bool HasClearRay(Vector3 from, Vector3 to, PlayerAvatar player, out string blockedBy)
        {
            blockedBy = "";
            Vector3 delta = to - from;
            float dist = delta.magnitude;
            if (dist < 0.25f) return true;

            // Stop ray slightly short (0.35m) of player's center so any collider wrapping the player never self-blocks
            float checkDist = Mathf.Max(0.1f, dist - 0.35f);
            var hits = Physics.RaycastAll(from, delta / dist, checkDist, _sightMask, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
            {
                if (h.collider == null) continue;
                if (IsIgnoredSightCollider(h.collider, player)) continue;
                blockedBy = $"'{h.collider.name}'(layer={LayerMask.LayerToName(h.collider.gameObject.layer)},d={h.distance:F1}m)";
                return false;
            }
            return true;
        }

        private bool IsIgnoredSightCollider(Collider col, PlayerAvatar player)
        {
            if (col == null) return true;
            if (col.isTrigger) return true;

            int layer = col.gameObject.layer;
            if (layer == _playerLayer || layer == _ignoreRaycastLayer) return true;

            // Ignore Matt's own colliders
            if (_ownColliders != null)
            {
                for (int i = 0; i < _ownColliders.Length; i++)
                {
                    if (_ownColliders[i] == col) return true;
                }
            }
            if (EnemyParent != null && col.transform.IsChildOf(EnemyParent.transform)) return true;

            // Ignore ALL player-owned colliders (PlayerAvatar, PlayerController, PlayerTumble, PlayerCollision, etc.)
            if (col.GetComponentInParent<PlayerAvatar>() != null) return true;
            if (col.GetComponentInParent<PlayerController>() != null) return true;
            if (col.GetComponentInParent<PlayerTumble>() != null) return true;
            if (col.GetComponentInParent<PlayerCollision>() != null) return true;
            if (col.GetComponentInParent<PlayerVisionTarget>() != null) return true;

            if (player != null)
            {
                if (col.transform.IsChildOf(player.transform)) return true;
                if (player.tumble != null && col.transform.IsChildOf(player.tumble.transform)) return true;
                if (player.isLocal && PlayerController.instance != null && col.transform.IsChildOf(PlayerController.instance.transform))
                    return true;
            }

            return false;
        }

        private Vector3 GetPlayerVisionPoint(PlayerAvatar player)
        {
            if (player.isTumbling && player.tumble != null && player.tumble.rb != null)
                return player.tumble.rb.position;

            if (player.PlayerVisionTarget != null && player.PlayerVisionTarget.VisionTransform != null)
                return player.PlayerVisionTarget.VisionTransform.position;

            float h = player.isCrawling ? 0.30f : (player.isCrouching ? 0.68f : 1.30f);
            return (player.playerTransform != null ? player.playerTransform.position : player.transform.position) + Vector3.up * h;
        }

        private Vector3 GetPlayerCenter(PlayerAvatar player)
        {
            if (player.isTumbling && player.tumble != null && player.tumble.rb != null)
                return player.tumble.rb.position;
            return (player.playerTransform != null ? player.playerTransform.position : player.transform.position) + Vector3.up * 0.65f;
        }

        private void PickNewRoamPoint(Vector3? awayFrom)
        {
            var lg = LevelGenerator.Instance;
            if (lg == null || lg.LevelPathPoints == null || lg.LevelPathPoints.Count == 0)
                return;

            var points = lg.LevelPathPoints;
            Vector3 myPos = BodyTransform.position;
            LevelPoint best = null;
            float bestScore = -1f;

            // When roaming normally (not walking away), stalk toward an active player ~65% of the time so Matt hunts you!
            if (!awayFrom.HasValue)
            {
                _roamPickCounter++;
                if (_roamPickCounter % 3 != 0)
                {
                    var targetPlayer = PickRandomActivePlayer();
                    if (targetPlayer != null)
                    {
                        Vector3 pPos = GetPlayerCenter(targetPlayer);
                        float closestScore = float.MaxValue;
                        for (int tries = 0; tries < 28; tries++)
                        {
                            var lp = points[Random.Range(0, points.Count)];
                            if (lp == null || lp.Truck) continue;
                            float dToPlayer = Vector3.Distance(lp.transform.position, pPos);
                            float dToMe = Vector3.Distance(lp.transform.position, myPos);
                            if (dToMe < 3.5f) continue;
                            // Prefer points 3m..16m from the player so Matt walks into their area
                            float score = Mathf.Abs(dToPlayer - 7.0f);
                            if (score < closestScore)
                            {
                                closestScore = score;
                                best = lp;
                            }
                        }
                    }
                }
            }

            if (best == null)
            {
                for (int tries = 0; tries < 24; tries++)
                {
                    var lp = points[Random.Range(0, points.Count)];
                    if (lp == null || lp.Truck) continue;

                    float distFromMe = Vector3.Distance(lp.transform.position, myPos);
                    if (distFromMe < 4f) continue;

                    if (awayFrom.HasValue)
                    {
                        float distAway = Vector3.Distance(lp.transform.position, awayFrom.Value);
                        if (distAway > bestScore)
                        {
                            bestScore = distAway;
                            best = lp;
                        }
                    }
                    else
                    {
                        best = lp;
                        break;
                    }
                }
            }

            if (best != null)
            {
                Vector3 pos = best.transform.position;
                if (NavMesh.SamplePosition(pos, out NavMeshHit hit, 3f, NavMesh.AllAreas))
                    pos = hit.position;
                _roamDest = pos;
                _hasRoamDest = true;
            }
        }

        private PlayerAvatar PickRandomActivePlayer()
        {
            var players = SemiFunc.PlayerGetAll();
            if (players == null || players.Count == 0) return null;
            var alive = new List<PlayerAvatar>(players.Count);
            foreach (var p in players)
            {
                if (p != null && !p.isDisabled && !IsPlayerOnCooldown(p))
                    alive.Add(p);
            }
            if (alive.Count == 0) return null;
            return alive[Random.Range(0, alive.Count)];
        }

        private void FaceMovementOrPoint(Vector3 fallbackPoint, float dt, float speed)
        {
            Vector3 dir = Vector3.zero;
            if (Enemy.NavMeshAgent != null && Enemy.NavMeshAgent.Agent != null && Enemy.NavMeshAgent.Agent.velocity.sqrMagnitude > 0.05f)
                dir = Enemy.NavMeshAgent.Agent.velocity;
            else
                dir = fallbackPoint - BodyTransform.position;

            FaceDirection(dir, dt, speed);
        }

        private void FacePoint(Vector3 point, float dt, float speed)
        {
            FaceDirection(point - BodyTransform.position, dt, speed);
        }

        private void FaceDirection(Vector3 dir, float dt, float turnSpeed)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) return;
            Quaternion targetRot = Quaternion.LookRotation(dir.normalized, Vector3.up);
            if (Enemy.Rigidbody != null && Enemy.Rigidbody.followTarget != null)
            {
                Enemy.Rigidbody.followTarget.rotation = Quaternion.Slerp(
                    Enemy.Rigidbody.followTarget.rotation,
                    targetRot,
                    Mathf.Clamp01(dt * turnSpeed));
            }
        }

        private void SetPlayerCooldown(PlayerAvatar player, float seconds)
        {
            if (player == null) return;
            _playerCooldowns[player.GetInstanceID()] = Time.time + seconds;
        }

        private bool IsPlayerOnCooldown(PlayerAvatar player)
        {
            if (player == null) return true;
            return _playerCooldowns.TryGetValue(player.GetInstanceID(), out float until) && Time.time < until;
        }
    }
}
