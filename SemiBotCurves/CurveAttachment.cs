using System.Collections.Generic;
using System.Text;
using RepoModKit;
using UnityEngine;
using UnityEngine.Rendering;

namespace SemiBotCurves
{
    /// <summary>
    /// The four attachments of one real avatar. Lives on its PlayerAvatarVisuals and is driven from the
    /// LateUpdate postfix. The mount sits under meshParent; each part also follows the torso piece it is
    /// stuck to (crouch, lean, walk bob), found through the game's cosmetic slots. Nothing vanilla is changed.
    /// </summary>
    internal sealed class CurveAttachment : MonoBehaviour
    {
        // ---- placement calibration: change these after an in-game look; physics is unaffected -------------
        private const float ReferenceHeight = 1.70f;               // avatar height the models are authored for
        private const float MinFit = 0.45f, MaxFit = 1.6f;
        private const float ChestHeightFraction = 0.70f, ButtHeightFraction = 0.43f;
        private const float ChestHalfSpacing = 0.125f, ButtHalfSpacing = 0.135f;
        private const float ChestSurfaceOffset = 0.005f, ButtSurfaceOffset = 0.005f;   // outward from the surface
        private const float ChestMeshScale = 1f, ButtMeshScale = 1f;
        private const float ChestExtraY = 0f, ButtExtraY = 0f;     // metres at fit 1, + is up
        private const float SettleDelay = 0.75f, SettleTimeout = 6f;

        // ---- extra physics inputs ------------------------------------------------------------------------
        private const float AngularLever = 0.12f;                   // metres from root to the mass that swings
        private const float MaxAngularKick = 0.5f;                  // m/s per frame
        private const float FootstepLightKick = 0.12f, FootstepMediumKick = 0.2f, FootstepHeavyKick = 0.35f;

        private static readonly SemiFunc.CosmeticType[] ChestSlots =
            { SemiFunc.CosmeticType.BodyTopMesh, SemiFunc.CosmeticType.BodyTop, SemiFunc.CosmeticType.BodyTopOverlay };
        private static readonly SemiFunc.CosmeticType[] ButtSlots =
            { SemiFunc.CosmeticType.BodyBottomMesh, SemiFunc.CosmeticType.BodyBottom, SemiFunc.CosmeticType.BodyBottomOverlay };

        private sealed class Part
        {
            internal int Index;
            internal bool Chest;
            internal Transform T;
            internal MeshRenderer Renderer;
            internal Mesh Mesh;
            internal CurveAssets.Template Source;
            internal Vector3[] Vertices, Normals, Calculated, Accum;
            internal Vector3 HomePosition;       // mount space, at 100% size and below
            internal Vector3 HomeSpread;         // signed baseline half spacing, mount space
            internal Quaternion HomeRotation;
            internal Transform Segment;          // vanilla torso piece to ride, or null
            internal Vector3 SegmentPosition;
            internal Vector3 SegmentSpread;      // HomeSpread in segment space
            internal Quaternion SegmentRotation;
            internal Vector3 Applied;            // mesh-space offset currently baked into the mesh
            internal readonly Spring3 Spring = new Spring3();
            internal readonly MotionTracker Motion = new MotionTracker();
        }

        private struct Segment
        {
            internal Transform Follow;
            internal bool HasBounds;
            internal Bounds Bounds;              // mount space
            internal string Label;
        }

        private static bool _loggedCalibration;
        private const int MaxBuildFailures = 3;

        private PlayerAvatarVisuals _visuals;
        private int _buildFailures;
        private Transform _mount;
        private Part[] _parts;
        private float _fit = 1f;
        private float _firstSeen = -1f;
        private int _lastFrame = -10;
        private bool _announced;

        internal static CurveAttachment For(PlayerAvatarVisuals visuals)
        {
            if (!visuals.TryGetComponent(out CurveAttachment a))
            {
                a = visuals.gameObject.AddComponent<CurveAttachment>();
                a._visuals = visuals;
            }
            return a;
        }

