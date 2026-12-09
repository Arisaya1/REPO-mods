using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;
using UnityEngine.AI;

namespace CondomMod
{
    /// <summary>
    /// The condom's behaviour, riding on a vanilla Animal enemy.
    /// Host: waddles between level points, counts hits (players, thrown objects, slams, other
    ///       enemies), lures enemies over now and then, and pops it after the last hit.
    /// Every client: draws the inflation / waddle / jiggle, plays the sounds, and on the pop
    ///       sprays the goo puddle from the same seed so everyone gets the same puddle.
    /// </summary>
    public class CondomBrain : MonoBehaviour
    {
        internal static readonly List<CondomBrain> All = new List<CondomBrain>();
        internal static readonly HashSet<EnemyAnimal> Animals = new HashSet<EnemyAnimal>();
        internal static readonly Dictionary<EnemyHealth, CondomBrain> ByHealth = new Dictionary<EnemyHealth, CondomBrain>();
        internal static readonly HashSet<EnemyParent> Parents = new HashSet<EnemyParent>();

        /// <summary>Set while the pop kills it, so the hurt patch lets that one through.</summary>
        internal static bool AllowDamage;

        private const byte SoundSqueak = 0, SoundPop = 1;

        internal Enemy enemy;
        internal EnemyParent parent;
        internal EnemyHealth health;
        private EnemyRigidbody _body;
        private EnemyNavMeshAgent _agent;
        private EnemyAnimal _animal;
        private PhotonView _view;
        private Transform _pivot;
        private MeshRenderer _renderer;
        private Material _material;
        private BoxCollider _box;
        private Vector3 _boxSize, _boxFloor;
        private readonly List<Renderer> _vanillaRenderers = new List<Renderer>();

        // Synced state
        private int _hits;
        private bool _popped;
        private float _swellStart = -1f;

        // Host
        private bool _wasSpawned, _wasDead;
        private float _deathTime;
        internal float HitCooldown;
        private float _burstAt = -1f;
        private float _nextAttract;
        private float _bumpCheck;
        private readonly Dictionary<EnemyParent, float> _bumpCooldown = new Dictionary<EnemyParent, float>();
        private float _scurryUntil;
        private float _roamWait;
        private bool _hasRoamTarget;
        private Vector3 _roamTarget;
        private float _stuckCheck, _stuckSeconds;
        private Vector3 _stuckPos;

        // Visuals
        private Vector3 _lastPos;
        private float _speedSmoothed;
        private float _walkPhase;
        private float _jiggle, _jiggleVel;
        private float _flash;

        internal bool IsHost { get { return SemiFunc.IsMasterClientOrSingleplayer(); } }
        private bool IsNetworked { get { return SemiFunc.IsMultiplayer() && _view != null && _view.ViewID != 0; } }
        internal bool Alive { get { return parent != null && parent.Spawned && health != null && !health.dead && !_popped; } }
        internal Vector3 Position { get { return _body != null ? _body.transform.position : transform.position; } }
        internal int Hits { get { return _hits; } }

        private float InflateXZ { get { return 1f + _hits * CondomPlugin.GrowthPerHit.Value; } }
        private float InflateY { get { return 1f + _hits * CondomPlugin.GrowthPerHit.Value * 0.6f; } }

        private void Awake()
        {
            parent = GetComponentInParent<EnemyParent>();
            GameObject root = parent != null ? parent.gameObject : gameObject;
            enemy = root.GetComponentInChildren<Enemy>(true);
            health = root.GetComponentInChildren<EnemyHealth>(true);
            _body = root.GetComponentInChildren<EnemyRigidbody>(true);
            _animal = root.GetComponentInChildren<EnemyAnimal>(true);
            _view = GetComponent<PhotonView>();
            _agent = enemy != null ? enemy.NavMeshAgent : null;

            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r.gameObject.name == CondomEnemy.ModelName)
                {
                    _renderer = r as MeshRenderer;
                    _material = r.material; // own copy so flashes are per condom
                }
                else if (r is MeshRenderer || r is SkinnedMeshRenderer)
                    _vanillaRenderers.Add(r);
            }
            if (_renderer != null)
                _pivot = _renderer.transform.parent;

            if (_body != null)
            {
                Transform t = _body.transform.Find("BodyCollider");
                _box = t != null ? t.GetComponent<BoxCollider>() : null;
                if (_box != null)
                {
                    _boxSize = _box.size;
                    _boxFloor = _box.center - new Vector3(0f, _box.size.y * 0.5f, 0f);
                }
            }

