using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;
using UnityEngine.AI;

namespace Clapper
{
    /// <summary>
    /// The Clapper itself.
    ///
    /// Host-authoritative loop:
    ///   Hunting  -> runs at the nearest living player
    ///   Carrying -> snatches them and runs a long path with them
    ///   Playing  -> stops and loops the "in the corner" sound while shaking the victim
    ///   Seen     -> another player looks at it, it vanishes and releases the victim
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public class ClapperMonster : MonoBehaviour, IPunObservable
    {
        // Set on the prefab by ClapperPrefab, copied to every clone.
        public Transform model;
        public Transform head;
        public Transform armL;
        public Transform armR;

        // Set immediately after a local (singleplayer) Instantiate.
        public bool spawnedLocally;

        private enum Phase : byte
        {
            Hunting = 0,
            Carrying = 1,
            Playing = 2,
            Dead = 3
        }

        private PhotonView _view;
        private AudioSource _audio;
        private NavMeshPath _path;
        private Vector3[] _corners;
        private int _cornerIndex;

        private Phase _phase = Phase.Hunting;
        private float _repathTimer;
        private float _losTimer;
        private float _shakeTimer;
        private float _lastLevel;
        private float _carryBlend;
        private float _carryRamp;
        private float _travel;
        private float _playingTime;
        private Vector3 _moveDirection = Vector3.forward;
        private Vector3 _grabOrigin;
        private Vector3 _fleeTarget;
        private Vector3 _lastKnownPosition;
        private Vector3 _lastSoundPosition;

        private PlayerAvatar _grabbed;
        private PlayerAvatar _localAvatar;
        private PlayerController _localController;
        private int _grabbedViewId;

        private bool _isTemplate;
        private bool _authority;
        private bool _carryingLocal;
        private bool _originalKinematic;
        private bool _originalColliderEnabled;
        private RigidbodyInterpolation _originalInterpolation;

        private bool _receivedState;
        private Vector3 _netPosition;
        private Quaternion _netRotation;
        private byte _netPhase;
        private int _netGrabbedViewId;

        private bool _soundWanted;
        private bool _soundStarted;
        private bool _seenReported;
        private bool _notifiedDirector;

        private void Start()
        {
            _view = GetComponent<PhotonView>();
            _audio = GetComponent<AudioSource>();
            _path = new NavMeshPath();
            _localAvatar = PlayerAvatar.instance;
            _lastKnownPosition = transform.position;

            bool hasNetworkView = _view != null && _view.ViewID != 0;

            // The un-instantiated template has no view id; keep it dormant far below the map.
            _isTemplate = !spawnedLocally && !hasNetworkView;
            _authority = spawnedLocally || (hasNetworkView && _view.IsMine);

            if (_isTemplate)
            {
                transform.position = new Vector3(0f, -5000f, 0f);
                return;
            }

            _netPosition = transform.position;
            _netRotation = transform.rotation;
            _netPhase = (byte)_phase;
            _netGrabbedViewId = 0;

            if (_authority)
                ClapperPlugin.Log.LogInfo($"Clapper active (host={_authority}, multiplayer={SemiFunc.IsMultiplayer()}).");
        }

        private void Update()
        {
            if (_isTemplate)
                return;

            if (_localAvatar == null)
                _localAvatar = PlayerAvatar.instance;

            _lastKnownPosition = transform.position;

            if (_authority)
                UpdateAuthority(Time.deltaTime);
            else
                UpdateRemote(Time.deltaTime);

            UpdateLocalGrabState();
            UpdateSound();
            TickVision();
            Animate();

            _lastSoundPosition = transform.position;
        }

        private void UpdateAuthority(float deltaTime)
        {
            if (_phase == Phase.Carrying || _phase == Phase.Playing)
            {
                PlayerAvatar grabbed = ResolveGrabbed();
                if (grabbed == null || (grabbed.playerHealth != null && grabbed.playerHealth.health <= 0))
                {
                    Despawn();
                    return;
                }
            }

            switch (_phase)
            {
                case Phase.Hunting:
                    UpdateHunting(deltaTime);
                    break;
                case Phase.Carrying:
                    UpdateCarrying(deltaTime);
                    break;
                case Phase.Playing:
                    UpdatePlaying(deltaTime);
                    break;
            }
        }

        private void UpdateRemote(float deltaTime)
        {
            if (!_receivedState)
                return;

            // Smoothly follow the host's transform. Snap on huge jumps (teleports / spawn).
            if ((transform.position - _netPosition).sqrMagnitude > 144f)
                transform.position = _netPosition;
            else
            {
                float lerp = 1f - Mathf.Exp(-18f * deltaTime);
                transform.position = Vector3.Lerp(transform.position, _netPosition, lerp);
            }

            transform.rotation = Quaternion.Slerp(transform.rotation, _netRotation, 1f - Mathf.Exp(-18f * deltaTime));

            _phase = (Phase)_netPhase;
            _grabbedViewId = _netGrabbedViewId;

            if (_phase == Phase.Playing)
                _soundWanted = true;

            if (_grabbed == null && _grabbedViewId != 0)
                _grabbed = ResolvePlayer(_grabbedViewId);
        }

        // ------------------------------------------------------------------
        // Hunting
        // ------------------------------------------------------------------
        private void UpdateHunting(float deltaTime)
        {
            PlayerAvatar target = FindNearestTarget();
            if (target == null)
                return;

            Vector3 targetPosition = target.transform.position;
            float distance = Vector3.Distance(transform.position, targetPosition);

            if (distance <= ClapperPlugin.GrabRange.Value)
            {
                StartGrab(target);
                return;
            }

            _repathTimer -= deltaTime;
            if (_repathTimer <= 0f || _corners == null || _cornerIndex >= (_corners.Length))
            {
                _repathTimer = 0.25f;
                RecalculatePath(targetPosition);
            }

            bool followed = FollowPath(ClapperPlugin.HuntSpeed.Value, deltaTime);
            if (!followed)
                MoveDirect(targetPosition, ClapperPlugin.HuntSpeed.Value, deltaTime);

            RotateTowardsMovement(deltaTime);
        }

        private PlayerAvatar FindNearestTarget()
        {
            List<PlayerAvatar> players = SemiFunc.PlayerGetAll();
            if (players == null)
                return null;

            PlayerAvatar best = null;
            float bestDistance = 300f;

            foreach (PlayerAvatar player in players)
            {
                if (player == null)
                    continue;

                if (player.playerHealth != null && player.playerHealth.health <= 0)
                    continue;

                if (player.isDisabled)
                    continue;

                float distance = Vector3.Distance(transform.position, player.transform.position);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = player;
                }
            }

            return best;
        }