        internal void Tick()
        {
            if (_visuals == null) _visuals = GetComponent<PlayerAvatarVisuals>();
            PlayerAvatar avatar = _visuals != null ? _visuals.playerAvatar : null;
            GameObject meshParent = _visuals != null ? _visuals.meshParent : null;
            if (avatar == null || meshParent == null) return;

            bool local = avatar.isLocal;
            if (local && !_announced) { _announced = true; CurveSync.RequestSend(0.5f); }

            if (_parts != null && (_mount == null || _mount.parent != meshParent.transform)) Dispose();   // rebuilt by the game

            if (!CurveSync.TryGet(PlayerUtil.ActorOf(avatar), local, out CurveSettings settings)) { Hide(); return; }
            if (avatar.isDisabled || !meshParent.activeInHierarchy) { Hide(); return; }
            if (_parts == null && (_buildFailures >= MaxBuildFailures || !TryBuild(avatar, meshParent.transform))) return;

            bool gap = Time.frameCount - _lastFrame > 1;       // hidden, dead or just built: forget old motion
            _lastFrame = Time.frameCount;

            float dt = Time.deltaTime;
            ShadowCastingMode shadows = local && !_visuals.ShowSelfCheck() ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;

            // local player: the controller's velocity is steadier than the transform; observed motion otherwise
            bool useController = false;
            Vector3 controllerVelocity = Vector3.zero;
            if (local && !avatar.isTumbling && PlayerController.instance != null)
            {
                controllerVelocity = PlayerController.instance.Velocity;
                useController = controllerVelocity.sqrMagnitude > 0.04f;
            }
            Vector3 root = _visuals.transform.position;

            foreach (Part p in _parts)
            {
                float size = (p.Chest ? settings.ChestSize : settings.ButtSize) / 100f;
                if (gap || size <= 0f) { p.Spring.Reset(); p.Motion.Reset(); }
                if (size <= 0f) { p.Renderer.enabled = false; continue; }

                p.Renderer.enabled = true;
                p.Renderer.shadowCastingMode = shadows;
                float scale = _fit * size * (p.Chest ? ChestMeshScale : ButtMeshScale);
                p.T.localScale = new Vector3(scale, scale, scale);
                Place(p, size);

                float worldScale = Mathf.Abs(p.T.lossyScale.x);
                if (dt > 0f && worldScale > 1e-4f)
                {
                    float firmness = (p.Chest ? settings.ChestFirmness : settings.ButtFirmness) / 100f;
                    Simulate(p, CurveMath.Params(firmness, worldScale), worldScale, root, useController, controllerVelocity, dt);
                    Apply(p, p.Spring.Position / worldScale);
                }
            }
        }

        /// <summary>A vanilla footstep animation event: give the springs a small downward kick.</summary>
        internal void Footstep(int weight)
        {
            if (_parts == null || Time.frameCount - _lastFrame > 1) return;
            float kick = weight == 0 ? FootstepLightKick : weight == 1 ? FootstepMediumKick : FootstepHeavyKick;
            foreach (Part p in _parts)
                if (p.T != null && p.Renderer.enabled)
                    p.Spring.Impulse(p.T.InverseTransformDirection(Vector3.down) * kick);
        }

        private void Simulate(Part p, SpringParams tune, float worldScale, Vector3 root, bool useController,
            Vector3 controllerVelocity, float dt)
        {
            Quaternion rotation = p.T.rotation;
            if (p.Motion.Sample(p.T.position, root, useController, controllerVelocity, rotation, dt,
                    out Vector3 acceleration, out Vector3 angularStep))
                p.Spring.Reset();

            // the spring lives in the part's own axes (+Z outward), so the butt's 180 degree yaw is handled here
            Quaternion toPart = MathUtil.Conjugate(rotation);
            Vector3 forcing = -(toPart * acceleration) * tune.Coupling;
            Vector3 swing = -Vector3.Cross(toPart * angularStep, new Vector3(0f, 0f, AngularLever * worldScale));
            p.Spring.Impulse(Vector3.ClampMagnitude(swing * tune.Coupling, MaxAngularKick));
            p.Spring.Step(forcing, dt, tune.Stiffness, tune.Damping, tune.MaxOffset);
        }

        private static void Apply(Part p, Vector3 meshOffset)
        {
            CurveAssets.Template s = p.Source;
            meshOffset = CurveMath.ClampMeshOffset(meshOffset, s.Depth);
            if ((meshOffset - p.Applied).sqrMagnitude < 1e-10f) return;   // unchanged: no rebuild

            if (meshOffset.sqrMagnitude < 1e-10f)
            {
                meshOffset = Vector3.zero;
                p.Mesh.SetVertices(s.Rest);
                p.Mesh.SetNormals(s.RestNormals);
            }
            else
            {
                CurveMath.Deform(s.Rest, s.Weights, meshOffset, s.Depth, p.Vertices);
                CurveMath.SmoothNormals(p.Vertices, s.Triangles, s.Weld, p.Accum, p.Calculated);
                for (int i = 0; i < p.Normals.Length; i++)   // keep the file's smooth normals, add only the change
                    p.Normals[i] = (s.RestNormals[i] + (p.Calculated[i] - s.CalculatedRest[i]) * s.NormalSign).normalized;
                p.Mesh.SetVertices(p.Vertices);
                p.Mesh.SetNormals(p.Normals);
            }
            p.Mesh.RecalculateBounds();
            p.Applied = meshOffset;
        }

