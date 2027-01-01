using System;
using System.Collections.Generic;
using Photon.Pun;
using RepoModKit;
using UnityEngine;
using Random = UnityEngine.Random;

namespace ToiletFrogMod
{
    /// <summary>
    /// Host side of spawning: roll, pick a spot, tell everyone (so they have the prefab registered), then spawn
    /// it as a room object about a second later. The natural roll gives at most one per level.
    /// </summary>
    internal static class ToiletSpawner
    {
        internal const byte EvtSpawn = 143;   // listed in Kit/NetEvents.cs

        private const float SpawnDelay = 1f;
        private const float MinTruckDistance = 15f;

        private static int _spawnedLevel = int.MinValue;   // LevelGenerator instance that already has one
        private static bool _wanted, _pending, _warnedWait;
        private static float _wantedSince, _spawnAt, _yaw;
        private static Vector3 _pos;

        internal static void Reset()
        {
            if (_pending) Kit.Info("pending spawn dropped (level changed)");
            _wanted = _pending = _warnedWait = false;
        }

        private static int LevelKey => LevelGenerator.Instance != null ? LevelGenerator.Instance.GetInstanceID() : int.MinValue;

        internal static void HostRoll(float chance, bool force)
        {
            if (!LevelState.Roll(chance, force, "toilet frog")) return;
            if (_pending || _spawnedLevel == LevelKey) { Kit.Info("this level already has one, not adding another"); return; }
            _wanted = true;
            _wantedSince = Time.time;
        }

        internal static void HostTick()
        {
            if (_wanted && !_pending)
            {
                if (ToiletTemplate.Ready)
                {
                    _wanted = false;
                    if (TryPickLevelSpot(out Vector3 spot)) Announce(spot);
                    else Kit.Warn("no usable spot in this level, no toilet frog this time");
                }
                else if (!_warnedWait && Time.time > _wantedSince + 10f)
                {
                    _warnedWait = true;
                    Kit.Warn("rolled YES but the template is still not built, waiting");
                }
            }

            if (_pending && Time.time >= _spawnAt)
            {
                _pending = false;
                Spawn();
            }
        }

        /// <summary>F9 (host): spawn one right in front of you, even if the level already has one.</summary>
        internal static void ForceStart()
        {
            if (!LevelState.IsHost || !ToiletTemplate.Ready) return;
            if (_pending) { Kit.Info("a spawn is already on its way"); return; }
            if (!TryPickSpotNearPlayer(out Vector3 spot) && !TryPickLevelSpot(out spot)) { Kit.Warn("no usable spot"); return; }
            _wanted = false;
            Announce(spot);
        }

        /// <summary>Runs on every client (host included) just before the host spawns.</summary>
        internal static void OnSpawnAnnounced(object[] d)
        {
            var pos = new Vector3(NetEvents.F(d, 0), NetEvents.F(d, 1), NetEvents.F(d, 2));
            ToiletTemplate.MatchHostSource(NetEvents.S(d, 4), NetEvents.S(d, 5));
            ToiletTemplate.EnsureRegistered();
            Kit.Info($"spawn announced at {pos} (template ready {ToiletTemplate.Ready})");
        }

        private static void Announce(Vector3 spot)
        {
            _pos = spot;
            _yaw = Random.Range(0f, 360f);
            _pending = true;
            _spawnAt = Time.time + SpawnDelay;
            NetEvents.Broadcast(EvtSpawn, spot.x, spot.y, spot.z, _yaw, ToiletTemplate.SourceName, ToiletTemplate.SourcePath);
        }