        // ------------------------------------------------------------------
        // Grabbing / carrying
        // ------------------------------------------------------------------
        private void StartGrab(PlayerAvatar target)
        {
            _phase = Phase.Carrying;
            _grabbed = target;
            _grabbedViewId = target.photonView != null ? target.photonView.ViewID : 0;
            _grabOrigin = target.transform.position;
            _travel = 0f;
            _corners = null;
            _cornerIndex = 0;
            _repathTimer = 0f;
            _seenReported = false;

            Vector3 look = target.transform.position - transform.position;
            look.y = 0f;
            if (look.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);

            _carryBlend = 0f;
            _carryRamp = 0f;

            _fleeTarget = ChooseFleeTarget(transform.position);
            RecalculatePath(_fleeTarget);

            RPCGrab(_grabbedViewId, _grabOrigin);
            if (IsNetworked)
                _view.RPC(nameof(RPCGrab), RpcTarget.Others, _grabbedViewId, _grabOrigin);

            ClapperPlugin.Log.LogInfo($"The Clapper grabbed {target.playerName}.");
        }

        [PunRPC]
        public void RPCGrab(int playerViewId, Vector3 origin)
        {
            _grabbedViewId = playerViewId;
            _grabOrigin = origin;
            _phase = Phase.Carrying;
            _seenReported = false;

            PlayerAvatar resolved = ResolvePlayer(playerViewId);
            if (resolved != null)
                _grabbed = resolved;
            else if (!SemiFunc.IsMultiplayer())
                _grabbed = PlayerAvatar.instance;
        }

