"""Yumi's animation engine: poses -> local joint rotations (Unity space), baked at 30 fps.

A *pose* is a plain dict of readable controls (torso angles, hand targets, foot positions, finger shapes).
Every pose is solved into *channels* (quaternions / vectors), channels are interpolated with smooth splines, and
each channel is read with its own small delay (hips lead; spine, chest, head, elbow, wrist and fingers follow),
which is what gives the overlap. Hair and skirt are then simulated on top.

Unity numbers: x = her right, y = up, z = forward. Angles in degrees: torso (fwd, turn to her right, tilt to her right).
"""
import math

from mathutils import Matrix, Quaternion, Vector

FPS = 30
IDENT = Quaternion((1, 0, 0, 0))
X, Y, Z = Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1))


def V(*a):
    return Vector(a)


def rx(a):
    return Quaternion(X, math.radians(a))


def ry(a):
    return Quaternion(Y, math.radians(a))


def rz(a):
    return Quaternion(Z, math.radians(a))


def body_rot(fwd, turn, tilt):
    return ry(turn) @ rx(fwd) @ rz(-tilt)


def basis(a, b):
    e0 = a.normalized()
    e1 = (b - e0 * b.dot(e0))
    if e1.length < 1e-6:
        e1 = e0.orthogonal()
    e1.normalize()
    return Matrix((e0, e1, e0.cross(e1))).transposed()


def align(rest_a, rest_b, a, b):
    """rotation taking the rest frame (rest_a, rest_b) onto (a, b)"""
    return (basis(a, b) @ basis(rest_a, rest_b).transposed()).to_quaternion()


def partial(q, k):
    q = q.copy()
    if q.w < 0:
        q.negate()
    return IDENT.slerp(q, k)


# ================================================================================================ finger shapes
# (fingers knuckle, fingers middle, index knuckle, index middle, thumb): 0 = closed fist, 1 = straight
FIST = (0, 0, 0, 0, 0)
RELAX = (0.42, 0.30, 0.55, 0.40, 0.35)
SOFT = (0.62, 0.45, 0.75, 0.55, 0.50)
OPEN = (1.0, 0.85, 1.0, 0.95, 1.0)
POINT = (0, 0, 1.0, 1.0, 0.15)
CLAW = (1.0, 0.0, 1.0, 0.0, 0.85)
CUP = (0.60, 0.20, 0.65, 0.25, 0.70)


# ================================================================================================ arm specs
def ik(t, pole=(0.5, -0.4, -0.6), fd=None, pn=None, sp="chest"):
    """wrist at t (rest-model coordinates, carried by space sp: chest, head, hips, root); elbow toward pole;
    fd = which way the knuckles point, pn = which way the palm faces"""
    return {"k": "ik", "t": V(*t), "pole": V(*pole), "fd": V(*fd) if fd else None, "pn": V(*pn) if pn else None, "sp": sp}


def fk(swing=0, abd=0, twist=0, bend=10, flex=0, dev=0, htwist=0):
    """swing = arm forward, abd = away from the body, bend = elbow, flex = wrist forward, dev = wrist out"""
    return {"k": "fk", "swing": swing, "abd": abd, "twist": twist, "bend": bend, "flex": flex, "dev": dev, "htwist": htwist}


def grip(g, kdir, edge, pole=(0.7, -0.5, -0.4), sp="root"):
    """right hand holding the knife: grip point at g, blade pointing kdir, cutting edge toward edge"""
    return {"k": "grip", "g": V(*g), "kdir": V(*kdir), "edge": V(*edge), "pole": V(*pole), "sp": sp}


def mx(v):
    return Vector((-v[0], v[1], v[2]))


def mirror_arm(a):
    if a["k"] == "fk":
        return dict(a)          # fk values are already side-relative
    if a["k"] == "ik":
        return dict(a, t=mx(a["t"]), pole=mx(a["pole"]), fd=mx(a["fd"]) if a["fd"] else None,
                    pn=mx(a["pn"]) if a["pn"] else None)
    raise ValueError("cannot mirror a knife grip")


