using System.Collections.Generic;
using RepoModKit;
using UnityEngine;
using UnityEngine.Rendering;

namespace LimbLoss
{
    /// <summary>One mesh of a body part, relative to the part frame.</summary>
    internal sealed class Piece
    {
        public Mesh mesh;
        public bool ownsMesh;
        public Renderer source;
        public Vector3 pos, scale;
        public Quaternion rot;
    }

    /// <summary>Finding the transforms of each body part on a player's avatar and reading their meshes.</summary>
    internal static class Body
    {
        private static readonly Dictionary<PlayerAvatarVisuals, Dictionary<int, List<Transform>>> Cache =
            new Dictionary<PlayerAvatarVisuals, Dictionary<int, List<Transform>>>();

        private static readonly List<Renderer> RendererBuf = new List<Renderer>();

        // The "...Mesh" type comes first: its parent is the part's frame and holds both the body mesh and cosmetics.
        private static SemiFunc.CosmeticType[] TypesOf(int part)
        {
            switch (part)
            {
                case Rules.ArmL:
                    return new[] { SemiFunc.CosmeticType.ArmLeftMesh, SemiFunc.CosmeticType.ArmLeft, SemiFunc.CosmeticType.ArmLeftOverlay };
                case Rules.ArmR:
                    return new[] { SemiFunc.CosmeticType.ArmRightMesh, SemiFunc.CosmeticType.ArmRight, SemiFunc.CosmeticType.ArmRightOverlay };
                case Rules.LegL:
                    return new[] { SemiFunc.CosmeticType.LegLeftMesh, SemiFunc.CosmeticType.LegLeft, SemiFunc.CosmeticType.LegLeftOverlay, SemiFunc.CosmeticType.FootLeft };
                case Rules.LegR:
                    return new[] { SemiFunc.CosmeticType.LegRightMesh, SemiFunc.CosmeticType.LegRight, SemiFunc.CosmeticType.LegRightOverlay, SemiFunc.CosmeticType.FootRight };
                default:
                    return new[] { SemiFunc.CosmeticType.BodyTopMesh, SemiFunc.CosmeticType.BodyTop, SemiFunc.CosmeticType.BodyTopOverlay,
                                   SemiFunc.CosmeticType.BodyBottomMesh, SemiFunc.CosmeticType.BodyBottom, SemiFunc.CosmeticType.BodyBottomOverlay };
            }
        }

        private static string[] MeshNames(int part)
        {
            switch (part)
            {
                case Rules.ArmL: return new[] { "mesh_arm_l" };
                case Rules.ArmR: return new[] { "mesh_arm_r" };
                case Rules.LegL: return new[] { "mesh_leg_l" };
                case Rules.LegR: return new[] { "mesh_leg_r" };
                default: return new[] { "mesh_body_top_sphere", "mesh_body_top_flat", "mesh_body_bot" };
            }
        }

        internal static List<Transform> PartRoots(PlayerAvatarVisuals v, int part)
        {
            if (v == null) return new List<Transform>();
            if (!Cache.TryGetValue(v, out var parts)) Cache[v] = parts = new Dictionary<int, List<Transform>>();
            if (parts.TryGetValue(part, out List<Transform> roots))
            {
                bool stale = roots.Count == 0;
                for (int i = 0; i < roots.Count && !stale; i++) stale = roots[i] == null;
                if (!stale) return roots;
                if (roots.Count == 0) return roots;     // already searched and logged: don't spam
            }
            parts[part] = roots = Find(v, part);
            return roots;
        }

        private static List<Transform> Find(PlayerAvatarVisuals v, int part)
        {
            var found = new List<Transform>();
            PlayerCosmetics pc = v.playerCosmetics;
            if (pc == null && v.playerAvatar != null) pc = v.playerAvatar.playerCosmetics;

            if (pc != null && pc.cosmeticParents != null)
            {
                foreach (SemiFunc.CosmeticType type in TypesOf(part))
                    foreach (PlayerCosmetics.CosmeticParent cp in pc.cosmeticParents)
                    {
                        if (cp == null || cp.cosmeticType != type || cp.parent == null) continue;
                        AddRoot(v, found, cp.parent);
                    }
            }
            else Kit.Warn("missing member: no PlayerCosmetics.cosmeticParents on " + v.name);

            if (found.Count == 0)
            {
                Kit.Warn("no cosmetic parent for " + Rules.Name(part) + ", falling back to mesh names");
                Transform[] all = v.GetComponentsInChildren<Transform>(true);
                foreach (string mesh in MeshNames(part))
                    foreach (Transform t in all)
                        if (t.name == mesh && t.parent != null && t.parent.parent != null) AddRoot(v, found, t.parent.parent);
            }
            if (found.Count == 0) Kit.Warn("MISSING TRANSFORM: nothing found for " + Rules.Name(part) + " on " + v.name);
            else
            {
                string names = "";
                foreach (Transform t in found) names += (names.Length > 0 ? ", " : "") + "'" + t.name + "'";
                Kit.Info($"{Rules.Name(part)} of {State.NameOf(v.playerAvatar)}: {names}");
            }
            return found;
        }