        private void UpdateCarrying(float deltaTime)
        {
            float fleeDistance = ClapperPlugin.FleeDistance.Value;

            if (ReachedCarryDistance(fleeDistance))
            {
                EnterPlaying();
                return;
            }

            _repathTimer -= deltaTime;

            bool arrived = _fleeTarget == Vector3.zero || Vector3.Distance(transform.position, _fleeTarget) < 2.5f;
            if (arrived || _repathTimer <= 0f || _corners == null || _cornerIndex >= (_corners != null ? _corners.Length : 0))
            {
                if (arrived)
                    _fleeTarget = ChooseFleeTarget(transform.position);

                _repathTimer = 0.6f;
                RecalculatePath(_fleeTarget);
            }

            _carryRamp = Mathf.Min(1f, _carryRamp + deltaTime / 1.5f);
            float speed = ClapperPlugin.CarrySpeed.Value * Mathf.SmoothStep(0f, 1f, _carryRamp);
            bool followed = FollowPath(speed, deltaTime);
            if (!followed)
                MoveDirect(_fleeTarget, speed, deltaTime);

            RotateTowardsMovement(deltaTime);

            if (ReachedCarryDistance(fleeDistance))
                EnterPlaying();
        }

        // 100 m (configurable) in a straight line from where the victim was picked up.
        // Path-length fallback stops it wandering forever on tiny/looping maps.
        private bool ReachedCarryDistance(float distance)
        {
            Vector3 flat = transform.position - _grabOrigin;
            flat.y = 0f;
            return flat.magnitude >= distance || _travel >= distance * 3f;
        }