            if (_animal != null) Animals.Add(_animal);
            if (health != null) ByHealth[health] = this;
            if (parent != null) Parents.Add(parent);
            All.Add(this);
        }

        private void OnDestroy()
        {
            All.Remove(this);
            if (_animal != null) Animals.Remove(_animal);
            if (health != null) ByHealth.Remove(health);
            if (parent != null) Parents.Remove(parent);
        }

        // ------------------------------------------------------------------
        // Update
        // ------------------------------------------------------------------
        private void Update()
        {
            if (parent == null || health == null)
                return;
            if (_agent == null && enemy != null)
                _agent = enemy.NavMeshAgent;

            bool spawned = parent.Spawned;
            if (spawned && !_wasSpawned)
                OnSpawned();
            _wasSpawned = spawned;

            bool dead = health.dead;
            if (dead && !_wasDead)
                _deathTime = Time.time;
            _wasDead = dead;

            // Safety: if the game did not despawn it after dying, do it ourselves.
            if (dead && IsHost && spawned && Time.time - _deathTime > 3f)
            {
                _deathTime = Time.time;
                parent.Despawn();
            }

            if (!spawned || dead || !IsHost)
                return;

            HitCooldown -= Time.deltaTime;

            if (_burstAt > 0f)
            {
                if (Time.time >= _burstAt)
                {
                    _burstAt = -1f;
                    HostBurst();
                }
                return; // stands still and shakes while swelling
            }

            if (_popped)
                return;

            CheckEnemyBumps();
            UpdateAttract();

            bool grabbed = _body != null && _body.grabbed;
            if (_agent == null || grabbed || (enemy != null && enemy.IsStunned()))
                return;

            Think();
        }

        private void LateUpdate()
        {
            // The vanilla Animal stays invisible no matter what the game toggles.
            for (int i = 0; i < _vanillaRenderers.Count; i++)
            {
                Renderer r = _vanillaRenderers[i];
                if (r != null && r.enabled)
                    r.enabled = false;
            }

            UpdateVisuals();
        }

        private void OnSpawned()
        {
            _hits = 0;
            _popped = false;
            _swellStart = -1f;
            _burstAt = -1f;
            _hasRoamTarget = false;
            _jiggle = _jiggleVel = 0f;
            _lastPos = Position;
            _nextAttract = Time.time + Random.Range(4f, CondomPlugin.AttractInterval.Value);
            _bumpCooldown.Clear();
            if (_renderer != null)
                _renderer.enabled = true;
            ApplyColliderSize();
        }

        // ------------------------------------------------------------------
        // Hits
        // ------------------------------------------------------------------
        /// <summary>Something tried to hurt it (called on whichever client saw the hit).</summary>
        internal void OnHurtAttempt()
        {
            if (IsHost)
                RegisterHit();
            else if (IsNetworked)
                _view.RPC(nameof(CondomHitRequestRPC), RpcTarget.MasterClient);
        }

        [PunRPC]
        public void CondomHitRequestRPC()
        {
            if (IsHost)
                RegisterHit();
        }

        /// <summary>Host: one more hit.</summary>
        internal void RegisterHit()
        {
            if (!Alive || _burstAt > 0f || _hits >= CondomPlugin.HitsToBurst.Value || HitCooldown > 0f)
                return;
            HitCooldown = 0.3f;

            int hits = _hits + 1;
            ApplyHits(hits);
            if (IsNetworked)
                _view.RPC(nameof(CondomHitsRPC), RpcTarget.Others, hits);

            if (hits >= CondomPlugin.HitsToBurst.Value)
            {
                _burstAt = Time.time + CondomPlugin.BurstDelay.Value;
                if (_agent != null)
                {
                    _agent.ResetPath();
                    _agent.Stop(CondomPlugin.BurstDelay.Value + 0.5f);
                }
            }
            else
            {
                _scurryUntil = Time.time + 2.5f; // startled: waddle off quickly
                _hasRoamTarget = false;
                _roamWait = 0f;
            }
        }

        [PunRPC]
        public void CondomHitsRPC(int hits)
        {
            ApplyHits(hits);
        }

        /// <summary>Every client: show the new size.</summary>
        private void ApplyHits(int hits)
        {
            if (hits <= _hits)
                return;
            _hits = hits;
            _jiggleVel += 9f;
            _flash = 0.25f;
            ApplyColliderSize();

            Transform from = _body != null ? _body.transform : transform;
            if (hits >= CondomPlugin.HitsToBurst.Value)
            {
                _swellStart = Time.time;
                if (CondomPlugin.Swell != null && CondomPlugin.BurstDelay.Value > 0.05f)
                    ModAudio.Play(CondomPlugin.Swell, from, from.position, CondomPlugin.SoundVolume.Value, CondomPlugin.SoundRange.Value,
                        CondomPlugin.Swell.length / Mathf.Max(0.1f, CondomPlugin.BurstDelay.Value));
            }
            else
            {
                PlaySound(SoundSqueak, hits, 0.9f + 0.09f * hits);
            }
        }

        private void ApplyColliderSize()
        {
            if (_box == null)
                return;
            float xz = Mathf.Min(InflateXZ, 1.9f), y = Mathf.Min(InflateY, 1.6f);
            _box.size = new Vector3(_boxSize.x * xz, _boxSize.y * y, _boxSize.z * xz);
            _box.center = _boxFloor + new Vector3(0f, _box.size.y * 0.5f, 0f);
        }

        /// <summary>Host: other (non-condom) enemies touching it count as hitting it.</summary>
        private void CheckEnemyBumps()
        {
            if (!CondomPlugin.EnemiesHitIt.Value)
                return;
            _bumpCheck -= Time.deltaTime;
            if (_bumpCheck > 0f)
                return;
            _bumpCheck = 0.25f;

            EnemyDirector director = EnemyDirector.instance;
            if (director == null || director.enemiesSpawned == null)
                return;

            float reach = CondomModel.BodyRadius * CondomPlugin.ModelScale.Value * InflateXZ + 0.9f;
            Vector3 me = Position;
            foreach (EnemyParent other in director.enemiesSpawned)
            {
                if (other == null || other == parent || !other.Spawned || Parents.Contains(other) || other.Enemy == null)
                    continue;
                Transform t = other.Enemy.CenterTransform != null ? other.Enemy.CenterTransform : other.Enemy.transform;
                Vector3 d = t.position - me;
                if (Mathf.Abs(d.y) > 2.5f || new Vector2(d.x, d.z).magnitude > reach)
                    continue;
                if (_bumpCooldown.TryGetValue(other, out float until) && Time.time < until)
                    continue;
                _bumpCooldown[other] = Time.time + 1.5f;
                RegisterHit();
                return;
            }
        }

        /// <summary>Host: a loud squeak that makes nearby enemies come and investigate.</summary>
        private void UpdateAttract()
        {
            if (!CondomPlugin.AttractEnemies.Value || Time.time < _nextAttract)
                return;
            _nextAttract = Time.time + CondomPlugin.AttractInterval.Value * Random.Range(0.8f, 1.25f);

            float pitch = Random.Range(0.8f, 1.1f);
            int index = Random.Range(0, 100);
            PlaySound(SoundSqueak, index, pitch);
            if (IsNetworked)
                _view.RPC(nameof(CondomSoundRPC), RpcTarget.Others, SoundSqueak, index, pitch);

            try
            {
                if (EnemyDirector.instance != null)
                    EnemyDirector.instance.SetInvestigate(Position, 25f, false);
            }
            catch (System.Exception e)
            {
                CondomPlugin.Log.LogWarning("SetInvestigate failed: " + e.Message);
            }
        }

        // ------------------------------------------------------------------
        // Pop
        // ------------------------------------------------------------------
        private void HostBurst()
        {
            int seed = Random.Range(1, int.MaxValue);
            Vector3 at = Position;
            Burst(at, seed);
            if (IsNetworked)
                _view.RPC(nameof(CondomBurstRPC), RpcTarget.Others, at, seed);

            // Dies for real (the game handles the death, the loot orb and the respawn timer).
            try
            {
                AllowDamage = true;
                health.Hurt(health.healthCurrent + 100, Vector3.up);
            }
            catch (System.Exception e)
            {
                CondomPlugin.Log.LogError($"Failed to kill the popped condom:\n{e}");
                parent.Despawn();
            }
            finally
            {
                AllowDamage = false;
            }
        }

        [PunRPC]
        public void CondomBurstRPC(Vector3 at, int seed)
        {
            Burst(at, seed);
        }

        /// <summary>Every client: hide the model, spray goo, bang.</summary>
        private void Burst(Vector3 at, int seed)
        {
            if (_popped)
                return;
            _popped = true;
            _hits = Mathf.Max(_hits, CondomPlugin.HitsToBurst.Value);

            float scale = CondomPlugin.ModelScale.Value;
            Vector3 center = at + Vector3.up * CondomModel.Height * scale * InflateY * 0.5f;
            if (_renderer != null)
                _renderer.enabled = false;

            Goo.Spawn(at, center, seed, Mathf.Clamp(scale, 0.5f, 2.5f));
            PlaySound(SoundPop, seed, 1f);

            // Shake and splatter for whoever is close.
            PlayerAvatar me = PlayerAvatar.instance;
            if (me != null)
            {
                float d = Vector3.Distance(me.transform.position, center);
                float radius = CondomPlugin.GooRadius.Value * scale;
                if (d < radius * 4f)
                    SemiFunc.CameraShake(Mathf.Lerp(4f, 0.5f, d / (radius * 4f)), 0.6f);
                if (d < radius * 1.3f)
                    Goo.TriggerScreenSplat(seed);
            }
        }

        // ------------------------------------------------------------------
        // Sounds
        // ------------------------------------------------------------------
        [PunRPC]
        public void CondomSoundRPC(byte kind, int index, float pitch)
        {
            PlaySound(kind, index, pitch);
        }

        private void PlaySound(byte kind, int index, float pitch)
        {
            Transform from = _body != null ? _body.transform : transform;
            float vol = CondomPlugin.SoundVolume.Value, range = CondomPlugin.SoundRange.Value;
            if (kind == SoundSqueak)
            {
                ModAudio.Play(CondomPlugin.Pick(CondomPlugin.Squeaks, index), from, from.position, vol, range, pitch);
            }
            else if (kind == SoundPop)
            {
                ModAudio.Play(CondomPlugin.Pick(CondomPlugin.Pops, index), null, from.position, vol, range * 2f, Random.Range(0.92f, 1.06f));
                ModAudio.Play(CondomPlugin.Pick(CondomPlugin.Splats, index), null, from.position, vol, range, Random.Range(0.9f, 1.05f));
            }
        }

        // ------------------------------------------------------------------
        // Walking (host)
        // ------------------------------------------------------------------
        private void Think()
        {
            float speed = CondomPlugin.WalkSpeed.Value / (1f + 0.08f * _hits);
            if (Time.time < _scurryUntil)
                speed *= 1.8f;
            _agent.OverrideAgent(speed, Mathf.Max(10f, speed * 4f), 0.3f);

            if (_roamWait > 0f)
                _roamWait -= Time.deltaTime;
            else
            {
                bool arrived = _hasRoamTarget && FlatDistance(Position, _roamTarget) < 1.5f;
                if (arrived)
                {
                    _hasRoamTarget = false;
                    _roamWait = Random.Range(1.5f, 5f); // stand around a bit
                    _agent.ResetPath();
                }
                else if (!_hasRoamTarget || !_agent.HasPath())
                {
                    if (PickRoamTarget(out _roamTarget))
                    {
                        _hasRoamTarget = true;
                        _agent.SetDestination(_roamTarget);
                    }
                    else
                        _roamWait = 2f;
                }
            }

            FaceMovement();
            CheckStuck();
        }

        private void FaceMovement()
        {
            Transform follow = _body != null ? _body.followTarget : null;
            if (follow == null || _agent.Agent == null)
                return;
            Vector3 dir = _agent.Agent.velocity;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.04f)
                return;
            follow.rotation = Quaternion.Slerp(follow.rotation, Quaternion.LookRotation(dir.normalized, Vector3.up), 1f - Mathf.Exp(-5f * Time.deltaTime));
        }

        private void CheckStuck()
        {
            _stuckCheck += Time.deltaTime;
            if (_stuckCheck < 1f)
                return;
            _stuckCheck = 0f;
            float moved = FlatDistance(Position, _stuckPos);
            _stuckPos = Position;
            if (!_hasRoamTarget || moved > 0.25f)
            {
                _stuckSeconds = 0f;
                return;
            }
            if ((_stuckSeconds += 1f) >= 4f)
            {
                _stuckSeconds = 0f;
                _hasRoamTarget = false; // pick somewhere else
            }
        }

        private bool PickRoamTarget(out Vector3 result)
        {
            result = Vector3.zero;
            List<LevelPoint> points = LevelGenerator.Instance != null ? LevelGenerator.Instance.LevelPathPoints : null;
            if (points != null && points.Count > 0)
            {
                for (int i = 0; i < 12; i++)
                {
                    LevelPoint p = points[Random.Range(0, points.Count)];
                    if (p == null || p.Truck)
                        continue;
                    float d = Vector3.Distance(p.transform.position, Position);
                    if (d < 6f || d > 40f)
                        continue;
                    if (NavMesh.SamplePosition(p.transform.position, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                    {
                        result = hit.position;
                        return true;
                    }
                }
            }

            Vector2 c = Random.insideUnitCircle.normalized * Random.Range(5f, 12f);
            if (NavMesh.SamplePosition(Position + new Vector3(c.x, 0f, c.y), out NavMeshHit fallback, 6f, NavMesh.AllAreas))
            {
                result = fallback.position;
                return true;
            }
            return false;
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            a.y = 0f;
            b.y = 0f;
            return Vector3.Distance(a, b);
        }

        // ------------------------------------------------------------------
        // Visuals (every client)
        // ------------------------------------------------------------------
        private void UpdateVisuals()
        {
            if (_pivot == null)
                return;
            float dt = Mathf.Max(0.0001f, Time.deltaTime);

            // Walking speed from how far the synced body moved.
            Vector3 pos = Position;
            Vector3 delta = pos - _lastPos;
            _lastPos = pos;
            delta.y = 0f;
            float speed = delta.magnitude / dt;
            if (speed > 20f) speed = 0f; // teleport
            _speedSmoothed = Mathf.Lerp(_speedSmoothed, speed, 1f - Mathf.Exp(-8f * dt));

            float walk = Mathf.Clamp01(_speedSmoothed / 1.2f);
            _walkPhase += dt * (4f + _speedSmoothed * 3.2f);

            // Jiggle spring (kicked on every hit).
            _jiggleVel += (-140f * _jiggle - 9f * _jiggleVel) * dt;
            _jiggle += _jiggleVel * dt;

            float xz = InflateXZ, y = InflateY;
            Vector3 shake = Vector3.zero;
            if (_swellStart > 0f && !_popped)
            {
                float t = Mathf.Clamp01((Time.time - _swellStart) / Mathf.Max(0.05f, CondomPlugin.BurstDelay.Value));
                float extra = 1f + 0.5f * t * t;
                xz *= extra;
                y *= 1f + 0.3f * t * t;
                shake = Random.insideUnitSphere * 0.05f * t * CondomPlugin.ModelScale.Value;
            }

            float breathe = 1f + 0.015f * Mathf.Sin(Time.time * 2.1f);
            float hop = Mathf.Abs(Mathf.Sin(_walkPhase)) * walk;
            float squash = 1f - 0.06f * walk * Mathf.Cos(_walkPhase * 2f);

            _pivot.localScale = new Vector3(
                xz * (1f + 0.14f * _jiggle) / Mathf.Sqrt(squash),
                y * breathe * squash * (1f - 0.1f * _jiggle),
                xz * (1f + 0.14f * _jiggle) / Mathf.Sqrt(squash));
            _pivot.localRotation = Quaternion.Euler(4f * walk, 0f, 9f * walk * Mathf.Sin(_walkPhase));
            _pivot.localPosition = _boxFloor + Vector3.up * (hop * 0.08f * CondomPlugin.ModelScale.Value) + shake;

            if (_material != null && _material.HasProperty("_Color"))
            {
                if (_flash > 0f)
                    _flash = Mathf.Max(0f, _flash - dt);
                // Gets a touch paler as it stretches, flashes white-pink when hit.
                float stretch = Mathf.Clamp01(_hits / (float)Mathf.Max(1, CondomPlugin.HitsToBurst.Value));
                Color c = Color.Lerp(Color.white, new Color(1f, 0.93f, 0.97f), stretch);
                c = Color.Lerp(c, new Color(1f, 0.7f, 0.82f), _flash / 0.25f);
                _material.color = c;
                if (_swellStart > 0f && _material.HasProperty("_EmissionColor"))
                {
                    float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 30f);
                    _material.SetColor("_EmissionColor", Color.Lerp(new Color(0.22f, 0.16f, 0.2f), new Color(0.6f, 0.25f, 0.4f), pulse));
                }
                else if (_material.HasProperty("_EmissionColor"))
                    _material.SetColor("_EmissionColor", new Color(0.22f, 0.16f, 0.2f));
            }
        }
    }
}
