"""Animation clips for the girl and the chibis, authored as maths (no hand keys) on the imported skeletons.

Space is the game's: metres, +Y up, +Z forward, the character's right is +X. Every bone's rest rotation is
identity, so a local rotation is expressed in axes that line up with the world at rest.
Imported by convert.py inside Blender (needs mathutils).
"""
import math

from mathutils import Quaternion, Vector

X, Y, Z = Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1))
TAU = math.tau


def smooth(k):
    k = min(1.0, max(0.0, k))
    return k * k * (3.0 - 2.0 * k)


def lerp(a, b, k):
    return a + (b - a) * k


class Skeleton:
    def __init__(self, names, parents, model):
        self.names, self.parent = names, parents
        self.index = {n: i for i, n in enumerate(names)}
        self.model = [Vector(p) for p in model]
        self.local = [self.model[i] - self.model[p] if p >= 0 else self.model[i].copy() for i, p in enumerate(parents)]

    def at(self, name):
        return self.model[self.index[name]].copy()

    def length(self, a, b):
        return (self.at(b) - self.at(a)).length


class Pose:
    def __init__(self, sk):
        self.sk = sk
        self.q = [Quaternion() for _ in sk.names]
        self.hips = sk.local[0].copy()

    def world(self, i):
        p = self.sk.parent[i]
        return self.q[i].copy() if p < 0 else self.world(p) @ self.q[i]

    def pos(self, i):
        p = self.sk.parent[i]
        return self.hips.copy() if p < 0 else self.pos(p) + self.world(p) @ self.sk.local[i]

    def turn(self, bone, axis, degrees):
        """Extra rotation about an axis of the parent's frame."""
        i = self.sk.index.get(bone)
        if i is not None:
            self.q[i] = Quaternion(axis, math.radians(degrees)) @ self.q[i]

    def set_world(self, bone, rotation):
        i = self.sk.index[bone]
        p = self.sk.parent[i]
        self.q[i] = rotation if p < 0 else self.world(p).inverted() @ rotation

    def aim(self, bone, child, direction):
        """Point bone->child along a world direction with the least twist relative to the parent."""
        i, c = self.sk.index[bone], self.sk.index[child]
        rest = self.sk.model[c] - self.sk.model[i]
        parent = self.world(self.sk.parent[i])
        delta = (parent @ rest).rotation_difference(Vector(direction))
        self.set_world(bone, delta @ parent)


# ---------------------------------------------------------------------- limbs
def side_name(side):
    return "Left" if side < 0 else "Right"


def arm(p, side, upper, fore):
    """Directions are (outwards, up, forwards) for either arm."""
    s = side_name(side)
    p.aim(s + " arm", s + " elbow", (side * upper[0], upper[1], upper[2]))
    p.aim(s + " elbow", s + " wrist", (side * fore[0], fore[1], fore[2]))


def arms(p, upper, fore):
    for side in (-1, 1):
        arm(p, side, upper, fore)


def curl(p, side, degrees):
    """Bend the fingers towards the palm (claws)."""
    suffix = "_L" if side < 0 else "_R"
    for finger in ("IndexFinger", "MiddleFinger", "RingFinger", "LittleFinger"):
        for joint in "123":
            p.turn(finger + joint + suffix, Z, -side * degrees)


def leg(p, side, ankle, pitch=0.0):
    """Two-bone IK: put the ankle at `ankle`, knee forwards. Positive pitch points the toe down."""
    sk, s = p.sk, side_name(side)
    hip = p.pos(sk.index[s + " leg"])
    a, b = sk.length(s + " leg", s + " knee"), sk.length(s + " knee", s + " ankle")
    d = ankle - hip
    reach = min(max(d.length, abs(a - b) + 1e-4), (a + b) * 0.9995)
    n = d.normalized()
    pole = Vector((side * 0.06, 0.0, 1.0))
    pole = (pole - n * pole.dot(n)).normalized()
    cos = max(-1.0, min(1.0, (a * a + reach * reach - b * b) / (2.0 * a * reach)))
    thigh = n * cos + pole * math.sin(math.acos(cos))
    p.aim(s + " leg", s + " knee", thigh)
    p.aim(s + " knee", s + " ankle", hip + n * reach - (hip + thigh * a))
    p.set_world(s + " ankle", Quaternion(X, math.radians(pitch)))