        /// <summary>size is the slider as a fraction; above 1 the pair spreads with the shells so they don't intersect.</summary>
        private void Place(Part p, float size)
        {
            if (p.Segment != null)
                p.T.SetPositionAndRotation(
                    p.Segment.TransformPoint(CurveMath.SizedPosition(p.SegmentPosition, p.SegmentSpread, size)),
                    p.Segment.rotation * p.SegmentRotation);
            else
            {
                p.T.localPosition = CurveMath.SizedPosition(p.HomePosition, p.HomeSpread, size);
                p.T.localRotation = p.HomeRotation;
            }
        }

        private void Hide()
        {
            if (_parts == null) return;
            foreach (Part p in _parts)
                if (p.Renderer != null) p.Renderer.enabled = false;
        }

        // ------------------------------------------------------------------ calibration and construction

        private bool TryBuild(PlayerAvatar avatar, Transform meshParent)
        {
            // measure a standing avatar, after the spawn pose and cosmetics have settled
            if (_firstSeen < 0f) _firstSeen = Time.time;
            float age = Time.time - _firstSeen;
            bool posing = avatar.isCrouching || avatar.isCrawling || avatar.isTumbling || avatar.isSliding
                          || avatar.isMoving          // lean/tilt springs would be baked into the placement
                          || _visuals.currentPose != PlayerAvatarVisuals.Pose.Stand;
            if (age < SettleDelay || (posing && age < SettleTimeout)) return false;

            try
            {
                Build(avatar, meshParent);
                return true;
            }
            catch
            {
                _buildFailures++;
                Dispose();          // never leave a half-built mount behind to be rebuilt on top of
                throw;              // the patch logs it
            }
        }

        private void Build(PlayerAvatar avatar, Transform meshParent)
        {
            var mountObject = new GameObject("SemiBotCurves Mount");
            _mount = mountObject.transform;
            _mount.SetParent(meshParent, false);
            _mount.localPosition = Vector3.zero;
            _mount.localScale = Vector3.one;
            _mount.rotation = Quaternion.Euler(0f, _visuals.transform.eulerAngles.y, 0f);   // +Z = avatar forward

            var names = new StringBuilder();
            int layer = meshParent.gameObject.layer;
            var bodyRenderers = new List<Renderer>();
            Renderer[] all = meshParent.GetComponentsInChildren<Renderer>(false);
            foreach (Renderer r in all)
                if (r.enabled && IsBodyRenderer(r)) bodyRenderers.Add(r);
            if (bodyRenderers.Count == 0)        // whole body built from cosmetic pieces: measure those instead
                foreach (Renderer r in all)
                    if (r.enabled && (r is MeshRenderer || r is SkinnedMeshRenderer)) bodyRenderers.Add(r);

            bool measured = Measure(bodyRenderers, out Bounds body, names);
            float worldScale = Mathf.Abs(meshParent.lossyScale.y);
            if (worldScale < 1e-4f) worldScale = 1f;
            float worldHeight = measured ? body.size.y * worldScale : 0f;
            if (worldHeight < 0.4f || worldHeight > 3.5f)
            {
                Kit.Warn($"avatar bounds look wrong (height {worldHeight:0.00} m, {bodyRenderers.Count} renderers), using a default fit");
                body = new Bounds(new Vector3(0f, 0.85f, 0f) / worldScale, new Vector3(0.6f, 1.7f, 0.4f) / worldScale);
                worldHeight = 1.7f;
            }
            _fit = Mathf.Clamp(worldHeight / ReferenceHeight, MinFit, MaxFit) / worldScale;

            PlayerCosmetics cosmetics = _visuals.playerCosmetics != null ? _visuals.playerCosmetics : avatar.playerCosmetics;
            Segment chest = FindSegment(cosmetics, ChestSlots, meshParent, body);
            Segment butt = FindSegment(cosmetics, ButtSlots, meshParent, body);
            if (bodyRenderers.Count > 0) layer = bodyRenderers[0].gameObject.layer;

            _parts = new Part[4];
            _parts[0] = CreatePart(CurveAssets.BreastL, true, -1f, body, chest, layer);
            _parts[1] = CreatePart(CurveAssets.BreastR, true, 1f, body, chest, layer);
            _parts[2] = CreatePart(CurveAssets.ButtL, false, -1f, body, butt, layer);
            _parts[3] = CreatePart(CurveAssets.ButtR, false, 1f, body, butt, layer);
            _lastFrame = -10;

            string who = $"{avatar.playerName} (actor {PlayerUtil.ActorOf(avatar)}, {(avatar.isLocal ? "local" : "remote")})";
            if (!_loggedCalibration)
            {
                _loggedCalibration = true;
                LogCalibration(who, meshParent, body, worldScale, chest, butt, names.ToString());
            }
            else Kit.Info($"attached to {who}: height {worldHeight:0.00} m, fit {_fit:0.00}, chest '{chest.Label}', butt '{butt.Label}'");
        }