        private static void Spawn()
        {
            if (!ToiletTemplate.Ready) { Kit.Warn("template gone, spawn skipped"); return; }
            ToiletTemplate.EnsureRegistered();
            Quaternion rot = Quaternion.Euler(0f, _yaw, 0f);
            try
            {
                GameObject go;
                if (!SemiFunc.IsMultiplayer())
                    go = UnityEngine.Object.Instantiate(ToiletTemplate.Prefab, _pos, rot);
                else if (PhotonNetwork.InRoom)
                    go = PhotonNetwork.InstantiateRoomObject(ToiletTemplate.ResourcePath, _pos, rot, 0, null);
                else { Kit.Warn("multiplayer but not in a room, spawn skipped"); return; }

                if (go == null) { Kit.Error("spawn returned nothing"); return; }
                _spawnedLevel = LevelKey;
                LevelPoint truck = LevelGenerator.Instance != null ? LevelGenerator.Instance.LevelPathTruck : null;
                string dist = truck != null ? $", {PlayerUtil.FlatDist(_pos, truck.transform.position):0} m from the truck" : "";
                Kit.Info($"spawned at {_pos}{dist}");
            }
            catch (Exception e) { Kit.Error("spawn failed: " + e); }
        }

        // ------------------------------------------------------------------------------------------------
        // spots
        // ------------------------------------------------------------------------------------------------
        private static bool TryPickLevelSpot(out Vector3 spot)
        {
            spot = Vector3.zero;
            LevelGenerator lg = LevelGenerator.Instance;
            if (lg == null || lg.LevelPathPoints == null) return false;
            LevelPoint truck = lg.LevelPathTruck;

            var floors = new List<Vector3>();
            foreach (LevelPoint lp in lg.LevelPathPoints)
            {
                if (lp == null || lp == truck || lp.Truck) continue;
                Vector3 p = lp.transform.position;
                if (!Ground.Ray(p + Vector3.up * 3f, 4f, out RaycastHit hit)) continue;
                if (Mathf.Abs(hit.point.y - p.y) > 1.5f) continue;   // landed on a ceiling / furniture top
                floors.Add(hit.point);
            }
            if (floors.Count == 0) return false;

            for (int i = floors.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                Vector3 t = floors[i]; floors[i] = floors[j]; floors[j] = t;
            }

            bool haveCramped = false;
            Vector3 cramped = Vector3.zero, farthest = floors[0];
            float farthestDist = -1f;
            foreach (Vector3 f in floors)
            {
                float d = truck != null ? PlayerUtil.FlatDist(f, truck.transform.position) : float.MaxValue;
                if (d > farthestDist) { farthestDist = d; farthest = f; }
                if (d < MinTruckDistance) continue;
                if (HasRoom(f)) { spot = f + Vector3.up * 0.05f; return true; }
                if (!haveCramped) { haveCramped = true; cramped = f; }
            }

            if (!haveCramped) Kit.Info($"no level point {MinTruckDistance} m from the truck, using the farthest ({farthestDist:0} m)");
            spot = (haveCramped ? cramped : farthest) + Vector3.up * 0.05f;
            return true;
        }

        private static bool TryPickSpotNearPlayer(out Vector3 spot)
        {
            spot = Vector3.zero;
            PlayerAvatar av = SemiFunc.PlayerAvatarLocal();
            Camera cam = SemiFunc.MainCamera();
            if (av == null || cam == null) return false;

            Vector3 forward = cam.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            forward.Normalize();
            Vector3 feet = PlayerUtil.Pos(av);

            foreach (float angle in new[] { 0f, 90f, -90f, 180f })
            {
                Vector3 dir = Quaternion.Euler(0f, angle, 0f) * forward;
                if (Physics.Raycast(feet + Vector3.up * 0.6f, dir, 2.4f, SemiFunc.LayerMaskGetVisionObstruct(), QueryTriggerInteraction.Ignore)) continue;
                if (!Ground.Ray(feet + dir * 1.8f + Vector3.up * 1.2f, 3f, out RaycastHit hit)) continue;
                if (!HasRoom(hit.point)) continue;
                spot = hit.point + Vector3.up * 0.05f;
                return true;
            }
            return false;
        }

        /// <summary>Nothing solid (other than players) where the toilet would stand.</summary>
        private static bool HasRoom(Vector3 floor)
        {
            Collider[] hits = Physics.OverlapBox(floor + Vector3.up * 0.6f, new Vector3(0.45f, 0.5f, 0.45f),
                                                 Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            foreach (Collider c in hits)
            {
                if (c.GetComponentInParent<PlayerAvatar>() != null || c.GetComponentInParent<PlayerController>() != null) continue;
                return false;
            }
            return true;
        }
    }
}