def rest_ankle(sk, side, widen=1.0):
    v = sk.at(side_name(side) + " ankle")
    v.x *= widen
    return v


def stand(p, widen=1.0):
    for side in (-1, 1):
        leg(p, side, rest_ankle(p.sk, side, widen))


def lean(p, degrees):
    """Positive leans the upper body forwards, shared between spine and chest."""
    p.turn("Spine", X, degrees * 0.5)
    p.turn("Chest", X, degrees * 0.5)


def head(p, pitch=0.0, yaw=0.0, tilt=0.0):
    """Positive pitch looks down, positive yaw to her right."""
    for bone, share in (("Neck", 0.35), ("Head", 0.65)):
        p.turn(bone, Z, tilt * share)
        p.turn(bone, X, pitch * share)
        p.turn(bone, Y, yaw * share)


def size(sk):
    """Metres of hip-to-ankle leg: everything that travels scales with it."""
    return sk.length("Left leg", "Left knee") + sk.length("Left knee", "Left ankle")


# ---------------------------------------------------------------------- locomotion
def gait(sk, kind, phase, speed, period, stance, menace=False):
    """One frame of a walk or run cycle. In stance the foot moves back at exactly `speed`, so it never skates."""
    p = Pose(sk)
    chibi = kind == "chibi"
    run = stance < 0.45
    legs = size(sk)
    travel = speed * period * stance
    lift = legs * (0.30 if run else 0.16) * (1.25 if chibi else 1.0)
    targets = {}
    for side, offset in ((-1, 0.0), (1, 0.5)):
        u = (phase + offset) % 1.0
        rest = rest_ankle(sk, side, 0.95 if chibi else 0.62)
        if u < stance:
            k = u / stance
            z, y = rest.z + travel * (0.5 - k), rest.y
            pitch = lerp(-12.0, 0.0, smooth(k / 0.25)) if k < 0.7 else lerp(0.0, 24.0, smooth((k - 0.7) / 0.3))
        else:
            k = (u - stance) / (1.0 - stance)
            # leaves and lands at ground speed (Hermite), so there is no jerk at contact
            m = -speed * period * (1.0 - stance)
            h00, h10, h01, h11 = 2 * k**3 - 3 * k**2 + 1, k**3 - 2 * k**2 + k, -2 * k**3 + 3 * k**2, k**3 - k**2
            z = rest.z + h00 * (-travel * 0.5) + h10 * m + h01 * (travel * 0.5) + h11 * m
            y = rest.y + lift * math.sin(math.pi * k) ** (1.0 if not run else 0.8)
            pitch = lerp(24.0, -12.0, smooth(k)) + (30.0 * math.sin(math.pi * k) if run else 0.0)
        targets[side] = (Vector((rest.x, y, z)), pitch)

    bob = legs * (0.075 if run else 0.03) * (1.5 if chibi else 1.0)
    wave = -math.cos(2 * TAU * (phase - stance * 0.5)) if run else -math.cos(2 * TAU * phase)
    y = sk.local[0].y - legs * (0.04 if run else 0.015) + bob * wave
    # never higher than both legs can reach (only matters for the foot that is on the floor)
    for side, offset in ((-1, 0.0), (1, 0.5)):
        if (phase + offset) % 1.0 > stance:
            continue
        hip = sk.at(side_name(side) + " leg") - sk.at("Hips")
        t = targets[side][0]
        flat = (t.x - hip.x) ** 2 + (t.z - hip.z - sk.local[0].z) ** 2
        reach = (legs * 0.998) ** 2 - flat
        if reach > 0:
            y = min(y, t.y + math.sqrt(reach) - hip.y)
    cycle = math.cos(TAU * phase)
    p.hips = Vector((-legs * 0.02 * math.sin(TAU * phase) * (0.0 if run else 1.0), y, sk.local[0].z))
    twist = 4.0 if chibi else 6.0
    p.turn("Hips", Y, twist * cycle)
    p.turn("Spine", Y, -twist * 0.8 * cycle)
    p.turn("Chest", Y, -twist * 0.9 * cycle)
    lean(p, (14.0 if run else 4.0) + (7.0 if menace else 0.0))
    for side, (target, pitch) in targets.items():
        leg(p, side, target, pitch)

    if menace:
        for side in (-1, 1):
            sway = math.sin(TAU * phase + (0 if side < 0 else math.pi))
            arm(p, side, (0.22, -0.46 + 0.07 * sway, 0.86), (-0.08, -0.08 + 0.1 * sway, 1.0))
            curl(p, side, 30)
        head(p, -2.0, -twist * 0.2 * cycle, 20.0 + 6.0 * math.sin(TAU * phase))
    else:
        swing = (48.0 if run else 26.0) * (1.2 if chibi else 1.0)
        bend = math.radians(75.0 if run else 18.0)
        out = 0.52 if chibi else 0.17
        for side in (-1, 1):
            a = math.radians(swing * side * cycle + (8.0 if run else 0.0))
            arm(p, side, (out, -math.cos(a), math.sin(a)), (out * 0.55, -math.cos(a + bend), math.sin(a + bend)))
            curl(p, side, 14)
        head(p, -5.0 if run else -1.0, -twist * 0.25 * cycle, 2.0 * math.sin(TAU * phase))
    return p