def neutral():
    """soft standing pose every one-shot starts and ends on"""
    return dict(
        root=V(0, -0.014, 0), rootyaw=0.0,
        hips=(0, 0, -2.5), spine=(1, 0, 1.5), chest=(0, 0, 1.5), neck=(1, 0, 0), head=(2, 0, 3),
        armR=ik((0.232, 0.775, 0.055), (0.7, -0.2, -0.7), (-0.12, -1, 0.16), (-1, 0, 0.25), "hips"),
        armL=ik((-0.232, 0.780, 0.045), (-0.7, -0.2, -0.7), (0.10, -1, 0.12), (1, 0, 0.2), "hips"),
        fingR=RELAX, fingL=RELAX,
        footR=(0.0, 0, 0.022, -5, 0), footL=(0.0, 0, -0.012, -9, 0),
        two=0.0, flare=0.0)


def pose(base, **kw):
    p = dict(base)
    p.update(kw)
    return p


def mirrored(p):
    q = dict(p)
    q["root"] = mx(p["root"])
    q["rootyaw"] = -p["rootyaw"]
    for k in ("hips", "spine", "chest", "neck", "head"):
        q[k] = (p[k][0], -p[k][1], -p[k][2])
    q["armL"], q["armR"] = mirror_arm(p["armR"]), mirror_arm(p["armL"])
    q["fingL"], q["fingR"] = p["fingR"], p["fingL"]
    for a, b in (("footL", "footR"), ("footR", "footL")):
        f = p[b]
        q[a] = (-f[0], f[1], f[2], -f[3], f[4])
    return q


