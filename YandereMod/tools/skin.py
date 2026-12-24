"""Yumi's skeleton and skin weights (runs inside Blender, used by export_skin.py).

Meshes are authored by build_yumi.py in Blender space (Z up, faces -Y, +X = her left). Everything that leaves this
module is in Unity space (x = her right, y = up, z = forward): unity = (-x, z, -y).

Beyond the bones named in SPEC_V3 there are a few extras (a generic loader needs nothing special for them):
  ShoulderL/R, ElbowL/R, KneeL/R        half-rotation helpers, so joints bend without collapsing
  Fingers?, Fingers?2, Fingers?3, Index?, Index?2, Index?3, Thumb?   so hands can open, point and make claws
"""
import math

from mathutils import Vector

import build_yumi as by
from anim import align


def U(p):
    """Blender authoring space -> Unity space (also for directions)"""
    return Vector((-p[0], p[2], -p[1]))


def smooth(x):
    x = min(1.0, max(0.0, x))
    return x * x * (3 - 2 * x)


class Rig:
    """Call after by.assemble(). J[name] = rest position (Unity), bones = [(name, parent)] parents first."""

    def __init__(self):
        bones, J = [], {}

        def add(name, parent, pos_blender):
            bones.append((name, parent))
            J[name] = U(pos_blender)

        add("Root", None, (0, 0, 0))
        add("Hips", "Root", (0, 0.004, 0.860))
        add("Spine", "Hips", (0, 0.004, 0.945))
        add("Chest", "Spine", (0, 0.006, 1.065))
        add("Neck", "Chest", (0, 0.010, 1.222))
        add("Head", "Neck", (0, 0.006, 1.282))
        self.hand = {}
        for side, s in (("L", 1), ("R", -1)):
            S, E, W = by.arm_path(s)
            add("Shoulder" + side, "Chest", S)
            add("UpperArm" + side, "Chest", S)
            add("Elbow" + side, "UpperArm" + side, E)
            add("Forearm" + side, "UpperArm" + side, E)
            add("Hand" + side, "Forearm" + side, W)
            piv = by.HAND_RIG[s]["pivots"]
            for base in ("Fingers", "Index"):
                add(base + side, "Hand" + side, piv[base + side])
                add(base + side + "2", base + side, piv[base + side + "2"])
                add(base + side + "3", base + side + "2", piv[base + side + "3"])
            add("Thumb" + side, "Hand" + side, piv["Thumb" + side])
            # hand rest frame: fd = wrist -> knuckles, pn = the way the palm faces, grip axis of the closed fist
            palm = by.palm_point(s)
            pn = Vector((-s, 0, 0))
            axis = by.hand_axis(s)
            grip = by.grip_point(s)
            if s < 0:
                pn = by.R_TWIST @ pn
                axis = by.R_TWIST @ axis
            fd, d = U(palm - W).normalized(), U(axis).normalized()
            # knuckle joints: the rotation that takes the curled finger to lie along the hand, finger row square to it
            row = (d - fd * d.dot(fd)).normalized()
            chord = {k: U(v).normalized() for k, v in by.HAND_RIG[s]["chord"].items()}
            opening = {base: align(chord[base + side], d, fd, row) for base in ("Fingers", "Index")}
            opening["Thumb"] = chord["Thumb" + side].rotation_difference((fd + row * 0.55).normalized())
            self.hand[side] = {
                "fd": fd, "pn": U(pn).normalized(), "axis": d, "grip": U(grip), "open": opening,
                "curl": -U(by.HAND_RIG[s]["axis"]).normalized(),
            }
        add("Knife", "HandR", by.grip_point(-1))
        for side, s in (("L", 1), ("R", -1)):
            add("Thigh" + side, "Hips", (s * 0.066, 0.004, 0.800))
            add("Knee" + side, "Thigh" + side, by.leg_center(s, 0.43))
            add("Shin" + side, "Thigh" + side, by.leg_center(s, 0.43))
            add("Foot" + side, "Shin" + side, by.leg_center(s, 0.078))
        for side, s in (("L", 1), ("R", -1)):
            add("TwinTail%s1" % side, "Head", (s * 0.098, 0.022, 1.462))
            add("TwinTail%s2" % side, "TwinTail%s1" % side, (s * 0.207, 0.074, 1.200))
            J["TailTip" + side] = U((s * 0.240, 0.070, 0.900))      # not a bone, the spring sim aims at it
        add("SkirtF", "Hips", (0, -0.060, 0.945))
        add("SkirtB", "Hips", (0, 0.060, 0.945))
        add("SkirtL", "Hips", (0.085, 0, 0.945))
        add("SkirtR", "Hips", (-0.085, 0, 0.945))
        self.bones = bones
        self.J = J
        self.index = {n: i for i, (n, _) in enumerate(bones)}
        self.knife_dir = U(by.KNIFE_DIR).normalized()
        self.knife_edge = U(Vector((-0.83, 0.0, -0.56))).normalized()

    # ------------------------------------------------------------------------------------------ weights
    # p is always a rest position in Blender authoring space
    @staticmethod
    def chain(x, anchors):
        """anchors = [(x, {bone: w}), ...] sorted by x; linear blend between neighbours"""
        if x <= anchors[0][0]:
            return dict(anchors[0][1])
        for (x0, a), (x1, b) in zip(anchors, anchors[1:]):
            if x <= x1:
                t = (x - x0) / (x1 - x0)
                out = {k: v * (1 - t) for k, v in a.items()}
                for k, v in b.items():
                    out[k] = out.get(k, 0.0) + v * t
                return out
        return dict(anchors[-1][1])

    TORSO = [(0.905, {"Hips": 1}), (0.990, {"Spine": 1}), (1.030, {"Spine": 1}), (1.110, {"Chest": 1}),
             (1.205, {"Chest": 1}), (1.255, {"Neck": 1}), (1.268, {"Neck": 1}), (1.305, {"Head": 1})]

    def torso(self, p):
        return self.chain(p.z, self.TORSO)

    def cardigan(self, p):
        """torso, with the shoulder corners dragged along a little by the arm"""
        w = self.torso(p)
        k = 0.5 * smooth((abs(p.x) - 0.082) / 0.045) * smooth((p.z - 1.085) / 0.075)
        if k > 0.001:
            w = {n: v * (1 - k) for n, v in w.items()}
            w["Shoulder" + ("L" if p.x > 0 else "R")] = k
        return w

    def skirt(self, p):
        if p.z >= 0.95:
            return self.cardigan(p)
        base = self.torso(p)
        k = smooth((0.95 - p.z) / 0.24)
        th = math.atan2(p.x, -p.y)          # 0 = front, +90 deg = her left
        c, s = math.cos(th), math.sin(th)
        out = {n: v * (1 - k) for n, v in base.items()}
        for name, v in (("SkirtF", max(0, c) ** 2), ("SkirtB", max(0, -c) ** 2), ("SkirtL", max(0, s) ** 2),
                        ("SkirtR", max(0, -s) ** 2)):
            if v * k > 0.002:
                out[name] = v * k
        return out

    def arm(self, p, side):
        s = 1 if side == "L" else -1
        S, E, W = by.arm_path(s)

        def along(a, b):
            d = b - a
            t = (p - a).dot(d) / d.length_squared
            return t, (p - (a + d * max(0.0, min(1.0, t)))).length

        t0, d0 = along(S, E)
        t1, d1 = along(E, W)
        u = min(1.0, t0) if d0 <= d1 else 1.0 + max(0.0, t1)
        sh, up, el, fo, ha = (n + side for n in ("Shoulder", "UpperArm", "Elbow", "Forearm", "Hand"))
        return self.chain(u, [
            (-0.15, {"Chest": 1}), (-0.04, {"Chest": 0.5, sh: 0.5}), (0.08, {sh: 0.7, up: 0.3}), (0.32, {up: 1}),
            (0.76, {up: 1}), (0.90, {up: 0.45, el: 0.55}), (1.00, {el: 1}), (1.10, {el: 0.55, fo: 0.45}),
            (1.24, {fo: 1}), (1.86, {fo: 1}), (2.00, {fo: 0.5, ha: 0.5}), (2.12, {ha: 1})])

    def sleeve(self, p, side):
        """like the arm, but the cuff stays on the forearm"""
        w = self.arm(p, side)
        ha = w.pop("Hand" + side, 0.0)
        if ha:
            w["Forearm" + side] = w.get("Forearm" + side, 0.0) + ha
        return w

    def leg(self, p, side):
        hi, kn, sh, fo = (n + side for n in ("Thigh", "Knee", "Shin", "Foot"))
        return self.chain(p.z, [
            (0.072, {fo: 1}), (0.100, {fo: 0.5, sh: 0.5}), (0.140, {sh: 1}), (0.355, {sh: 1}),
            (0.392, {sh: 0.45, kn: 0.55}), (0.430, {kn: 1}), (0.468, {kn: 0.55, hi: 0.45}), (0.505, {hi: 1}),
            (0.730, {hi: 1}), (0.790, {hi: 0.6, "Hips": 0.4}), (0.840, {"Hips": 1})])

    PART_RULE = {
        "Body": "cardigan", "Head": "head", "ArmL": "armL", "ArmR": "armR", "LegL": "legL", "LegR": "legR",
        "SlipSkirt": "skirt", "Skirt": "skirt", "Apron": "skirt", "Cardigan": "cardigan",
        "SleeveL": "sleeveL", "SleeveR": "sleeveR", "HairBow": "head", "FaceSweet": "head", "FacePout": "head",
        "FaceSmirk": "head", "FaceUnhinged": "head", "BloodLightHead": "head", "BloodLightBody": "cardigan",
        "BloodHeavyHead": "head", "BloodHeavyBody": "cardigan", "BloodHeavyArmL": "armL", "BloodHeavyArmR": "armR",
        "Knife": {"Knife": 1.0},
    }

    def weights(self, part, p, spec):
        """-> ([4 bone indices], [4 weights])"""
        spec = spec or self.PART_RULE[part]
        if isinstance(spec, dict):
            w = spec
        elif spec == "head":
            w = {"Head": 1.0}
        elif spec == "hairlow":          # long locks rest on the chest, so they don't swing through it
            k = 0.7 * smooth((1.315 - p.z) / 0.17)
            w = {"Head": 1 - k, "Chest": k}
        elif spec in ("torso", "cardigan", "skirt"):
            w = getattr(self, spec)(p)
        else:
            w = getattr(self, spec[:-1])(p, spec[-1])
        top = sorted(((v, n) for n, v in w.items() if v > 0.001), reverse=True)[:4]
        total = sum(v for v, _ in top)
        bi = [self.index[n] for _, n in top]
        bw = [round(v / total, 4) for v, _ in top]
        bw[0] = round(bw[0] + 1.0 - sum(bw), 4)
        while len(bi) < 4:
            bi.append(0)
            bw.append(0.0)
        return bi, bw