# ---------------------------------------------------------------------- poses shared by both
def hang(p, kind, breathe=0.0):
    out = 0.50 if kind == "chibi" else 0.15
    arms(p, (out + 0.015 * breathe, -1.0, 0.02), (out * 0.6, -1.0, 0.14))
    for side in (-1, 1):
        curl(p, side, 14)


def breathing(p, u, amount=1.0):
    b = math.sin(TAU * u)
    p.turn("Chest", X, -1.2 * b * amount)
    p.hips.y += size(p.sk) * 0.004 * b * amount
    return b


# ---------------------------------------------------------------------- the girl
def girl_idle(sk, t, u):
    p = Pose(sk)
    b = breathing(p, u)
    stand(p, 0.7)
    hang(p, "girl", b)
    head(p, 0.0, 6.0 * math.sin(TAU * u), 3.0 * math.sin(TAU * u + 1.0))
    return p


def girl_menace_idle(sk, t, u):
    p = Pose(sk)
    b = breathing(p, u, 2.0)
    lean(p, 9.0)
    stand(p, 0.95)
    arms(p, (0.26, -0.7 + 0.03 * b, 0.65), (-0.05, -0.35, 1.0))
    for side in (-1, 1):
        curl(p, side, 34)
    head(p, 4.0, 0.0, 22.0 + 7.0 * math.sin(TAU * u))
    return p


def girl_lurk(sk, t, u):
    p = Pose(sk)
    breathing(p, u)
    stand(p, 0.45)
    arms(p, (0.16, -1.0, -0.22), (-0.5, -0.78, -0.38))   # hands behind her back
    head(p, 2.0, 0.0, 7.0 * math.sin(TAU * u))
    p.turn("Chest", Z, 1.6 * math.sin(TAU * u))
    return p


def girl_stare(sk, t, u):
    p = Pose(sk)
    lean(p, 3.0)
    stand(p, 0.55)
    arms(p, (0.13, -1.0, 0.0), (0.12, -1.0, 0.03))       # too straight, too still
    head(p, 6.0, 0.0, 19.0 + 0.6 * math.sin(TAU * u))
    return p