        private static void AddRoot(PlayerAvatarVisuals v, List<Transform> list, Transform t)
        {
            // the head must never be hidden or copied
            if (v.headUpTransform != null && v.headUpTransform.IsChildOf(t))
            {
                Kit.Warn("skipped part root '" + t.name + "': it contains the head");
                return;
            }
            foreach (Transform have in list)
                if (t == have || t.IsChildOf(have)) return;
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].IsChildOf(t)) list.RemoveAt(i);
            list.Add(t);
        }

        internal static void ClearCache() { Cache.Clear(); }

        // ------------------------------------------------------------------ geometry

        private static bool ChainActive(Transform t, Transform root)
        {
            while (t != null && t != root)
            {
                if (!t.gameObject.activeSelf) return false;
                t = t.parent;
            }
            return true;
        }

        /// <summary>Meshes of a part (torso includes the carried arms), in the frame of the part's first root.
        /// Ignores forceRenderingOff so it still works once we have hidden the part.</summary>
        internal static bool Collect(PlayerAvatarVisuals v, int part, int carried, List<Piece> pieces,
                                     out Vector3 origin, out Quaternion frame, out Bounds bounds)
        {
            pieces.Clear();
            origin = Vector3.zero; frame = Quaternion.identity; bounds = new Bounds();
            List<Transform> main = PartRoots(v, part);
            if (main.Count == 0 || main[0] == null) return false;
            origin = main[0].position;
            frame = main[0].rotation;

            for (int pass = 0; pass < 2 && pieces.Count == 0; pass++)
            {
                AddPieces(main, pieces, origin, frame, pass == 0);
                if (part == Rules.Torso)
                    foreach (int arm in new[] { Rules.ArmL, Rules.ArmR })
                        if ((carried & arm) != 0) AddPieces(PartRoots(v, arm), pieces, origin, frame, pass == 0);
            }
            if (pieces.Count == 0) return false;

            bool first = true;
            foreach (Piece p in pieces)
            {
                Bounds mb = p.mesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents,
                        new Vector3((c & 1) == 0 ? -1f : 1f, (c & 2) == 0 ? -1f : 1f, (c & 4) == 0 ? -1f : 1f));
                    Vector3 point = p.pos + p.rot * Vector3.Scale(corner, p.scale);
                    if (first) { bounds = new Bounds(point, Vector3.zero); first = false; }
                    else bounds.Encapsulate(point);
                }
            }
            return true;
        }

        private static void AddPieces(List<Transform> roots, List<Piece> pieces, Vector3 origin, Quaternion frame, bool requireEnabled)
        {
            Quaternion inv = Quaternion.Inverse(frame);
            foreach (Transform root in roots)
            {
                if (root == null) continue;
                RendererBuf.Clear();
                root.GetComponentsInChildren(true, RendererBuf);
                foreach (Renderer r in RendererBuf)
                {
                    if (r == null || (requireEnabled && !r.enabled) || !ChainActive(r.transform, root)) continue;
                    var piece = new Piece { source = r };
                    if (r is MeshRenderer)
                    {
                        MeshFilter mf = r.GetComponent<MeshFilter>();
                        piece.mesh = mf != null ? mf.sharedMesh : null;
                        piece.scale = r.transform.lossyScale;
                    }
                    else if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                    {
                        var baked = new Mesh();
                        smr.BakeMesh(baked, true);
                        piece.mesh = baked;
                        piece.ownsMesh = true;
                        piece.scale = Vector3.one;
                    }
                    if (piece.mesh == null) continue;
                    piece.pos = inv * (r.transform.position - origin);
                    piece.rot = inv * r.transform.rotation;
                    pieces.Add(piece);
                }
            }
        }

        /// <summary>Where a new limb object appears: the middle of the part, nudged out of the owner's collider.</summary>
        internal static void SpawnPose(PlayerAvatarVisuals v, PlayerAvatar av, int part, int carried,
                                       out Vector3 pos, out Quaternion rot)
        {
            var pieces = new List<Piece>();
            Vector3 feet = PlayerUtil.Pos(av);
            if (Collect(v, part, carried, pieces, out Vector3 origin, out Quaternion frame, out Bounds b))
            {
                pos = origin + frame * b.center;
                rot = frame;
            }
            else
            {
                Kit.Warn("no meshes to place " + Rules.Name(part) + ", spawning at chest height");
                pos = feet + Vector3.up * 0.8f;
                rot = av.transform.rotation;
            }
            foreach (Piece p in pieces)
                if (p.ownsMesh) Object.Destroy(p.mesh);

            Vector3 outward = pos - feet; outward.y = 0f;
            if (outward.sqrMagnitude < 0.0025f)
            {
                Vector2 c = Random.insideUnitCircle.normalized;
                outward = new Vector3(c.x, 0f, c.y);
            }
            pos += outward.normalized * 0.25f;
            pos.y = Mathf.Max(pos.y, feet.y + 0.35f);
        }

        /// <summary>Distance from a point to the player's body (a line from the feet up).</summary>
        internal static float DistanceToBody(PlayerAvatar av, Vector3 point)
        {
            Vector3 feet = PlayerUtil.Pos(av);
            float y = Mathf.Clamp(point.y, feet.y, feet.y + 1.2f);
            return Vector3.Distance(point, new Vector3(feet.x, y, feet.z));
        }
    }
}