        private Part CreatePart(int index, bool chest, float side, Bounds body, Segment segment, int layer)
        {
            float heightFraction = chest ? ChestHeightFraction : ButtHeightFraction;
            float y = body.min.y + body.size.y * heightFraction;
            float surface = chest ? body.max.z : body.min.z;
            float centreX = 0f;
            if (segment.HasBounds)
            {
                // the torso piece gives a tighter surface than the whole body (feet and arms stick out further)
                Bounds b = segment.Bounds;
                surface = chest ? b.max.z : b.min.z;
                centreX = Mathf.Clamp(b.center.x, -0.1f * _fit, 0.1f * _fit);
                y = Mathf.Clamp(y, b.min.y + b.size.y * (chest ? 0.3f : 0.2f), b.max.y - b.size.y * (chest ? 0.2f : 0.3f));
            }
            float outward = chest ? ChestSurfaceOffset : -ButtSurfaceOffset;
            float halfSpacing = side * (chest ? ChestHalfSpacing : ButtHalfSpacing) * _fit;
            var home = new Vector3(
                centreX + halfSpacing,
                y + (chest ? ChestExtraY : ButtExtraY) * _fit,
                surface + outward * _fit);

            CurveAssets.Template source = CurveAssets.Parts[index];
            var go = new GameObject("SemiBotCurves " + CurveAssets.Names[index]) { layer = layer };
            go.transform.SetParent(_mount, false);
            Mesh mesh = Instantiate(source.Mesh);
            mesh.name = source.Mesh.name;
            mesh.hideFlags = HideFlags.HideAndDontSave;
            mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = CurveAssets.Material;
            renderer.enabled = false;

            var part = new Part
            {
                Index = index, Chest = chest, T = go.transform, Renderer = renderer, Mesh = mesh, Source = source,
                Vertices = new Vector3[source.Rest.Length], Normals = new Vector3[source.Rest.Length],
                Calculated = new Vector3[source.Rest.Length], Accum = new Vector3[source.WeldGroups],
                HomePosition = home, HomeSpread = new Vector3(halfSpacing, 0f, 0f),
                HomeRotation = chest ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f)
            };

            if (segment.Follow != null)
            {
                part.Segment = segment.Follow;
                part.SegmentPosition = segment.Follow.InverseTransformPoint(_mount.TransformPoint(home));
                // Converted here, in the build pose, not in Place: converting every frame would pin the part to the
                // mount and lose the torso follow. The map is affine, so this is exact for every size.
                part.SegmentSpread = segment.Follow.InverseTransformPoint(_mount.TransformPoint(home + part.HomeSpread))
                                     - part.SegmentPosition;
                part.SegmentRotation = Quaternion.Inverse(segment.Follow.rotation) * (_mount.rotation * part.HomeRotation);
            }
            Place(part, 1f);
            return part;
        }

        private bool IsBodyRenderer(Renderer r) =>
            (r is MeshRenderer || r is SkinnedMeshRenderer)
            && r.GetComponentInParent<Cosmetic>(true) == null      // hats and backpacks must not change the fit
            && (_mount == null || !r.transform.IsChildOf(_mount));