def girl_huff(sk, t, u):
    p = Pose(sk)
    heave = math.sin(TAU * u)
    up = max(0.0, heave)
    lean(p, 4.0 - 4.0 * up)
    p.hips.y -= size(sk) * 0.012 * (1.0 - up)
    stand(p, 0.85)
    for side in (-1, 1):
        p.turn(side_name(side) + " shoulder", Z, side * (3.0 + 11.0 * up))
    arms(p, (0.34 + 0.06 * up, -1.0, -0.05), (0.2, -1.0, 0.05))
    for side in (-1, 1):
        curl(p, side, 70)
    head(p, 13.0 - 5.0 * up, 0.0, 8.0)
    return p


def girl_glow(sk, t, u):
    p = Pose(sk)
    tremble = math.sin(TAU * u * 9.0)
    lean(p, 11.0 + 0.5 * tremble)
    p.hips.y -= size(sk) * 0.02
    stand(p, 1.0)
    arms(p, (0.42, -0.9, 0.05), (0.22 + 0.02 * tremble, -0.75, 0.55))
    for side in (-1, 1):
        p.turn(side_name(side) + " shoulder", Z, side * 8.0)
        curl(p, side, 38)
    head(p, 14.0, 1.5 * tremble, 9.0 * math.sin(TAU * u) + 1.2 * tremble)
    return p


def girl_leave(sk, t, u):
    p = Pose(sk)
    b = breathing(p, u)
    lean(p, 9.0)
    stand(p, 0.6)
    arms(p, (0.1, -1.0, 0.1 + 0.01 * b), (0.02, -1.0, 0.16))
    head(p, 30.0, 0.0, 4.0 * math.sin(TAU * u))
    return p


def keyed(t, keys):
    """keys = [(time, {channel: value})]; smooth steps between them."""
    if t <= keys[0][0]:
        return dict(keys[0][1])
    for (t0, a), (t1, b) in zip(keys, keys[1:]):
        if t <= t1:
            k = smooth((t - t0) / (t1 - t0))
            return {name: lerp(a[name], b[name], k) for name in a}
    return dict(keys[-1][1])


def strike(sk, t, keys):
    v = keyed(t, keys)
    p = Pose(sk)
    legs = size(sk)
    p.hips.y -= legs * v["crouch"]
    p.hips.z += legs * v["shift"]
    p.turn("Hips", Y, v["twist"] * 0.4)
    p.turn("Spine", Y, v["twist"] * 0.6)
    lean(p, v["lean"])
    for side in (-1, 1):
        ankle = rest_ankle(sk, side, 0.9)
        ankle.z += legs * (v["step"] if side > 0 else -v["step"] * 0.25)
        leg(p, side, ankle)
        arm(p, side, (v["uo"], v["uy"], v["uz"]), (v["fo"], v["fy"], v["fz"]))
        curl(p, side, v["claw"])
    head(p, v["pitch"], 0.0, v["tilt"])
    return p


def _k(crouch, shift, twist, lean_, step, upper, fore, claw, pitch, tilt):
    return dict(crouch=crouch, shift=shift, twist=twist, lean=lean_, step=step, uo=upper[0], uy=upper[1], uz=upper[2],
                fo=fore[0], fy=fore[1], fz=fore[2], claw=claw, pitch=pitch, tilt=tilt)


REST_K = _k(0.0, 0.0, 0.0, 6.0, 0.0, (0.22, -0.8, 0.45), (0.0, -0.6, 0.8), 30, 3, 20)


def girl_lunge(sk, t, u):
    """At a player: cock back, then both claws thrust out at chest height. Contact at 0.4 s."""
    wind = _k(0.06, -0.10, -22, -8, 0.0, (0.55, -0.45, -0.75), (0.1, 0.35, -0.3), 45, 8, 26)
    hit = _k(0.14, 0.22, 10, 27, 0.55, (0.16, -0.12, 1.0), (-0.12, 0.05, 1.0), 55, -16, 12)
    return strike(sk, t, [(0.0, REST_K), (0.27, wind), (0.42, hit), (0.85, hit), (1.4, REST_K)])