# ================================================================================================ solver
class Solver:
    def __init__(self, rig):
        self.rig = rig
        J = rig.J
        self.J = J
        self.arm = {}
        self.leg = {}
        for s in "LR":
            S, E, W = J["UpperArm" + s], J["Forearm" + s], J["Hand" + s]
            self.arm[s] = self._limb(S, E, W, V(0, 0, -1))
            H, K, A = J["Thigh" + s], J["Shin" + s], J["Foot" + s]
            self.leg[s] = self._limb(H, K, A, V(0, 0, 1))

    @staticmethod
    def _limb(S, E, W, fallback):
        chord = (W - S).normalized()
        perp = (E - S) - chord * (E - S).dot(chord)
        perp = perp.normalized() if perp.length > 0.003 else fallback
        return {"a": (E - S).length, "b": (W - E).length, "u": (E - S).normalized(), "f": (W - E).normalized(),
                "n": chord.cross(perp).normalized()}

    @staticmethod
    def two_bone(L, S, T, pole):
        """-> (upper world rotation, lower world rotation)"""
        a, b = L["a"], L["b"]
        d = T - S
        dist = min(a + b - 1e-4, max(abs(a - b) + 0.012, d.length))
        u = d.normalized()
        cos_a = max(-1.0, min(1.0, (a * a + dist * dist - b * b) / (2 * a * dist)))
        perp = pole - u * pole.dot(u)
        if perp.length < 1e-5:
            perp = u.orthogonal()
        perp.normalize()
        E = S + u * (a * cos_a) + perp * (a * math.sqrt(1 - cos_a * cos_a))
        W = S + u * dist
        n = u.cross(perp).normalized()
        return (align(L["u"], L["n"], E - S, n), align(L["f"], L["n"], W - E, n))

    def torso(self, ch):
        """world rotations and positions of the trunk chain"""
        J = self.J
        WR = {"Root": ry(ch["rootyaw"])}
        WP = {"Root": J["Root"] + ch["root"]}
        for b, p, key in (("Hips", "Root", "hips"), ("Spine", "Hips", "spine"), ("Chest", "Spine", "chest"),
                          ("Neck", "Chest", "neck"), ("Head", "Neck", "head")):
            WP[b] = WP[p] + WR[p] @ (J[b] - J[p])
            WR[b] = WR[p] @ ch[key]
        return WR, WP

    def space(self, sp, WR, WP):
        J = self.J
        if sp == "root":
            return WR["Root"], lambda t: WR["Root"] @ t + Vector((WP["Root"].x, 0, WP["Root"].z))
        b = {"chest": "Chest", "head": "Head", "hips": "Hips"}[sp]
        return WR[b], lambda t: WP[b] + WR[b] @ (t - J[b])

    def solve_arm(self, side, spec, WR, WP):
        """-> (upper, fore, hand) local rotations"""
        J, sgn = self.J, 1 if side == "R" else -1
        if spec["k"] == "fk":
            up = rz(sgn * spec["abd"]) @ rx(-spec["swing"]) @ ry(sgn * spec["twist"])
            fore = rx(-spec["bend"])
            hand = ry(sgn * spec["htwist"]) @ rz(sgn * spec["dev"]) @ rx(-spec["flex"])
            return up, fore, hand
        h = self.rig.hand[side]
        qsp, point = self.space(spec["sp"], WR, WP)
        S = WP["Chest"] + WR["Chest"] @ (J["UpperArm" + side] - J["Chest"])
        hand_w = None
        if spec["k"] == "grip":
            hand_w = align(self.rig.knife_dir, self.rig.knife_edge, qsp @ spec["kdir"], qsp @ spec["edge"])
            T = point(spec["g"]) - hand_w @ (h["grip"] - J["Hand" + side])
        else:
            T = point(spec["t"])
            if spec["fd"] is not None:
                pn = spec["pn"] if spec["pn"] is not None else V(-sgn, 0, 0)
                hand_w = align(h["fd"], h["pn"], qsp @ spec["fd"], qsp @ pn)
        up_w, fore_w = self.two_bone(self.arm[side], S, T, qsp @ spec["pole"])
        up = WR["Chest"].inverted() @ up_w
        fore = up_w.inverted() @ fore_w
        hand = IDENT.copy()
        if hand_w is not None:
            hand = fore_w.inverted() @ hand_w
            fore, hand = self.share_twist(side, fore, hand)
        return up, fore, hand

    def share_twist(self, side, fore, hand):
        """most of the wrist's roll happens along the forearm, so the wrist skin doesn't wring"""
        axis = self.arm[side]["f"]
        q = hand.copy()
        if q.w < 0:
            q.negate()
        p = axis * Vector((q.x, q.y, q.z)).dot(axis)
        tw = Quaternion((q.w, p.x, p.y, p.z))
        if tw.magnitude < 1e-6:
            return fore, hand
        tw.normalize()
        k = partial(tw, 0.65)
        return fore @ k, k.inverted() @ hand

    def channels(self, p):
        """pose dict -> channel dict"""
        ch = {"root": Vector(p["root"]), "rootyaw": float(p["rootyaw"])}
        for key in ("hips", "spine", "chest", "neck", "head"):
            ch[key] = body_rot(*p[key])
        WR, WP = self.torso(ch)
        for side in "LR":
            up, fore, hand = self.solve_arm(side, p["arm" + side], WR, WP)
            ch["up" + side], ch["fore" + side], ch["hand" + side] = up, fore, hand
            ch["fing" + side] = tuple(float(v) for v in p["fing" + side])
            ch["foot" + side] = tuple(float(v) for v in p["foot" + side])
        ch["two"] = float(p["two"])
        ch["flare"] = float(p["flare"])
        return ch