        private Vector3 ChooseFleeTarget(Vector3 from)
        {
            LevelGenerator level = LevelGenerator.Instance;
            List<LevelPoint> points = level != null ? level.LevelPathPoints : null;

            if (points == null || points.Count == 0)
            {
                Vector3 direction = transform.forward;
                direction.y = 0f;
                if (direction.sqrMagnitude < 0.01f)
                    direction = Random.insideUnitSphere;
                direction.y = 0f;
                if (direction.sqrMagnitude < 0.01f)
                    direction = Vector3.forward;
                return from + direction.normalized * 60f;
            }

            var candidates = new List<Vector3>();
            var distances = new List<float>();

            foreach (LevelPoint point in points)
            {
                if (point == null || point.Truck)
                    continue;

                Vector3 pointPosition = point.transform.position;
                float distance = Vector3.Distance(from, pointPosition);
                if (distance < 18f)
                    continue;

                if (!NavMesh.SamplePosition(pointPosition, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                    continue;

                candidates.Add(hit.position);
                distances.Add(distance);
            }

            if (candidates.Count == 0)
                return from;

            // Pick one of the furthest corners so it really hauls the victim around.
            int take = Mathf.Min(6, candidates.Count);
            for (int i = 0; i < take; i++)
            {
                int best = i;
                for (int j = i + 1; j < candidates.Count; j++)
                {
                    if (distances[j] > distances[best])
                        best = j;
                }

                if (best != i)
                {
                    (candidates[i], candidates[best]) = (candidates[best], candidates[i]);
                    (distances[i], distances[best]) = (distances[best], distances[i]);
                }
            }

            return candidates[Random.Range(0, take)];
        }

        private void EnterPlaying()
        {
            if (_phase == Phase.Playing)
                return;

            _phase = Phase.Playing;
            _playingTime = 0f;
            _corners = null;
            _soundWanted = true;
            _soundStarted = false;

            PlaySoundIfPossible();

            if (IsNetworked)
                _view.RPC(nameof(RPCStartSound), RpcTarget.Others);

            ClapperPlugin.Log.LogInfo("The Clapper stopped in a corner and started the sound.");
        }

        [PunRPC]
        public void RPCStartSound()
        {
            _soundWanted = true;
            _soundStarted = false;
            PlaySoundIfPossible();
        }

        private void UpdatePlaying(float deltaTime)
        {
            _playingTime += deltaTime;

            // Solo / last-player safety: nobody can ever spot it, so let the victim go after a while.
            float releaseAfter = ClapperPlugin.SoloReleaseSeconds.Value;
            if (releaseAfter > 0f && _playingTime >= releaseAfter)
            {
                bool rescuerExists = false;

                foreach (PlayerAvatar player in SemiFunc.PlayerGetAll())
                {
                    if (player == null || player == _grabbed)
                        continue;

                    if (player.playerHealth == null || player.playerHealth.health > 0)
                    {
                        rescuerExists = true;
                        break;
                    }
                }

                if (!rescuerExists)
                {
                    ClapperPlugin.Log.LogInfo("No rescuer exists; releasing the victim.");
                    Despawn();
                }
            }
        }

        // ------------------------------------------------------------------
        // Line of sight
        // ------------------------------------------------------------------
        private void TickVision()
        {
            if (_phase != Phase.Carrying && _phase != Phase.Playing)
                return;

            if (_seenReported)
                return;

            _losTimer -= Time.deltaTime;
            if (_losTimer > 0f)
                return;

            _losTimer = 0.1f;

            if (_localAvatar == null)
                _localAvatar = PlayerAvatar.instance;
            if (_localAvatar == null)
                return;

            if (_localAvatar.playerHealth != null && _localAvatar.playerHealth.health <= 0)
                return;

            if (IsLocalGrabbed())
                return;

            if (!ClapperVision.IsMonsterVisible(transform, ClapperPlugin.VisionRange.Value))
                return;

            _seenReported = true;
            ClapperPlugin.Log.LogInfo("A player spotted The Clapper.");

            if (_authority)
                Despawn();
            else if (IsNetworked && _view != null)
                _view.RPC(nameof(RPCPlayerSawIt), RpcTarget.MasterClient);
        }

        [PunRPC]
        public void RPCPlayerSawIt()
        {
            if (_authority)
                Despawn();
        }

        // ------------------------------------------------------------------
        // Local victim control
        // ------------------------------------------------------------------
        private bool IsLocalGrabbed()
        {
            if (_localAvatar == null)
                return false;

            if (_grabbedViewId != 0 && _localAvatar.photonView != null)
                return _localAvatar.photonView.ViewID == _grabbedViewId;

            return _grabbed != null && ReferenceEquals(_grabbed, _localAvatar);
        }

        private void UpdateLocalGrabState()
        {
            if (_phase == Phase.Dead || _phase == Phase.Hunting)
            {
                if (_carryingLocal)
                    ReleaseLocalPlayer();
                return;
            }

            bool shouldCarry = IsLocalGrabbed();

            if (shouldCarry && !_carryingLocal)
                BeginLocalCarry();
            else if (!shouldCarry && _carryingLocal)
                ReleaseLocalPlayer();
        }

        private void BeginLocalCarry()
        {
            _carryingLocal = true;
            _localController = PlayerController.instance;

            if (_localAvatar == null)
                _localAvatar = PlayerAvatar.instance;

            if (_localController == null || _localController.rb == null)
                return;

            Rigidbody body = _localController.rb;
            _originalKinematic = body.isKinematic;
            _originalInterpolation = body.interpolation;
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.None;

            if (_localController.col != null)
            {
                _originalColliderEnabled = _localController.col.enabled;
                _localController.col.enabled = false;
            }

            _localController.InputDisable(0.25f);
        }

        private void ReleaseLocalPlayer()
        {
            if (!_carryingLocal)
                return;

            _carryingLocal = false;

            if (_localController == null)
                _localController = PlayerController.instance;

            if (_localAvatar == null)
                _localAvatar = PlayerAvatar.instance;

            Vector3 dropPosition = transform.position + transform.forward * 1.1f + Vector3.up * 0.6f;

            if (NavMesh.SamplePosition(dropPosition, out NavMeshHit hit, 9f, NavMesh.AllAreas))
            {
                dropPosition = hit.position + Vector3.up * 0.25f;
            }
            else
            {
                Vector3 fallback = _grabOrigin.sqrMagnitude > 0.01f ? _grabOrigin : _lastKnownPosition;
                dropPosition = fallback + Vector3.up * 0.5f;
            }

            if (_localAvatar != null)
            {
                _localAvatar.playerTransform.position = dropPosition;

                if (_localAvatar.localCamera != null)
                    _localAvatar.localCamera.Teleported();
            }

            if (_localController != null && _localController.rb != null)
            {
                Rigidbody body = _localController.rb;
                body.isKinematic = _originalKinematic;
                body.interpolation = _originalInterpolation;
                body.velocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;

                if (_localController.col != null)
                    _localController.col.enabled = _originalColliderEnabled;

                _localController.InputDisable(0.4f);
            }

            if (GameDirector.instance != null)
                SemiFunc.CameraShake(0.45f, 0.45f);
        }

        private void LateUpdate()
        {
            if (_isTemplate || !_carryingLocal)
                return;

            if (_localController == null)
                return;

            if (_localAvatar == null)
                _localAvatar = PlayerAvatar.instance;

            if (_localAvatar == null)
                return;

            // Drain any movement input every frame.
            _localController.InputDisable(0.2f);

            float shake = ClapperPlugin.ShakeStrength.Value;
            Vector3 hold = transform.position + transform.up * 1.55f + transform.forward * 0.95f;

            if (_phase == Phase.Playing && ClapperPlugin.Envelope != null && _audio != null && _audio.isPlaying)
            {
                // Held still in the air; only vertical motion, driven by the audio spikes.
                float level = ClapperPlugin.EnvelopeAt(_audio.time);
                hold += Vector3.up * (level - 0.2f) * 0.9f * shake;

                if (level - _lastLevel > 0.22f && Time.time - _shakeTimer > 0.05f)
                {
                    _shakeTimer = Time.time;
                    SemiFunc.CameraShake(0.9f * shake * level, 0.15f);
                }
                _lastLevel = level;
            }
            else
            {
                // Gentle sway while being carried (the hard shaking is for the audio phase).
                hold += Vector3.up * Mathf.Sin(Time.time * 3f) * 0.06f;
            }

            _carryBlend = Mathf.Min(1f, _carryBlend + Time.deltaTime / 0.8f);
            hold = Vector3.Lerp(_localAvatar.playerTransform.position, hold, Mathf.SmoothStep(0f, 1f, _carryBlend));
            _localAvatar.playerTransform.position = hold;
        }

        private PlayerAvatar ResolveGrabbed()
        {
            if (_grabbed != null)
                return _grabbed;

            if (_grabbedViewId != 0)
                _grabbed = ResolvePlayer(_grabbedViewId);

            if (_grabbed == null && !SemiFunc.IsMultiplayer())
                _grabbed = PlayerAvatar.instance;

            return _grabbed;
        }

        private static PlayerAvatar ResolvePlayer(int viewId)
        {
            if (viewId == 0)
                return null;

            PhotonView view = PhotonView.Find(viewId);
            return view != null ? view.GetComponent<PlayerAvatar>() : null;
        }

        // ------------------------------------------------------------------
        // Pathing
        // ------------------------------------------------------------------
        private void RecalculatePath(Vector3 destination)
        {
            if (_path == null)
                _path = new NavMeshPath();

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

        private bool FollowPath(float speed, float deltaTime)
        {
            if (_corners == null || _corners.Length == 0 || _cornerIndex >= _corners.Length)
                return false;

            Vector3 target = _corners[_cornerIndex];
            Vector3 before = transform.position;
            Vector3 after = Vector3.MoveTowards(before, target, speed * deltaTime);
            Vector3 delta = after - before;
            delta.y = 0f;

            if (delta.sqrMagnitude < 0.000001f)
            {
                _cornerIndex++;
                return true;
            }

            transform.position = after;
            _moveDirection = delta.normalized;
            _travel += delta.magnitude;

            if (Vector3.Distance(after, target) < 0.2f)
                _cornerIndex++;

            return true;
        }

        private void MoveDirect(Vector3 target, float speed, float deltaTime)
        {
            Vector3 before = transform.position;
            Vector3 flat = target - before;
            flat.y = 0f;

            if (flat.sqrMagnitude < 0.0001f)
                return;

            Vector3 direction = flat.normalized;
            Vector3 after = before + direction * (speed * deltaTime);
            after.y = before.y;

            transform.position = after;
            _moveDirection = direction;
            _travel += Mathf.Min(flat.magnitude, speed * deltaTime);
        }

        private void RotateTowardsMovement(float deltaTime)
        {
            Vector3 flat = _moveDirection;
            flat.y = 0f;

            if (flat.sqrMagnitude < 0.001f)
                return;

            Quaternion look = Quaternion.LookRotation(flat.normalized, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, look, 4f * deltaTime);
        }

        // ------------------------------------------------------------------
        // Audio / animation / cleanup
        // ------------------------------------------------------------------
        private void UpdateSound()
        {
            if (!_soundWanted || _soundStarted)
                return;

            PlaySoundIfPossible();
        }

        private void PlaySoundIfPossible()
        {
            if (_soundStarted)
                return;

            if (_audio == null)
                _audio = GetComponent<AudioSource>();
            if (_audio == null || ClapperPlugin.CornerClip == null)
                return;

            _audio.clip = ClapperPlugin.CornerClip;
            _audio.loop = true;
            _audio.volume = ClapperPlugin.SoundVolume.Value;
            _audio.Play();
            _soundStarted = true;
        }

        private void Animate()
        {
            if (model == null)
                return;

            float time = Time.time;

            if (_phase == Phase.Hunting)
            {
                if (armL != null)
                    armL.localRotation = Quaternion.Euler(Mathf.Sin(time * 4f) * 38f, 0f, 0f);
                if (armR != null)
                    armR.localRotation = Quaternion.Euler(-Mathf.Sin(time * 4f) * 38f, 0f, 0f);

                model.localPosition = new Vector3(0f, Mathf.Abs(Mathf.Sin(time * 3f)) * 0.05f, 0f);
            }
            else if (_phase == Phase.Carrying || _phase == Phase.Playing)
            {
                Quaternion reachLeft = Quaternion.Euler(-82f, 0f, 12f);
                Quaternion reachRight = Quaternion.Euler(-82f, 0f, -12f);

                if (armL != null)
                    armL.localRotation = Quaternion.Slerp(armL.localRotation, reachLeft, 10f * Time.deltaTime);
                if (armR != null)
                    armR.localRotation = Quaternion.Slerp(armR.localRotation, reachRight, 10f * Time.deltaTime);

                model.localPosition = Vector3.zero;
            }
        }

        private bool IsNetworked
        {
            get { return SemiFunc.IsMultiplayer() && _view != null && _view.ViewID != 0; }
        }

        public void MarkLocalSpawn()
        {
            spawnedLocally = true;
        }

        public void OnPhotonSerializeView(PhotonStream stream, PhotonMessageInfo info)
        {
            if (_isTemplate)
                return;

            if (stream.IsWriting)
            {
                stream.SendNext((byte)_phase);
                stream.SendNext(transform.position);
                stream.SendNext(transform.rotation);
                stream.SendNext(_grabbedViewId);
                stream.SendNext(_soundWanted);
            }
            else
            {
                _netPhase = (byte)stream.ReceiveNext();
                _netPosition = (Vector3)stream.ReceiveNext();
                _netRotation = (Quaternion)stream.ReceiveNext();
                _netGrabbedViewId = (int)stream.ReceiveNext();
                bool sound = (bool)stream.ReceiveNext();

                if (sound)
                    _soundWanted = true;

                _receivedState = true;
            }
        }

        private void Despawn()
        {
            if (!_authority)
                return;

            _phase = Phase.Dead;
            _soundWanted = false;
            _soundStarted = false;

            if (_audio != null)
                _audio.Stop();

            if (IsNetworked)
                _view.RPC(nameof(RPCDespawned), RpcTarget.Others);

            ReleaseLocalPlayer();
            NotifyDirectorOnce();

            if (IsNetworked && _view != null)
                PhotonNetwork.Destroy(gameObject);
            else
                Destroy(gameObject);
        }

        [PunRPC]
        public void RPCDespawned()
        {
            _soundWanted = false;
            _soundStarted = false;

            if (_audio != null)
                _audio.Stop();

            ReleaseLocalPlayer();
            _phase = Phase.Dead;
        }

        private void NotifyDirectorOnce()
        {
            if (_notifiedDirector)
                return;

            _notifiedDirector = true;

            if (_authority)
                ClapperDirector.NotifyDestroyed(gameObject);
        }

        private void OnDestroy()
        {
            if (_audio != null)
                _audio.Stop();

            ReleaseLocalPlayer();
            NotifyDirectorOnce();
        }
    }
}