def girl_smash(sk, t, u):
    """At a chibi: both hands up high, then down into the floor. Contact at 0.45 s."""
    wind = _k(0.0, -0.05, 0, -14, 0.0, (0.3, 1.0, -0.15), (-0.12, 1.0, -0.45), 60, -8, 24)
    hit = _k(0.40, 0.12, 0, 55, 0.35, (0.14, -0.72, 0.7), (-0.14, -0.95, 0.35), 45, -14, 10)
    return strike(sk, t, [(0.0, REST_K), (0.32, wind), (0.46, hit), (1.0, hit), (1.7, REST_K)])


# ---------------------------------------------------------------------- the chibis
def hop(p, height, tuck=0.6, widen=1.0):
    """Lift the whole chibi; the feet leave the floor a little less than the hips."""
    p.hips.y += height
    for side in (-1, 1):
        ankle = rest_ankle(p.sk, side, widen)
        ankle.y += height * (1.0 + tuck * 0.35)
        ankle.z -= height * 0.3 * tuck
        leg(p, side, ankle, 35.0 * min(1.0, height / (size(p.sk) * 0.5)))


def chibi_idle(sk, t, u):
    p = Pose(sk)
    b = breathing(p, u, 1.5)
    stand(p)
    hang(p, "chibi", b)
    look = math.sin(TAU * u)
    head(p, -2.0, 24.0 * look * abs(look), 5.0 * math.sin(TAU * u * 2.0))
    return p


def chibi_point(sk, t, u):
    p = Pose(sk)
    bounce = abs(math.sin(TAU * u))
    wave = math.sin(TAU * u * 2.0)
    hop(p, size(sk) * 0.30 * bounce, 0.5)
    lean(p, 3.0)
    arm(p, 1, (0.22, 0.16 + 0.05 * wave, 1.0), (0.1, 0.24 + 0.08 * wave, 1.0))
    arm(p, -1, (0.9, 0.35 + 0.25 * wave, 0.15), (0.3 + 0.35 * wave, 1.0, 0.15))
    head(p, -9.0, 8.0, -7.0 + 5.0 * wave)
    return p


def chibi_alarm(sk, t, u):
    p = Pose(sk)
    bounce = abs(math.sin(TAU * u))
    wave = math.sin(TAU * u * 3.0)
    hop(p, size(sk) * 0.48 * bounce, 0.9)
    lean(p, -5.0)
    arm(p, 1, (0.25, 0.05, 1.0), (0.12, 0.12, 1.0))
    arm(p, -1, (1.0, 0.4 + 0.2 * wave, 0.3), (0.7 + 0.6 * wave, 0.8, 0.3))
    head(p, -6.0, 9.0 * wave, 4.0 * wave)
    return p


def chibi_happy(sk, t, u):
    p = Pose(sk)
    bounce = abs(math.sin(TAU * u))
    wave = math.sin(TAU * u * 2.0)
    hop(p, size(sk) * 0.62 * bounce, 1.0)
    lean(p, -6.0)
    arm(p, -1, (0.75 + 0.2 * wave, 0.72, 0.1), (0.35 - 0.3 * wave, 1.0, 0.1))
    arm(p, 1, (0.75 - 0.2 * wave, 0.72, 0.1), (0.35 + 0.3 * wave, 1.0, 0.1))
    head(p, -14.0, 0.0, 8.0 * wave)
    return p


def chibi_gift(sk, t, u):
    p = Pose(sk)
    rock = math.sin(TAU * u)
    breathing(p, u)
    lean(p, 13.0)
    stand(p)
    for side in (-1, 1):
        arm(p, side, (0.35, -0.3 + 0.05 * rock, 1.0), (-0.22, 0.04 + 0.08 * rock, 1.0))
    head(p, -24.0, 0.0, 9.0 * rock)
    return p


def chibi_carry(sk, t, u):
    p = Pose(sk)
    strain = math.sin(TAU * u * 2.0)
    p.hips.y -= size(sk) * (0.07 + 0.035 * strain)
    lean(p, -3.0)
    stand(p, 1.45)
    arms(p, (0.7, 0.3, 0.8), (0.4, 1.0, 0.7))     # up and wide: straight up would vanish into the huge head
    head(p, -16.0, 0.0, 2.0 * strain)
    return p