# ================================================================================================ interpolation
def spline(times, values, t, loop, period):
    """smooth Hermite through scalar keys: flows through keys, stops only where the motion reverses or holds"""
    n = len(times)
    if n == 1:
        return values[0]
    if loop:
        t = times[0] + (t - times[0]) % period
    else:
        if t <= times[0]:
            return values[0]
        if t >= times[-1]:
            return values[-1]

    def key(i):
        if loop:
            return times[i % n] + (i // n) * period, values[i % n]
        i = max(0, min(n - 1, i))
        return times[i], values[i]

    i = 0
    while i + 1 < n and times[i + 1] <= t:
        i += 1
    t0, p0 = key(i)
    t1, p1 = key(i + 1)

    def slope(j):
        if not loop and (j <= 0 or j >= n - 1):
            return 0.0
        ta, a = key(j - 1)
        tb, b = key(j)
        tc, c = key(j + 1)
        h0, h1 = tb - ta, tc - tb
        d0, d1 = (b - a) / h0, (c - b) / h1
        if d0 * d1 <= 0:
            return 0.0
        m = (d0 * h1 + d1 * h0) / (h0 + h1)
        lim = 3 * min(abs(d0), abs(d1))
        return max(-lim, min(lim, m))

    h = t1 - t0
    u = (t - t0) / h
    u2, u3 = u * u, u * u * u
    return ((2 * u3 - 3 * u2 + 1) * p0 + (u3 - 2 * u2 + u) * h * slope(i) +
            (-2 * u3 + 3 * u2) * p1 + (u3 - u2) * h * slope(i + 1))


class Keyed:
    """channel source built from key poses"""

    def __init__(self, solver, keys, loop, period):
        self.times = [t for t, _ in keys]
        self.loop, self.period = loop, period
        self.keys = [solver.channels(p) for _, p in keys]
        # keep quaternion signs continuous from key to key
        for a, b in zip(self.keys, self.keys[1:]):
            for k, v in b.items():
                if isinstance(v, Quaternion) and v.dot(a[k]) < 0:
                    v.negate()

    def get(self, name, t):
        vals = [k[name] for k in self.keys]
        first = vals[0]

        def f(seq):
            return spline(self.times, seq, t, self.loop, self.period)

        if isinstance(first, Quaternion):
            if self.loop:
                vals = [v if v.dot(first) >= 0 else -v for v in vals]
            q = Quaternion([f([v[i] for v in vals]) for i in range(4)])
            q.normalize()
            return q
        if isinstance(first, Vector):
            return Vector([f([v[i] for v in vals]) for i in range(len(first))])
        if isinstance(first, tuple):
            return tuple(f([v[i] for v in vals]) for i in range(len(first)))
        return f(vals)


class Procedural:
    """channel source computed from a pose function of time"""

    def __init__(self, solver, fn, loop, period):
        self.solver, self.fn, self.loop, self.period = solver, fn, loop, period
        self.cache = {}

    def get(self, name, t):
        t = t % self.period if self.loop else max(0.0, min(self.period, t))
        key = round(t, 4)
        if key not in self.cache:
            self.cache[key] = self.solver.channels(self.fn(t))
        v = self.cache[key][name]
        return v.copy() if isinstance(v, (Quaternion, Vector)) else v


# frames of delay per channel
LAG = {"root": 0, "rootyaw": 0, "hips": 0, "spine": 0.8, "chest": 1.6, "neck": 2.4, "head": 3.2, "upL": 1.6,
       "foreL": 3.0, "handL": 4.4, "upR": 1.4, "foreR": 2.8, "handR": 4.2, "fingL": 5.0, "fingR": 4.8, "footL": 0,
       "footR": 0, "two": 0, "flare": 1.0}


class Clip:
    def __init__(self, name, dur, loop, keys=None, fn=None, lag=1.0, breath=1.0, speed=None, look="sweet", extra=None):
        self.extra = extra          # extra(t, channels): trembling, gulps and other noise on top
        self.name, self.dur, self.loop = name, dur, loop
        self.keys, self.fn, self.lag, self.breath, self.speed, self.look = keys, fn, lag, breath, speed, look


# ================================================================================================ baking
class Baker:
    def __init__(self, rig):
        self.rig = rig
        self.s = Solver(rig)
        self.J = rig.J

    # -------------------------------------------------------------------------------- legs
    def foot_target(self, side, foot, root_q):
        """-> (ankle position, foot world rotation). Pitched feet pivot on the ball or the heel, not the ankle."""
        J = self.J
        x, y, z, yaw, pitch = foot
        ankle = J["Foot" + side]
        q = ry(yaw) @ rx(pitch)
        offset = Vector((0, -0.077, 0.116)) if pitch > 0 else Vector((0, -0.076, -0.042))
        pivot = ankle + offset
        pos = pivot + (ry(yaw) @ rx(pitch) @ ry(-yaw)) @ (ankle - pivot)
        return root_q @ (pos + Vector((x, y, z))), root_q @ q

    def leg_drop(self, ch):
        """how far the pelvis has to come down for both planted feet to stay on the floor"""
        WR, WP = self.s.torso(ch)
        drop = 0.0
        for side in "LR":
            if ch["foot" + side][1] > 0.02:
                continue
            A, _ = self.foot_target(side, ch["foot" + side], WR["Root"])
            H = WP["Hips"] + WR["Hips"] @ (self.J["Thigh" + side] - self.J["Hips"])
            L = (self.s.leg[side]["a"] + self.s.leg[side]["b"]) * 0.9975
            horiz = math.hypot(A.x - H.x, A.z - H.z)
            if horiz < L:
                highest = A.y + math.sqrt(L * L - horiz * horiz)
                drop = max(drop, H.y - highest)
        return min(drop, 0.12)

    def legs(self, ch, WR, WP, out):
        J = self.J
        for side in "LR":
            A, foot_w = self.foot_target(side, ch["foot" + side], WR["Root"])
            H = WP["Hips"] + WR["Hips"] @ (J["Thigh" + side] - J["Hips"])
            inward = 0.10 if side == "L" else -0.10
            yaw = ch["foot" + side][3]
            pole = WR["Root"] @ (ry(yaw * 0.6) @ Vector((inward, 0, 1)))
            thigh_w, shin_w = self.s.two_bone(self.s.leg[side], H, A, pole)
            out["Thigh" + side] = WR["Hips"].inverted() @ thigh_w
            out["Shin" + side] = thigh_w.inverted() @ shin_w
            out["Foot" + side] = shin_w.inverted() @ foot_w

    # -------------------------------------------------------------------------------- left hand onto the knife
    def two_handed(self, ch, WR, WP, weight):
        J, rig = self.J, self.rig
        hr, hl = rig.hand["R"], rig.hand["L"]
        Q, P = WR["Chest"], WP["Chest"]
        for b, p, key in (("UpperArmR", "Chest", "upR"), ("ForearmR", "UpperArmR", "foreR"), ("HandR", "ForearmR", "handR")):
            P = P + Q @ (J[b] - J[p])
            Q = Q @ ch[key]
        kdir = Q @ rig.knife_dir
        H = P + Q @ (hr["grip"] - J["HandR"]) - kdir * 0.085
        S = WP["Chest"] + WR["Chest"] @ (J["UpperArmL"] - J["Chest"])
        toward = H - S
        toward -= kdir * toward.dot(kdir)
        hand_w = align(hl["axis"], hl["fd"], kdir, toward)
        T = H - hand_w @ (hl["grip"] - J["HandL"])
        up_w, fore_w = self.s.two_bone(self.s.arm["L"], S, T, WR["Chest"] @ Vector((-0.8, -0.6, 0.1)))
        fore, hand = self.s.share_twist("L", up_w.inverted() @ fore_w, fore_w.inverted() @ hand_w)
        for key, q in (("upL", WR["Chest"].inverted() @ up_w), ("foreL", fore), ("handL", hand)):
            if q.dot(ch[key]) < 0:
                q.negate()
            ch[key] = ch[key].slerp(q, weight)
        ch["fingL"] = tuple(a * (1 - weight) for a in ch["fingL"])

    # -------------------------------------------------------------------------------- one clip
    def bake(self, clip):
        dur, loop = clip.dur, clip.loop
        n = int(round(dur * FPS)) if loop else int(round(dur * FPS)) + 1
        period = n / FPS if loop else dur
        if clip.fn:
            src = Procedural(self.s, clip.fn, loop, dur)
        else:
            src = Keyed(self.s, clip.keys, loop, dur)

        frames = []
        for i in range(n):
            t = i / FPS
            ch = {}
            for name in LAG:
                delay = LAG[name] * clip.lag / FPS
                if not loop:        # no delay on the last few frames, so one-shots always land on their end pose
                    delay *= min(1.0, max(0.0, (dur - t) / 0.35))
                ch[name] = src.get(name, t - delay)
            self.breathe(clip, ch, t, period)
            if clip.extra:
                clip.extra(t, ch)
            frames.append(ch)

        # pelvis height: smooth the leg-length correction over time so it never pops
        drops = [self.leg_drop(ch) for ch in frames]

        def at(seq, i):
            return seq[i % n] if loop else seq[max(0, min(n - 1, i))]

        wide = [max(at(drops, i + k) for k in (-2, -1, 0, 1, 2)) for i in range(n)]
        for i, ch in enumerate(frames):
            soft = sum(at(wide, i + k) * w for k, w in ((-2, 1), (-1, 2), (0, 3), (1, 2), (2, 1))) / 9
            ch["root"].y -= soft

        out = []
        worlds = []
        for ch in frames:
            WR, WP = self.s.torso(ch)
            if ch["two"] > 0.001:
                self.two_handed(ch, WR, WP, ch["two"])
            q = {"Root": WR["Root"], "Hips": ch["hips"], "Spine": ch["spine"], "Chest": ch["chest"], "Neck": ch["neck"],
                 "Head": ch["head"], "Knife": IDENT.copy()}
            for side in "LR":
                h = self.rig.hand[side]
                q["UpperArm" + side] = ch["up" + side]
                q["Forearm" + side] = ch["fore" + side]
                q["Hand" + side] = ch["hand" + side]
                f1, f2, i1, i2, th = ch["fing" + side]
                q["Fingers" + side] = partial(h["open"]["Fingers"], f1)
                q["Fingers%s2" % side] = Quaternion(h["curl"], math.radians(-61 * f2))
                q["Index" + side] = partial(h["open"]["Index"], i1)
                q["Index%s2" % side] = Quaternion(h["curl"], math.radians(-61 * i2))
                q["Fingers%s3" % side] = Quaternion(h["curl"], math.radians(-61 * f2 * 0.9))
                q["Index%s3" % side] = Quaternion(h["curl"], math.radians(-61 * i2 * 0.95))
                q["Thumb" + side] = partial(h["open"]["Thumb"], th)
            self.legs(ch, WR, WP, q)
            out.append(q)
            worlds.append((WR, WP))

        for side in "LR":
            for helper, source in (("Shoulder", "UpperArm"), ("Elbow", "Forearm"), ("Knee", "Shin")):
                self.half(out, source + side, helper + side)
        self.tails(out, worlds, frames, loop)
        self.skirt(out, worlds, frames, loop)

        # continuity of quaternion signs, then the export arrays
        for a, b in zip(out, out[1:]):
            for k, v in b.items():
                if v.dot(a[k]) < 0:
                    v.negate()
        rot = {}
        for name, _ in self.rig.bones:
            flat = []
            for q in out:
                v = q[name]
                flat += [round(v.x, 5), round(v.y, 5), round(v.z, 5), round(v.w, 5)]
            rot[name] = flat
        root = []
        for ch in frames:
            root += [round(ch["root"].x, 5), round(ch["root"].y, 5), round(ch["root"].z, 5)]
        data = {"name": clip.name, "fps": FPS, "loop": loop, "rot": rot, "rootPos": root}
        if clip.speed is not None:
            data["speed"] = clip.speed
        return data

    @staticmethod
    def half(out, source, helper):
        prev = None
        for q in out:
            s = q[source].copy()
            if (s.w < 0) if prev is None else (s.dot(prev) < 0):
                s.negate()
            prev = s
            axis = Vector((s.x, s.y, s.z))
            angle = 2 * math.atan2(axis.length, s.w)        # 0..360, so the half turn never flips side
            q[helper] = Quaternion(axis.normalized(), angle / 2) if axis.length > 1e-6 else IDENT.copy()

    def breathe(self, clip, ch, t, period):
        k = clip.breath
        if k <= 0:
            return
        cycles = max(1, round(period * 0.33))
        w = 2 * math.pi * cycles / period
        fade = 1.0 if clip.loop else min(1.0, t / 0.2, max(0.0, clip.dur - t) / 0.2)
        a = math.sin(w * t) * k * fade
        b = math.sin(w * t - 0.9) * k * fade
        ch["chest"] = ch["chest"] @ rx(-1.3 * a)
        ch["neck"] = ch["neck"] @ rx(0.5 * b)
        ch["head"] = ch["head"] @ rx(0.5 * b)
        ch["upR"] = rz(0.9 * b) @ ch["upR"]
        ch["upL"] = rz(-0.9 * b) @ ch["upL"]

    # -------------------------------------------------------------------------------- twin tails
    def tails(self, out, worlds, frames, loop):
        J = self.J
        n = len(out)
        dt = 1.0 / (FPS * 4)
        for side, sgn in (("L", -1), ("R", 1)):
            b1, b2 = "TwinTail%s1" % side, "TwinTail%s2" % side
            v1 = J[b2] - J[b1]
            v2 = J["TailTip" + side] - J[b2]

            def anchors(i):
                WR, WP = worlds[i]
                qh = WR["Head"]
                pivot = WP["Head"] + qh @ (J[b1] - J["Head"])
                # hair hangs: mostly gravity (rest direction turned with her facing), partly the head's own tilt
                d1 = (qh @ v1).normalized().lerp((WR["Root"] @ v1).normalized(), 0.72).normalized()
                d2 = (qh @ v2).normalized().lerp((WR["Root"] @ v2).normalized(), 0.85).normalized()
                return pivot, d1, d2, qh, WP

            def collide(p, cur):
                WP = cur[4]
                out_side = cur[3] @ Vector((sgn, 0, 0))
                for lo, hi, rad in (("Hips", "Chest", 0.165), ("Chest", "Neck", 0.140)):
                    a, b = WP[lo], WP[hi]
                    ab = b - a
                    u = max(0.0, min(1.0, (p - a).dot(ab) / max(1e-9, ab.length_squared)))
                    off = p - (a + ab * u)
                    if off.length < rad:
                        p = a + ab * u + (off + out_side * rad * 0.6).normalized() * rad
                return p

            seq = list(range(n))
            warm = max(3, math.ceil(5.0 * FPS / n)) if loop else 0
            seq = [i % n for i in range(warm * n)] + seq if loop else seq
            pivot, d1, d2, qh, WP = anchors(seq[0])
            p1 = pivot + d1 * v1.length
            p2 = p1 + d2 * v2.length
            u1, u2 = Vector(), Vector()
            prev = anchors(seq[0])
            result = [None] * n
            for step, i in enumerate(seq):
                cur = anchors(i)
                for k in range(1, 5):
                    f = k / 4
                    pivot = prev[0].lerp(cur[0], f)
                    d1 = prev[1].lerp(cur[1], f).normalized()
                    d2 = prev[2].lerp(cur[2], f).normalized()
                    # damped springs toward the hanging shape; the pivot's motion is what swings them
                    t1 = pivot + d1 * v1.length
                    vel_p = (cur[0] - prev[0]) * FPS
                    u1 += ((t1 - p1) * 130.0 - (u1 - vel_p * 0.55) * 6.0) * dt
                    p1 += u1 * dt
                    p1 = pivot + (p1 - pivot).normalized() * v1.length
                    t2 = p1 + d2 * v2.length
                    u2 += ((t2 - p2) * 75.0 - (u2 - u1 * 0.6) * 4.2) * dt
                    p2 += u2 * dt
                    p2 = collide(p2, cur)
                    p2 = p1 + (p2 - p1).normalized() * v2.length
                prev = cur
                if step >= len(seq) - n:
                    qh = cur[3]
                    base = (qh @ v1).rotation_difference(p1 - pivot)
                    w1 = self.clamp_from(base @ qh, qh, 48)
                    end1 = pivot + w1 @ (qh.inverted() @ (qh @ v1))
                    w2 = (w1 @ v2).rotation_difference(p2 - p1) @ w1
                    w2 = self.clamp_from(w2, w1, 38)
                    result[i] = (qh.inverted() @ w1, w1.inverted() @ w2)
            if loop:        # ease out the last bit of difference at the seam
                for j in range(1, 5):
                    i = n - j
                    k = (5 - j) / 5 * 0.35
                    a, b = result[i]
                    a0, b0 = result[0]
                    result[i] = (a.slerp(a0, k), b.slerp(b0, k))
            for i in range(n):
                out[i][b1], out[i][b2] = result[i]

    @staticmethod
    def clamp_from(q, ref, degrees):
        d = ref.inverted() @ q
        if d.w < 0:
            d.negate()
        angle = 2 * math.acos(min(1.0, d.w))
        if angle <= math.radians(degrees):
            return q
        return ref @ IDENT.slerp(d, math.radians(degrees) / angle)

    # -------------------------------------------------------------------------------- skirt
    def skirt(self, out, worlds, frames, loop):
        """each panel follows the thighs only once they push past the cone of the skirt; negative x = hem forward"""
        J = self.J
        n = len(out)
        raw = []
        for i, q in enumerate(out):
            WR, WP = worlds[i]
            down = WR["Hips"].inverted() @ (WR["Root"] @ Vector((0, -1, 0)))
            pitch = max(-12.0, min(40.0, math.degrees(math.atan2(down.z, -down.y))))       # pelvis: + = bent forward
            lift, spread = {}, {}
            for side, sgn in (("L", -1), ("R", 1)):
                d = q["Thigh" + side] @ (J["Shin" + side] - J["Thigh" + side]).normalized()
                lift[side] = math.degrees(math.atan2(d.z, max(-d.y, -0.2))) - pitch       # relative to the floor
                spread[side] = math.degrees(math.atan2(d.x * sgn, max(0.3, abs(d.y) + abs(d.z))))
            prev = worlds[i - 1] if i else (worlds[-1] if loop else worlds[0])
            nxt = worlds[(i + 1) % n] if loop else worlds[min(n - 1, i + 1)]
            acc = (nxt[1]["Hips"].y - 2 * WP["Hips"].y + prev[1]["Hips"].y) * FPS * FPS
            flare = frames[i]["flare"] + max(-3.0, min(10.0, acc * 0.7))                    # bounce puffs it out
            hang = max(0.0, pitch)
            fmax = max(lift["L"], lift["R"])
            bmax = max(0.0, -lift["L"], -lift["R"])
            f = -(hang * 0.7 + min(92.0, max(0.0, fmax - 15.0) * 0.92)) - flare
            b = min(70.0, bmax * 0.75) + flare - hang * 0.2
            side_rot = {}
            for side, sgn in (("L", -1), ("R", 1)):
                fwd = min(72.0, max(0.0, lift[side] - 12.0) * 0.72)
                back = min(20.0, max(0.0, -lift[side]) * 0.35)
                roll = sgn * (max(-4.0, min(40.0, spread[side] * 0.9)) + flare)
                side_rot[side] = (-(hang * 0.45 + fwd) + back, roll)
            raw.append((f, b, side_rot["L"], side_rot["R"]))

        def at(i):
            return raw[i % n] if loop else raw[max(0, min(n - 1, i))]

        for i in range(n):
            win = [(at(i - k), w) for k, w in ((0, 3), (1, 3), (2, 2), (3, 1))]       # trails the legs slightly
            f = sum(r[0] * w for r, w in win) / 9
            b = sum(r[1] * w for r, w in win) / 9
            out[i]["SkirtF"] = rx(min(f, at(i)[0] * 0.9))       # never later than the knee coming through
            out[i]["SkirtB"] = rx(b)
            for j, side in ((2, "L"), (3, "R")):
                pitch = sum(r[j][0] * w for r, w in win) / 9
                roll = sum(r[j][1] * w for r, w in win) / 9
                out[i]["Skirt" + side] = rz(roll) @ rx(min(pitch, at(i)[j][0] * 0.9))