        /// <summary>Union of the renderers' local boxes, expressed in mount space.</summary>
        private bool Measure(List<Renderer> renderers, out Bounds bounds, StringBuilder names)
        {
            bounds = default(Bounds);
            bool any = false;
            foreach (Renderer r in renderers)
            {
                Transform space = r.transform;
                Bounds local;
                if (r is SkinnedMeshRenderer skin)
                {
                    if (skin.sharedMesh == null) continue;
                    if (skin.rootBone != null) space = skin.rootBone;
                    local = skin.localBounds;
                }
                else
                {
                    var filter = r.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null) continue;
                    local = filter.sharedMesh.bounds;
                }

                var own = default(Bounds);
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? local.min.x : local.max.x,
                        (i & 2) == 0 ? local.min.y : local.max.y, (i & 4) == 0 ? local.min.z : local.max.z);
                    Vector3 p = _mount.InverseTransformPoint(space.TransformPoint(corner));
                    if (i == 0) own = new Bounds(p, Vector3.zero);
                    else own.Encapsulate(p);
                }
                if (!any) { bounds = own; any = true; }
                else bounds.Encapsulate(own);
                if (names != null && names.Length < 1500)
                    names.Append($" {r.name}[y {own.min.y:0.00}..{own.max.y:0.00}, z {own.min.z:0.00}..{own.max.z:0.00}];");
            }
            return any;
        }

        private Segment FindSegment(PlayerCosmetics cosmetics, SemiFunc.CosmeticType[] slots, Transform meshParent, Bounds body)
        {
            var result = new Segment { Label = "none" };
            if (cosmetics == null || cosmetics.cosmeticParents == null) return result;

            var renderers = new List<Renderer>();
            foreach (SemiFunc.CosmeticType slot in slots)
            {
                foreach (PlayerCosmetics.CosmeticParent cp in cosmetics.cosmeticParents)
                {
                    if (cp == null || cp.cosmeticType != slot) continue;
                    if (result.Follow == null && cp.parent != null && cp.parent != meshParent && cp.parent.IsChildOf(meshParent)
                        && Mathf.Abs(cp.parent.lossyScale.x) > 1e-4f)
                    {
                        result.Follow = cp.parent;
                        result.Label = slot + ":" + cp.parent.name;
                    }
                    if (cp.baseMeshes == null) continue;
                    foreach (Transform t in cp.baseMeshes)
                    {
                        if (t == null) continue;
                        Renderer r = t.GetComponent<Renderer>();
                        if (r != null) { if (IsBodyRenderer(r) && !renderers.Contains(r)) renderers.Add(r); continue; }
                        foreach (Renderer child in t.GetComponentsInChildren<Renderer>(true))
                            if (IsBodyRenderer(child) && !renderers.Contains(child)) renderers.Add(child);
                    }
                }
            }

            if (Measure(renderers, out Bounds b, null))
            {
                // only trust a box that looks like one piece of this torso
                float h = body.size.y;
                if (b.size.y > 0.08f * h && b.size.y < 0.7f * h && b.center.y > body.min.y && b.center.y < body.max.y)
                {
                    result.HasBounds = true;
                    result.Bounds = b;
                }
            }
            return result;
        }

        private void LogCalibration(string who, Transform meshParent, Bounds body, float worldScale, Segment chest,
            Segment butt, string renderers)
        {
            Kit.Info($"first avatar measured: {who}");
            Kit.Info($"  mount '{_mount.name}' under '{meshParent.name}' (visuals '{_visuals.name}'), local euler {_mount.localEulerAngles}, world scale {worldScale:0.00}");
            Kit.Info($"  body bounds (mount space) min {body.min:F3} max {body.max:F3}, fit {_fit:0.000}");
            Kit.Info($"  chest follows '{chest.Label}'{(chest.HasBounds ? $" bounds {chest.Bounds.min:F3}..{chest.Bounds.max:F3}" : " (no bounds, using body)")}");
            Kit.Info($"  butt follows '{butt.Label}'{(butt.HasBounds ? $" bounds {butt.Bounds.min:F3}..{butt.Bounds.max:F3}" : " (no bounds, using body)")}");
            foreach (Part p in _parts)
                Kit.Info($"  {CurveAssets.Names[p.Index]} at {p.HomePosition:F3}");
            if (_visuals.playerEyes != null && _visuals.playerEyes.eyeLeft != null)
                Kit.Info($"  left eye at {_mount.InverseTransformPoint(_visuals.playerEyes.eyeLeft.position):F3} (z should be positive)");
            Kit.Info("  renderers:" + renderers);
        }

        // ------------------------------------------------------------------ cleanup

        private void Dispose()
        {
            if (_parts != null)
                foreach (Part p in _parts)
                    if (p != null && p.Mesh != null) Destroy(p.Mesh);
            _parts = null;
            if (_mount != null) Destroy(_mount.gameObject);
            _mount = null;
            _lastFrame = -10;
        }

        private void OnDestroy() => Dispose();
    }
}