def chibi_cower(sk, t, u):
    p = Pose(sk)
    tremble = math.sin(TAU * u * 4.0)
    p.hips.y -= size(sk) * 0.36
    p.hips.x += size(sk) * 0.018 * tremble
    lean(p, 22.0)
    stand(p, 1.25)
    arms(p, (0.55, -0.05, 1.0), (-0.45, 0.8 + 0.04 * tremble, 0.5))   # hiding the face
    head(p, 10.0, 3.0 * tremble, 2.0 * tremble)
    return p


def chibi_lookup(sk, t, u):
    p = Pose(sk)
    breathing(p, u)
    lean(p, -4.0)
    stand(p, 0.8)
    for side in (-1, 1):
        arm(p, side, (0.3, -0.85, 0.5), (-0.55, -0.1, 0.8))   # hands together
    head(p, -30.0, 0.0, 13.0 * math.sin(TAU * u))
    return p


def chibi_death(sk, t, u):
    """Flung up, tumbling over backwards with everything flailing, lands on its back."""
    p = Pose(sk)
    legs = size(sk)
    air = min(1.0, t / 0.72)
    height = legs * 2.3 * 4.0 * air * (1.0 - air)
    floor = legs * 0.50
    p.hips.y = lerp(sk.local[0].y, floor, smooth(air * 1.15 - 0.15)) + height
    p.hips.z = -legs * 0.9 * smooth(air)
    # ends a little short of flat: the huge head rests on the floor instead of sinking into it
    p.turn("Hips", X, -436.0 * smooth(air))
    p.turn("Hips", Y, 30.0 * math.sin(math.pi * air))
    flail = math.sin(t * 34.0) * (1.0 - smooth((t - 0.6) / 0.3))
    for side in (-1, 1):
        s = side_name(side)
        p.turn(s + " arm", Z, side * (58.0 + 35.0 * flail * side))
        p.turn(s + " elbow", X, -30.0 * abs(flail))
        p.turn(s + " leg", X, -10.0 + 42.0 * flail * side)
        p.turn(s + " leg", Z, side * 16.0)
        p.turn(s + " knee", X, 25.0 + 20.0 * flail * side)
    head(p, lerp(-20.0, 34.0, smooth(air)), 0.0, 14.0 * flail)
    return p


# ---------------------------------------------------------------------- secondary motion
def skirt(p):
    """Skirt panels follow the thigh under them, or the legs would poke through."""
    sk = p.sk
    swing = {}
    for side in (-1, 1):
        s = side_name(side)
        i = sk.index[s + " leg"]
        d = p.world(sk.parent[i]).inverted() @ (p.pos(sk.index[s + " knee"]) - p.pos(i))
        swing[side] = math.degrees(math.atan2(d.z, -d.y))     # positive = thigh forwards
    hips = sk.at("Hips")
    for i, name in enumerate(sk.names):
        if "Skirt" not in name or sk.names[sk.parent[i]] != "Hips":
            continue
        r = sk.model[i] - hips
        radius = math.hypot(r.x, r.z) or 1.0
        front, right = r.z / radius, r.x / radius
        w_right = smooth(0.5 + right * 0.8)
        fwd = max(0.0, swing[1]) * w_right + max(0.0, swing[-1]) * (1.0 - w_right)
        back = min(0.0, swing[1]) * w_right + min(0.0, swing[-1]) * (1.0 - w_right)
        angle = fwd * (0.55 + 0.45 * max(0.0, front)) + back * (0.35 + 0.55 * max(0.0, -front))
        p.q[i] = Quaternion(X, math.radians(-angle)) @ p.q[i]


def hair(p, u, amount, trail):
    """A travelling sway down every hanging chain; `trail` streams it out behind."""
    sk = p.sk
    for i, name in enumerate(sk.names):
        if not ("Hair" in name or "Ribbon" in name or "RubberBand" in name):
            continue
        depth, j = 0, sk.parent[i]
        while j >= 0 and sk.names[j] != "Head" and sk.names[j] != "HeadTip":
            depth, j = depth + 1, sk.parent[j]
        front = sk.model[i].z > sk.model[sk.index["Head"]].z + 0.01
        lag = math.sin(TAU * u - depth * 0.8 + i * 0.37)
        p.turn(name, Z, amount * 0.6 * math.cos(TAU * u - depth * 0.8 + i * 0.37))
        p.turn(name, X, amount * lag + (0.0 if front else trail * (1.0 if depth < 2 else 0.45)))


# ---------------------------------------------------------------------- baking
def bake(sk, kind, name, frames, fps, loop, fn, speed=0.0, sway=1.0, trail=0.0, dress=True):
    rot = [[] for _ in sk.names]
    pos = []
    for f in range(frames):
        t = f / fps
        u = f / frames if loop else t
        p = fn(sk, t, u)
        if dress:
            skirt(p)
        hair(p, u if loop else t, sway, trail)
        for i, q in enumerate(p.q):
            q = q.normalized()
            if rot[i] and rot[i][-1].dot(q) < 0:
                q.negate()
            rot[i].append(q)
        pos.append(p.hips)
    keep = {}
    for i, seq in enumerate(rot):
        if any(abs(q.w) < 0.999999 for q in seq):
            keep[sk.names[i]] = [round(v, 5) for q in seq for v in (q.x, q.y, q.z, q.w)]
    return {"name": name, "fps": round(fps, 4), "loop": loop, "speed": speed, "rot": keep,
            "pos": [round(v, 5) for h in pos for v in h]}


def build(sk, kind):
    clips = []

    def loop(name, seconds, fn, fps=20.0, **kw):
        frames = max(8, int(round(seconds * fps)))
        clips.append(bake(sk, kind, name, frames, frames / seconds, True, fn, **kw))

    def once(name, seconds, fn, fps=30.0, **kw):
        clips.append(bake(sk, kind, name, int(round(seconds * fps)) + 1, fps, False, fn, **kw))

    def cycle(name, speed, period, stance, menace=False, **kw):
        loop(name, period, lambda s, t, u: gait(s, kind, u, speed, period, stance, menace), fps=24 / period, speed=speed, **kw)

    if kind == "girl":
        loop("idle", 3.2, girl_idle)
        cycle("walk", 1.3, 0.92, 0.58, sway=3.0, trail=6.0)
        cycle("run", 3.2, 0.66, 0.33, sway=5.0, trail=26.0)
        loop("menace_idle", 2.6, girl_menace_idle)
        cycle("menace_walk", 1.5, 0.98, 0.6, True, sway=3.0, trail=5.0)
        cycle("menace_run", 3.2, 0.68, 0.34, True, sway=5.0, trail=24.0)
        loop("lurk", 3.6, girl_lurk)
        loop("stare", 3.0, girl_stare, sway=0.3)
        loop("huff", 0.9, girl_huff, fps=24, sway=2.0)
        loop("glow", 1.2, girl_glow, fps=40, sway=2.5)
        loop("leave", 3.0, girl_leave)
        once("lunge", 1.4, girl_lunge, sway=2.0)
        once("smash", 1.7, girl_smash, sway=2.0)
    else:
        loop("idle", 3.0, chibi_idle, sway=1.5)
        cycle("walk", 1.0, 0.34, 0.55, sway=4.0, trail=8.0)
        cycle("run", 2.6, 0.28, 0.3, sway=6.0, trail=22.0)
        loop("point", 0.8, chibi_point, fps=30, sway=4.0)
        loop("alarm", 0.56, chibi_alarm, fps=36, sway=5.0)
        loop("happy", 0.76, chibi_happy, fps=32, sway=5.0)
        loop("gift", 1.4, chibi_gift)
        loop("carry", 0.9, chibi_carry, sway=1.0)
        loop("cower", 0.5, chibi_cower, fps=32, sway=3.0)
        loop("lookup", 2.4, chibi_lookup)
        once("death", 1.1, chibi_death, sway=14.0)
    return clips
