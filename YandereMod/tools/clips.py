"""Every clip Yumi has. Names are the API (SPEC_V3 + the gameplay agent's mini-game poses).

Readable controls only: torso (fwd, turn right, tilt right) in degrees, hand targets in metres (x = her right,
y = up, z = forward), foot offsets (x, y, z, toes turned right, toes down). See anim.py.
"""
import math

from anim import (CLAW, CUP, FIST, OPEN, POINT, RELAX, SOFT, V, Clip, fk, grip, ik, mirrored, neutral, pose, rx, ry, rz)

TAU = 2 * math.pi


def S(x):
    return math.sin(TAU * x)


def C(x):
    return math.cos(TAU * x)


def smooth(x):
    x = min(1.0, max(0.0, x))
    return x * x * (3 - 2 * x)


def hermite(s, p0, p1, m0, m1):
    s2, s3 = s * s, s * s * s
    return (2 * s3 - 3 * s2 + 1) * p0 + (s3 - 2 * s2 + s) * m0 + (-2 * s3 + 3 * s2) * p1 + (s3 - s2) * m1


def arm_r(t, pole, fd, pn, sp="chest"):
    return ik(t, pole, fd, pn, sp)


def arm_l(t, pole, fd, pn, sp="chest"):
    """written with right-hand numbers, mirrored"""
    m = lambda v: (-v[0], v[1], v[2])
    return ik(m(t), m(pole), m(fd), m(pn), sp)


def both(t, pole, fd, pn, sp="chest"):
    return dict(armR=arm_r(t, pole, fd, pn, sp), armL=arm_l(t, pole, fd, pn, sp))


# ------------------------------------------------------------------------------------------------ shared poses
NEU = neutral()

BACK_R = arm_r((0.045, 0.878, -0.150), (1.0, 0.1, -0.45), (-0.7, -0.7, 0.05), (0, 0, -1), "hips")
BACK_L = arm_l((0.038, 0.866, -0.162), (1.0, 0.1, -0.45), (-0.7, -0.7, 0.05), (0, 0, -1), "hips")
SIDE_R, SIDE_L = NEU["armR"], NEU["armL"]
HIP_R = arm_r((0.165, 0.935, 0.020), (1.0, 0.1, -0.2), (-0.35, -0.65, 0.65), (-1, 0, 0), "hips")
HIP_L = arm_l((0.165, 0.935, 0.020), (1.0, 0.1, -0.2), (-0.35, -0.65, 0.65), (-1, 0, 0), "hips")
CHEEKS = both((0.092, 1.255, 0.100), (0.8, -1.0, 0.2), (-0.2, 1, -0.05), (-1, 0, -0.45), "head")
EYES = both((0.048, 1.322, 0.135), (0.55, -1.0, 0.3), (-0.14, 1, -0.08), (0, 0, -1), "head")


def keyed(name, dur, keys, base=NEU, **kw):
    return Clip(name, dur, False, keys=[(t, pose(base, **o)) for t, o in keys], **kw)


def looped(name, dur, keys, base, **kw):
    return Clip(name, dur, True, keys=[(t, pose(base, **o)) for t, o in keys], **kw)


# ================================================================================================ idles
def idle_sweet():
    base = pose(NEU, armR=BACK_R, armL=BACK_L, fingR=SOFT, fingL=SOFT, footR=(0, 0, 0.025, -9, 0),
                footL=(0.012, 0, -0.008, 4, 0))
    return looped("idle_sweet", 5.0, [
        (0.00, dict(root=V(0.030, -0.020, 0), hips=(0, 7, -6), spine=(1, 2, 4.5), chest=(-2, 4, 3.5), neck=(0, -1, 3),
                    head=(3, -7, 10))),
        (1.25, dict(root=V(0.0, 0.010, 0.012), hips=(0, 0, 0), spine=(-2, 0, 0), chest=(-5, 0, 0), head=(-5, 0, 1),
                    footR=(0, 0, 0.025, -9, 17), footL=(0.012, 0, -0.008, 4, 17))),
        (2.50, dict(root=V(-0.030, -0.020, 0), hips=(0, -7, 6), spine=(1, -2, -4.5), chest=(-2, -4, -3.5),
                    neck=(0, 1, -3), head=(3, 8, -11))),
        (3.75, dict(root=V(0.0, -0.032, -0.006), hips=(2, 0, 0), spine=(5, 0, 0), chest=(4, 0, 0), neck=(2, 0, 0),
                    head=(8, 0, 2))),
    ], base, breath=1.0)


def idle_pout():
    fists = both((0.222, 0.757, -0.042), (0.9, 0.1, -0.5), (0.05, -1, -0.12), (-1, 0, 0.05), "hips")
    base = pose(NEU, root=V(-0.034, -0.016, 0), hips=(0, -5, 8), spine=(1, 0, -6), chest=(5, 6, -3), neck=(3, 6, 0),
                head=(12, 24, 6), fingR=(0.05, 0.05, 0.08, 0.08, 0.15), fingL=(0.05, 0.05, 0.08, 0.08, 0.15),
                footR=(0.022, 0, 0.085, 14, 26), footL=(0.0, 0, -0.010, -7, 0), **fists)
    swivel = lambda yaw, pitch=30: (0.022, 0, 0.085, yaw, pitch)
    return looped("idle_pout", 5.0, [
        (0.00, dict()),
        (1.15, dict(head=(14, 28, 7), chest=(6, 7, -3))),
        (1.45, dict(head=(19, 32, 6), chest=(9, 8, -3), root=V(-0.034, -0.030, 0))),        # wind up
        (1.80, dict(head=(-10, -32, -8), neck=(-4, -9, 0), chest=(-4, -8, 4), root=V(-0.040, -0.002, 0))),   # hmph!
        (2.10, dict(head=(-4, -27, -6), neck=(-1, -7, 0), chest=(-1, -6, 3), footR=swivel(30))),
        (2.55, dict(head=(-3, -28, -6), chest=(0, -6, 3), footR=swivel(-16, 38))),
        (3.00, dict(head=(-2, -27, -5), chest=(1, -5, 2), footR=swivel(26))),
        (3.40, dict(head=(6, 0, 4), neck=(2, 0, 0), chest=(4, 0, -1), footR=swivel(-6))),   # sneaks a look
        (3.85, dict(head=(8, -2, 6), chest=(4, -1, -1))),
        (4.35, dict(head=(10, 28, 8), chest=(6, 7, -3))),
    ], base, breath=1.6)


def idle_angry():
    fists = both((0.262, 0.752, -0.038), (1.0, 0.15, -0.45), (0.10, -1, 0.0), (-1, 0, 0.2), "hips")
    out = both((0.290, 0.782, -0.060), (1.0, 0.2, -0.45), (0.16, -1, -0.04), (-1, 0, 0.2), "hips")
    base = pose(NEU, root=V(0.012, -0.040, 0), hips=(6, 0, 0), spine=(7, 0, 0), chest=(9, 0, 0), neck=(2, 0, 0),
                head=(-6, 0, 3), fingR=FIST, fingL=FIST, footR=(0.040, 0, 0.040, 10, 0),
                footL=(-0.040, 0, -0.025, -10, 0), **fists)

    def extra(t, ch):                       # shaking with temper
        k = 0.45 + 0.55 * smooth(S(t / 3.2) * 2)
        ch["handR"] = ch["handR"] @ rz(3.5 * k * S(t * 10))
        ch["handL"] = ch["handL"] @ rz(-3.5 * k * S(t * 10 + 0.4))
        ch["upR"] = rz(1.2 * k * S(t * 7.5)) @ ch["upR"]
        ch["upL"] = rz(-1.2 * k * S(t * 7.5)) @ ch["upL"]

    return looped("idle_angry", 3.2, [
        (0.00, dict()),
        (0.40, dict(chest=(1, 0, 0), spine=(4, 0, 0), root=V(0.012, -0.022, 0), head=(-2, 0, 2), **out)),
        (0.80, dict(chest=(10, 0, 0), root=V(0.004, -0.044, 0))),
        (1.20, dict(chest=(1, 3, 0), spine=(4, 2, 0), root=V(-0.020, -0.022, 0), head=(-2, -3, -3), **out)),
        (1.62, dict(chest=(10, 4, 0), root=V(-0.026, -0.046, 0), head=(-4, -4, -4))),
        (1.82, dict(head=(-9, -8, 19), neck=(0, -2, 5), root=V(-0.026, -0.040, 0))),        # twitch
        (2.02, dict(head=(-9, -8, 20), neck=(0, -2, 5), chest=(8, 3, 0))),
        (2.20, dict(head=(-3, 0, -3))),
        (2.45, dict(chest=(1, -2, 0), spine=(4, -2, 0), root=V(0.0, -0.022, 0), head=(-2, 3, 0), **out)),
        (2.85, dict(chest=(10, 0, 0), root=V(0.014, -0.046, 0))),
    ], base, breath=0.0, extra=extra)


# ================================================================================================ locomotion
def gait_foot(ph, duty, v, T, lift, contact, off, x=0.0, z0=0.0, yaw=0.0, lift_pow=1.0):
    """one foot through a cycle that starts at touchdown; on the floor it slides back at exactly v"""
    ph %= 1.0
    E = v * duty * T
    if ph < duty:
        s = ph / duty
        z = E / 2 - s * E
        y = 0.0
        pitch = contact * (1 - smooth(s / 0.22)) + off * smooth((s - 0.62) / 0.38)
    else:
        s = (ph - duty) / (1 - duty)
        m = -v * (1 - duty) * T
        z = hermite(s, -E / 2, E / 2, m, m)
        y = lift * math.sin(math.pi * s ** lift_pow)
        pitch = off + (contact - off) * smooth(s)
    return (x, y, z + z0, yaw, pitch)


def walk():
    T, v, duty = 0.80, 1.30, 0.54

    def fn(t):
        p = t / T
        return pose(
            NEU,
            root=V(0.022 * S(p + 0.02), -0.042 - 0.020 * C(2 * p - 0.04), 0),
            hips=(3, -8 * C(p), -6.5 * S(p)), spine=(0, 4 * C(p), 4.5 * S(p)),
            chest=(1 + 1.8 * C(2 * p - 0.2), 6 * C(p - 0.03), 3.5 * S(p)), neck=(0, -2 * C(p - 0.06), -1.5 * S(p - 0.1)),
            head=(1 + 2.5 * C(2 * p - 0.4), -1.5 * C(p - 0.1), 5 * S(p - 0.14)),
            armR=fk(swing=2 - 22 * C(p - 0.05), abd=16, bend=18 + 16 * max(0, -C(p - 0.12)), flex=-6 * C(p - 0.2), dev=22),
            armL=fk(swing=2 + 22 * C(p - 0.05), abd=16, bend=18 + 16 * max(0, C(p - 0.12)), flex=6 * C(p - 0.2), dev=22),
            fingR=SOFT, fingL=SOFT,
            footR=gait_foot(p, duty, v, T, 0.090, -16, 36, -0.014, 0.0, -2),
            footL=gait_foot(p + 0.5, duty, v, T, 0.090, -16, 36, 0.014, 0.0, 2))

    return Clip("walk", T, True, fn=fn, speed=v, breath=0.4, lag=0.5)


def skip():
    """step - hop - land on the same foot, then the other; the free knee comes up high"""
    T, v = 0.76, 2.4
    h = v * T / 2                               # ground covered in one half cycle
    z0 = 0.17
    z_hop = z0 - h * 0.26                       # where the support foot leaves for the hop
    z_end = z_hop - h * 0.20

    def support(s, x, yaw):
        if s < 0.26:
            z, y, pitch = z0 - h * s, 0.0, -10 * (1 - smooth(s / 0.08)) + 22 * smooth((s - 0.14) / 0.12)
        elif s < 0.66:
            a = (s - 0.26) / 0.40
            z, y = z_hop, 0.080 * math.sin(math.pi * a)
            pitch = 22 + 22 * math.sin(math.pi * a) - 28 * smooth((a - 0.5) / 0.5)
        elif s < 0.86:
            a = (s - 0.66) / 0.20
            z, y, pitch = z_hop - h * (s - 0.66), 0.0, -6 + 6 * smooth(a / 0.3) + 30 * smooth((a - 0.4) / 0.6)
        else:
            a = (s - 0.86) / 0.14
            z, y, pitch = z_end - h * 0.14 * (a - a * a / 2), 0.045 * a * a, 30 + 6 * a
        return (x, y, z, yaw, pitch)

    z_off = z_end - h * 0.07

    def swing(s, x, yaw):
        z = hermite(s, z_off, z0, 0.0, -h)
        y = 0.045 * (1 - s) + 0.235 * math.sin(math.pi * s ** 0.8) ** 1.2
        pitch = 36 - 46 * smooth(s)
        return (x, y, z, yaw, pitch)

    def fn(t):
        u = (t / T) % 1.0
        s = (u % 0.5) / 0.5
        if s < 0.26:
            ry_ = -0.050 - 0.028 * math.sin(math.pi * s / 0.26)
        elif s < 0.66:
            ry_ = -0.050 + 0.115 * math.sin(math.pi * (s - 0.26) / 0.40)
        elif s < 0.86:
            ry_ = -0.050 - 0.030 * math.sin(math.pi * (s - 0.66) / 0.20)
        else:
            ry_ = -0.050 + 0.040 * math.sin(math.pi * (s - 0.86) / 0.14)
        right_down = u < 0.5
        w = S(u)
        return pose(
            NEU,
            root=V(0.022 * w, ry_, 0),
            hips=(6, 10 * w, -6 * w), spine=(0, -4 * w, 4 * w), chest=(-3, -11 * w, 3 * w), neck=(-2, 3 * w, 2 * w),
            head=(-4 + 3 * C(2 * u - 0.3), 6 * w, 14 * S(u - 0.08)),
            armR=fk(swing=2 + 44 * S(u - 0.02), abd=24, bend=26 + 20 * max(0, w), flex=14 * S(u - 0.15), dev=30),
            armL=fk(swing=2 - 44 * S(u - 0.02), abd=24, bend=26 + 20 * max(0, -w), flex=-14 * S(u - 0.15), dev=30),
            fingR=OPEN, fingL=OPEN,
            footR=support(s, -0.01, 3) if right_down else swing(s, -0.01, 3),
            footL=swing(s, 0.01, -3) if right_down else support(s, 0.01, -3))

    return Clip("skip", T, True, fn=fn, speed=v, breath=0.0, lag=0.45)


def sneak():
    T, v, duty = 1.40, 0.70, 0.60

    def paw(side, bob):
        f = arm_r if side > 0 else arm_l
        return f((0.135, 1.075 + 0.030 * bob, 0.215 + 0.015 * bob), (0.55, -1.0, -0.15), (-0.12, -0.7, 0.7),
                 (0, -0.7, -0.7))

    def fn(t):
        p = t / T
        return pose(
            NEU,
            root=V(0.032 * S(p + 0.02), -0.135 - 0.020 * C(2 * p - 0.05), 0),
            hips=(13, -7 * C(p), -4 * S(p)), spine=(11, 3 * C(p), 3 * S(p)), chest=(9, 6 * C(p), 3 * S(p)),
            neck=(-10, 6 * S(p - 0.1), 0), head=(-21 + 3 * C(2 * p), 15 * S(p - 0.14), 9 * S(p - 0.2)),
            armR=paw(1, C(2 * p - 0.2)), armL=paw(-1, C(2 * p - 0.7)),
            fingR=(0.55, 0.10, 0.65, 0.10, 0.45), fingL=(0.55, 0.10, 0.65, 0.10, 0.45),
            footR=gait_foot(p, duty, v, T, 0.145, 24, 36, -0.012, 0.01, -3, 0.8),
            footL=gait_foot(p + 0.5, duty, v, T, 0.145, 24, 36, 0.012, 0.01, 3, 0.8))

    return Clip("sneak", T, True, fn=fn, speed=v, breath=0.5, lag=0.6)


def run_unhinged():
    T, v, duty = 0.56, 3.8, 0.27

    def fn(t):
        p = t / T
        twitch = S(3 * p) ** 5
        return pose(
            NEU,
            root=V(0.020 * S(p), -0.085 - 0.034 * C(2 * p - 0.34), 0),
            hips=(17, -10 * C(p), -5 * S(p)), spine=(12, 5 * C(p), 4 * S(p)),
            chest=(10 + 3 * C(2 * p - 0.3), 8 * C(p), 4 * S(p)), neck=(-9, -3 * C(p), 9),
            head=(-24 + 4 * C(2 * p - 0.5), 5 * twitch, 22 + 9 * twitch),
            armR=grip((0.335, 0.860 + 0.025 * C(2 * p - 0.5), -0.170 + 0.03 * C(p)), (0.30, -0.36, -0.88),
                      (0.05, -0.93, 0.36), (0.9, 0.2, -0.4)),
            armL=arm_l((0.175 + 0.035 * S(p), 1.160 + 0.075 * S(p - 0.2), 0.390 + 0.05 * C(p)), (0.9, -0.5, -0.1),
                       (-0.1, 0.2, 1), (0, -1, 0.2)),
            fingR=FIST, fingL=CLAW,
            footR=gait_foot(p, duty, v, T, 0.250, -6, 48, -0.008, -0.02, -2, 0.72),
            footL=gait_foot(p + 0.5, duty, v, T, 0.250, -6, 48, 0.008, -0.02, 2, 0.72))

    return Clip("run_unhinged", T, True, fn=fn, speed=v, breath=0.0, lag=0.45, look="snapped")


def carry():
    """walking with an armful; short steps, so it also reads as standing if the playback stops"""
    T, v, duty = 1.1, 0.6, 0.66

    def fn(t):
        p = t / T

        def hand(side, d):
            f = arm_r if side > 0 else arm_l
            return f((0.108, 0.990 + 0.016 * C(2 * p - d), 0.285), (0.9, -0.7, -0.25), (-0.12, 0.05, 1), (-1, 0.45, 0))

        return pose(
            NEU,
            root=V(0.030 * S(p + 0.02), -0.042 - 0.015 * C(2 * p - 0.06), -0.012),
            hips=(-3, -5 * C(p), -5.5 * S(p)), spine=(-8, 2 * C(p), 4 * S(p)), chest=(-7, 3 * C(p), 3 * S(p)),
            neck=(5, 0, 0), head=(10 + 2 * C(2 * p - 0.5), 0, 6 * S(p - 0.14)),
            armR=hand(1, 0.24), armL=hand(-1, 0.30), fingR=CUP, fingL=CUP,
            footR=gait_foot(p, duty, v, T, 0.060, -9, 24, 0.004, 0.0, 6),
            footL=gait_foot(p + 0.5, duty, v, T, 0.060, -9, 24, -0.004, 0.0, -6))

    return Clip("carry", T, True, fn=fn, speed=v, breath=0.6, lag=0.6)


# ================================================================================================ other loops
def peek(left=True):
    """head, shoulder and fingers come out past a corner edge 0.19 m to that side of her origin"""
    base = pose(NEU, root=V(-0.040, -0.028, 0), hips=(0, -3, -4), spine=(5, -3, -16), chest=(3, -4, -15),
                neck=(0, -4, -2), head=(2, -9, 9),
                armL=ik((-0.212, 1.045, 0.195), (-0.8, -1, -0.3), (0.15, 0.35, 1), (1, 0, -0.15), "root"),
                armR=ik((0.000, 0.985, 0.135), (0.8, -0.8, -0.3), (-0.8, 0.4, 0.1), (0, 0, -1), "chest"),
                fingL=(0.78, 0.20, 0.85, 0.20, 0.7), fingR=(0.2, 0.2, 0.3, 0.3, 0.2),
                footR=(0.0, 0, 0.0, 4, 0), footL=(-0.050, 0, 0.030, -8, 0))
    keys = [
        (0.00, dict()),
        (0.90, dict(root=V(-0.062, -0.032, 0), spine=(7, -4, -19), chest=(4, -6, -17), head=(4, -13, 5))),
        (1.70, dict(root=V(-0.065, -0.034, 0), spine=(7, -4, -19), chest=(4, -6, -18), head=(2, -12, 16))),
        (2.30, dict(root=V(-0.015, -0.020, 0), spine=(3, -1, -10), chest=(2, -2, -10), head=(9, -2, 11))),   # ducks back
        (2.80, dict(root=V(-0.022, -0.024, 0), spine=(4, -2, -12), chest=(2, -3, -12), head=(-3, -7, 17))),
    ]
    if left:
        return looped("peek_left", 3.6, keys, base, breath=0.8)
    poses = [(t, mirrored(pose(base, **o))) for t, o in keys]
    return Clip("peek_right", 3.6, True, keys=poses, breath=0.8)


def hide_crouch():
    base = pose(NEU, root=V(0, -0.400, -0.045), hips=(14, 0, 0), spine=(17, 0, 0), chest=(14, 0, 0), neck=(-10, 0, 0),
                head=(-20, 0, 4), armR=ik((0.040, 0.425, 0.262), (1, 0.05, 0.05), (-1, -0.15, 0.2), (0, 0, -1), "root"),
                armL=ik((-0.040, 0.390, 0.278), (-1, 0.05, 0.05), (1, -0.15, 0.2), (0, 0, -1), "root"),
                fingR=SOFT, fingL=SOFT, footR=(-0.006, 0, 0.060, -12, 0), footL=(0.006, 0, 0.035, 12, 0))

    def extra(t, ch):                       # little shivers, then a held-in giggle
        dur = 3.6
        shiver = 0.9 * S(t * 25 / dur * 1.0)
        g = math.exp(-((t - 2.75) / 0.28) ** 2)
        ch["chest"] = ch["chest"] @ rz(0.5 * shiver) @ rx(3.5 * g * S(t * 18 / dur))
        ch["head"] = ch["head"] @ rz(-0.7 * shiver)
        ch["root"].y += 0.008 * g * S(t * 18 / dur)

    return looped("hide_crouch", 3.6, [
        (0.00, dict(head=(-4, 0, 7), neck=(-6, 0, 0))),
        (0.80, dict(head=(-29, -20, -7), neck=(-14, -6, 0), chest=(10, -4, 0), root=V(-0.012, -0.385, -0.045))),
        (1.45, dict(head=(-30, -22, -9), neck=(-14, -6, 0), chest=(10, -4, 0), root=V(-0.012, -0.385, -0.045))),
        (2.00, dict(head=(-30, 22, 9), neck=(-14, 7, 0), chest=(11, 4, 0), root=V(0.012, -0.385, -0.045))),
        (2.55, dict(head=(6, 4, 8), neck=(-2, 0, 0), chest=(17, 0, 0), root=V(0, -0.420, -0.045))),     # ducks
        (3.10, dict(head=(1, -3, 5), neck=(-4, 0, 0), chest=(15, 0, 0), root=V(0, -0.410, -0.045))),
    ], base, breath=1.2, extra=extra)


def count_eyes_covered():
    def fn(t):
        beat = t % 1.0
        nod = math.sin(math.pi * min(1.0, beat / 0.36)) ** 2
        sway = S(t / 2.0)
        return pose(
            NEU,
            root=V(0.026 * sway, -0.016 - 0.022 * nod, 0),
            hips=(2, 4 * sway, -5.5 * sway), spine=(3, 0, 3.5 * sway), chest=(5 + 4 * nod, -3 * sway, 2 * sway),
            neck=(3 + 3 * nod, 0, 0), head=(6 + 10 * nod, 0, 7 * sway),
            fingR=(1.0, 0.6, 1.0, 0.6, 0.75), fingL=(1.0, 0.6, 1.0, 0.6, 0.75),
            footR=(0.014, 0, 0.045, 10, -20 * nod), footL=(-0.004, 0, -0.005, -6, 0), **EYES)

    return Clip("count_eyes_covered", 2.0, True, fn=fn, breath=0.5, lag=0.35)


def cry():
    DUR = 2.4

    def fn(t):
        def pulse(t0, w=0.085):
            d = (t - t0 + DUR / 2) % DUR - DUR / 2
            return math.exp(-(d / w) ** 2)

        sob = pulse(0.18) + pulse(0.46) + pulse(0.74) + 0.6 * pulse(2.05)
        inhale = math.sin(math.pi * min(1.0, max(0.0, (t - 1.05) / 0.85))) ** 2
        sway = S(t / DUR)
        rub = t * 6 / DUR

        def hand(side, ph):
            f = arm_r if side > 0 else arm_l
            return f((0.052 + 0.011 * C(rub + ph), 1.306 + 0.016 * S(rub + ph), 0.137), (0.75, -1.0, 0.2),
                     (-0.35, 1, -0.05), (0, 0, -1), "head")

        return pose(
            NEU,
            root=V(0.018 * sway, -0.038 - 0.014 * sob + 0.012 * inhale, 0),
            hips=(5, 3 * sway, -4 * sway), spine=(9 + 3 * sob - 5 * inhale, 0, 2 * sway),
            chest=(12 + 7 * sob - 10 * inhale, 0, -2 * sway), neck=(7 + 3 * sob - 5 * inhale, 0, 0),
            head=(16 + 6 * sob - 17 * inhale, 8 * sway, 9 + 3 * S(t / DUR + 0.25)),
            armR=hand(1, 0.0), armL=hand(-1, 0.45),
            fingR=(0.25, 0.15, 0.35, 0.2, 0.25), fingL=(0.25, 0.15, 0.35, 0.2, 0.25),
            footR=(-0.015, 0, 0.025, -15, 0), footL=(0.015, 0, -0.005, 15, 0))

    return Clip("cry", DUR, True, fn=fn, breath=0.0, lag=0.4)


def tired():
    def dangle(x, z):
        return both((x, 0.768, z), (1, 0.05, -0.6), (0.02, -1, 0.08), (-1, 0, 0), "hips")

    base = pose(NEU, root=V(0, -0.034, 0), hips=(5, 0, 0), spine=(13, 0, 0), chest=(12, 0, 0), neck=(7, 0, 0),
                head=(16, 0, 7), fingR=(0.5, 0.45, 0.6, 0.5, 0.4), fingL=(0.5, 0.45, 0.6, 0.5, 0.4),
                footR=(0.012, 0, 0.040, 6, 0), footL=(-0.012, 0, -0.015, -8, 0), **dangle(0.212, 0.135))
    return looped("tired", 4.4, [
        (0.00, dict()),
        (1.00, dict(chest=(5, 0, 0), spine=(8, 0, 0), head=(9, 0, 4), neck=(3, 0, 0), root=V(0.008, -0.018, 0),
                    **dangle(0.224, 0.105))),
        (2.00, dict(chest=(17, 2, 2), spine=(16, 0, 2), head=(25, 4, 11), root=V(0.028, -0.052, 0), **dangle(0.205, 0.175))),
        (2.85, dict(chest=(19, 2, 3), spine=(17, 0, 2), neck=(12, 0, 0), head=(36, 6, 15), root=V(0.030, -0.056, 0),
                    **dangle(0.208, 0.160))),
        (3.20, dict(chest=(4, -2, 0), spine=(8, 0, 0), neck=(0, 0, 0), head=(0, -3, -3), root=V(-0.004, -0.022, 0),
                    **dangle(0.228, 0.100))),                                       # catches herself nodding off
        (3.70, dict(chest=(11, -2, -1), head=(17, -4, 1), root=V(-0.022, -0.036, 0), **dangle(0.214, 0.145))),
    ], base, breath=0.6)


# ================================================================================================ gestures
def wave():
    def hi(x, a, y=1.405):
        return arm_r((x + 0.045, y - 0.025, 0.125), (1.0, -0.9, -0.15), (math.sin(math.radians(a)), math.cos(math.radians(a)), 0),
                     (0, 0, 1))

    up = dict(fingR=OPEN, armL=BACK_L)
    keys = [
        (0.00, {}),
        (0.22, dict(root=V(0.0, -0.048, 0), chest=(7, 6, 0), head=(9, 0, 0), armR=arm_r((0.235, 0.82, -0.05), (1, 0, -0.6),
                    (0, -1, -0.2), (-1, 0, 0)), armL=BACK_L)),
        (0.52, dict(root=V(-0.030, 0.0, 0), hips=(0, -3, 6), chest=(-6, -5, -6), head=(-6, 4, 13), armR=hi(0.335, 6, 1.43),
                    footR=(0.02, 0, 0.0, 6, 22), **up)),
    ]
    for i, t in enumerate((0.72, 0.94, 1.16, 1.38, 1.60, 1.82)):
        out = i % 2 == 0
        keys.append((t, dict(
            root=V(-0.042 if out else -0.012, -0.004 if out else -0.026, 0), hips=(0, -3, 8 if out else 2),
            spine=(0, 0, -3 if out else 2), chest=(-5, -4, -8 if out else -1), head=(-5, 5, 15 if out else 6),
            armR=hi(0.410, 30) if out else hi(0.262, -22), footR=(0.02, 0, 0.0, 6, 24 if out else 12), **up)))
    keys += [
        (2.08, dict(root=V(-0.025, -0.012, 0), hips=(0, -2, 4), chest=(-3, -2, -3), head=(1, 2, 12), armR=hi(0.335, 4, 1.39),
                    **up)),
        (2.42, dict(armR=arm_r((0.33, 1.02, 0.12), (1, -0.6, -0.4), (0.3, -0.6, 0.6), (-0.6, 0, 0.8)), fingR=SOFT)),
        (2.90, {}),
    ]
    return keyed("wave", 2.9, keys)


def clap():
    def hands(x, y=1.135, z=0.218):
        return both((x, y, z), (0.95, -0.85, -0.2), (-0.18, 0.55, 0.82), (-1, 0, 0))

    keys = [(0.00, {}),
            (0.28, dict(root=V(0, -0.050, 0), chest=(8, 0, 0), head=(9, 0, 0), fingR=OPEN, fingL=OPEN,
                        **hands(0.150, 1.10, 0.18)))]
    t = 0.44
    for i in range(4):
        tilt = 11 if i % 2 == 0 else -9
        keys.append((t, dict(root=V(0.008 * (-1) ** i, 0.006, 0), chest=(-4, 0, -tilt * 0.3), head=(-6, 0, tilt),
                             footR=(0, 0, 0.022, -5, 18), footL=(0, 0, -0.012, -9, 18), fingR=OPEN, fingL=OPEN,
                             **hands(0.019))))
        keys.append((t + 0.13, dict(root=V(0, -0.040, 0), chest=(2, 0, 0), head=(0, 0, tilt * 0.6), fingR=OPEN,
                                    fingL=OPEN, **hands(0.098, 1.12))))
        t += 0.27
    keys += [
        (1.62, dict(root=V(0.020, -0.012, 0), hips=(0, 6, -5), chest=(-5, 4, 3), head=(-4, -6, 14), fingR=SOFT,
                    fingL=SOFT, **both((0.028, 1.175, 0.175), (1, -1, -0.2), (-0.5, 0.85, 0.2), (-1, 0, -0.2)))),
        (1.95, dict(root=V(0.022, -0.018, 0), hips=(0, 7, -5), chest=(-4, 5, 3), head=(-2, -7, 15), fingR=SOFT,
                    fingL=SOFT, **both((0.028, 1.165, 0.170), (1, -1, -0.2), (-0.5, 0.85, 0.2), (-1, 0, -0.2)))),
        (2.45, {}),
    ]
    return keyed("clap", 2.45, keys, lag=0.55)


def blush():
    def sway(turn, tilt, x, head_fwd=13):
        return dict(root=V(x, -0.040, -0.012), hips=(3, turn * 0.5, -tilt * 0.3), spine=(5, turn * 0.4, tilt * 0.25),
                    chest=(5, turn * 0.7, tilt * 0.3), head=(head_fwd, -turn * 0.5, tilt), fingR=SOFT, fingL=SOFT,
                    footL=(0.030, 0, -0.085, 16, 42), footR=(0.0, 0, 0.025, -12, 0), **CHEEKS)

    return keyed("blush", 2.9, [
        (0.00, {}),
        (0.22, dict(root=V(0, 0.000, -0.012), chest=(-8, 0, 0), head=(-7, 0, 0), fingR=OPEN, fingL=OPEN,
                    **both((0.190, 1.00, 0.170), (1, -0.6, -0.3), (-0.3, 0.3, 0.9), (-0.8, 0, -0.2)))),
        (0.60, sway(10, 11, 0.020, 16)),
        (0.95, sway(-17, -12, -0.028)),
        (1.35, sway(17, 13, 0.028)),
        (1.75, sway(-13, -11, -0.022)),
        (2.20, sway(2, 9, 0.004, 18)),
        (2.90, {}),
    ])


def stomp():
    def fists(x, y, z, fd=(0, -1, 0.2), pole=(1, 0, -0.6)):
        return dict(both((x, y, z), pole, fd, (-1, 0, 0)), fingR=FIST, fingL=FIST)

    up = fists(0.155, 1.120, 0.170, (-0.2, 0.5, 0.85), (1, -0.7, -0.3))
    down = fists(0.245, 0.785, -0.075, (0.08, -1, -0.18), (1, 0.15, -0.5))
    lifted = (0.030, 0.285, 0.105, 6, 8)
    planted = (0.040, 0, 0.075, 10, 0)
    return keyed("stomp", 2.0, [
        (0.00, {}),
        (0.14, dict(root=V(-0.020, -0.050, 0), chest=(7, 0, 0), head=(8, 0, 0), **fists(0.23, 0.86, 0.06))),
        (0.40, dict(root=V(-0.048, 0.004, -0.010), hips=(-5, -6, 7), chest=(-10, 6, -5), head=(-11, -3, -4),
                    footR=lifted, **up)),
        (0.47, dict(root=V(-0.048, 0.008, -0.010), hips=(-5, -7, 7), chest=(-11, 7, -5), head=(-13, -3, -5),
                    footR=(0.030, 0.310, 0.100, 6, 4), **up)),
        (0.58, dict(root=V(0.014, -0.090, 0.022), hips=(8, 5, -3), spine=(8, 0, 0), chest=(14, -4, 2), head=(13, 0, 3),
                    footR=planted, **down)),
        (0.74, dict(root=V(0.012, -0.040, 0.016), hips=(5, 4, -2), spine=(5, 0, 0), chest=(7, -3, 1), head=(3, -6, -2),
                    footR=planted, **down)),
        (0.95, dict(root=V(0.012, -0.062, 0.016), chest=(10, 0, 0), spine=(6, 0, 0), head=(9, 10, 7), footR=planted, **down)),
        (1.20, dict(root=V(0.008, -0.042, 0.014), chest=(3, 6, 0), head=(-4, -20, -8), footR=planted, **down)),
        (1.50, dict(root=V(0.008, -0.044, 0.012), chest=(3, 6, 0), head=(-3, -19, -8), footR=planted, **down)),
        (2.00, {}),
    ], lag=0.55)


def cross_arms():
    crossed = dict(armR=arm_r((-0.078, 1.082, 0.152), (1, -0.8, 0.15), (-1, 0.12, -0.3), (0, 0, -1)),
                   armL=arm_l((-0.078, 1.038, 0.176), (1, -0.8, 0.15), (-1, 0.2, -0.25), (0, 0, -1)),
                   fingR=(0.55, 0.3, 0.65, 0.35, 0.3), fingL=(0.55, 0.3, 0.65, 0.35, 0.3))
    huff = dict(root=V(0.040, -0.020, -0.008), hips=(-2, 7, -8), spine=(-2, 3, 6), chest=(-6, 4, 3), neck=(-3, -9, 0),
                head=(-11, -30, -7), footR=(0.035, 0, 0.070, 16, 0), footL=(-0.008, 0, -0.018, -8, 0))
    tap = lambda up: (0.035, 0, 0.070, 16, -22 if up else 0)
    return keyed("cross_arms", 3.2, [
        (0.00, {}),
        (0.22, dict(root=V(0, -0.048, 0), chest=(8, 0, 0), head=(10, 4, 0),
                    **both((0.270, 0.97, 0.15), (1, -0.4, -0.4), (-0.2, -0.3, 0.9), (-1, 0, -0.3)))),
        (0.55, dict(huff, chest=(-9, 6, 4), head=(-15, -37, -9), **crossed)),
        (0.80, dict(huff, **crossed)),
        (1.20, dict(huff, footR=tap(True), **crossed)),
        (1.38, dict(huff, footR=tap(False), **crossed)),
        (1.56, dict(huff, footR=tap(True), **crossed)),
        (1.74, dict(huff, footR=tap(False), **crossed)),
        (2.15, dict(huff, head=(-3, -8, -3), neck=(0, -2, 0), **crossed)),          # one eye back at them
        (2.55, dict(huff, head=(-10, -31, -8), **crossed)),
        (3.20, {}),
    ])


def head_tilt():
    think = dict(armR=arm_r((0.056, 1.180, 0.138), (0.75, -1, 0), (-0.5, 0.86, -0.12), (-0.5, 0, -0.86), "head"),
                 armL=arm_l((-0.055, 1.015, 0.150), (1, -0.6, -0.2), (-1, 0.05, 0.1), (0, 1, 0)),
                 fingR=(0.05, 0.1, 0.9, 0.7, 0.4), fingL=RELAX)
    lean = dict(root=V(0.012, -0.040, -0.035), hips=(12, 4, -4), spine=(8, 0, 4), chest=(6, -4, 6), neck=(-6, -3, 6),
                head=(-10, -6, 19), footL=(0.0, 0, -0.060, -9, 24))
    return keyed("head_tilt", 2.1, [
        (0.00, {}),
        (0.18, dict(root=V(-0.010, -0.010, 0), chest=(-3, 0, -3), head=(1, 2, -8))),
        (0.55, dict(lean, neck=(-7, -4, 8), head=(-13, -8, 24), **think)),
        (0.78, dict(lean, **think)),
        (1.55, dict(lean, head=(-8, -4, 20), **think)),
        (2.10, {}),
    ])


def giggle():
    mouth = dict(armR=arm_r((0.050, 1.243, 0.140), (0.9, -1, 0.1), (-0.85, 0.52, -0.05), (0, 0, -1), "head"),
                 armL=arm_l((0.038, 0.985, 0.148), (1, -0.4, -0.25), (-1, 0, -0.1), (0, 0, -1)),
                 fingR=(0.7, 0.35, 0.8, 0.4, 0.5), fingL=SOFT)

    def g(t_, up):
        return (t_, dict(root=V(0.014, -0.030 if up else -0.052, 0), hips=(3, 5, -5), spine=(5 if up else 9, 0, 3),
                         chest=(3 if up else 11, 4, 4), head=(3 if up else 11, -5, 13 if up else 9),
                         footL=(0.0, 0, -0.012, 8, 0), footR=(0.0, 0, 0.022, -12, 0), **mouth))

    keys = [(0.00, {}), (0.14, dict(chest=(-5, 0, 0), head=(-6, 0, 2)))]
    keys += [g(0.40, True), g(0.53, False), g(0.66, True), g(0.79, False), g(0.92, True), g(1.05, False), g(1.18, True),
             g(1.31, False), g(1.52, True)]
    keys += [(2.10, {})]
    return keyed("giggle", 2.1, keys, lag=0.35)


def beckon():
    reach = arm_r((0.255, 1.230, 0.320), (0.9, -1, -0.1), (0.0, 0.12, 1), (0, 1, 0.05))
    pull = arm_r((0.190, 1.330, 0.175), (0.9, -1, -0.1), (-0.05, 0.65, 0.75), (0, 0.75, -0.65))
    lean = dict(root=V(0.010, -0.050, 0.020), hips=(7, -4, -3), spine=(6, 0, 3), chest=(5, -8, 3), neck=(-4, 3, 0),
                head=(-7, 7, 12), armL=BACK_L, footR=(0.0, 0, 0.075, -4, 0))
    opened = dict(lean, armR=reach, fingR=OPEN)
    curled = dict(lean, armR=pull, fingR=(0.15, 0.2, 0.2, 0.2, 0.5), head=(-4, 6, 15), chest=(2, -5, 3),
                  root=V(0.008, -0.040, 0.004))
    return keyed("beckon", 2.6, [
        (0.00, {}),
        (0.42, opened), (0.68, curled), (0.92, opened), (1.18, curled), (1.42, opened), (1.68, curled),
        (1.98, curled),
        (2.60, {}),
    ], lag=0.6)


def offer_two_fists():
    def fists(yr, yl, z=0.362, x=0.108):
        return dict(armR=arm_r((x, yr, z), (0.95, -0.75, -0.1), (0, -0.08, 1), (0, -1, 0)),
                    armL=arm_l((x, yl, z), (0.95, -0.75, -0.1), (0, -0.08, 1), (0, -1, 0)), fingR=FIST, fingL=FIST)

    lean = dict(root=V(0, -0.048, -0.022), hips=(12, 0, 0), spine=(7, 0, 0), chest=(5, 0, 0), neck=(-7, 0, 0),
                head=(-12, 0, 8), footL=(0, 0, -0.045, -9, 0))
    keys = [
        (0.00, {}),
        (0.34, dict(root=V(0, -0.006, -0.010), chest=(-7, 0, 0), head=(-5, 0, -4), armR=BACK_R, armL=BACK_L,
                    fingR=FIST, fingL=FIST)),
        (0.60, dict(armR=BACK_R, armL=BACK_L, fingR=FIST, fingL=FIST, chest=(-4, 6, 0), head=(2, -4, 8),
                    root=V(0.02, -0.02, 0))),                                             # shuffles the prize
        (0.82, dict(armR=BACK_R, armL=BACK_L, fingR=FIST, fingL=FIST, chest=(-4, -6, 0), head=(2, 4, -8),
                    root=V(-0.02, -0.02, 0))),
        (1.14, dict(lean, **fists(1.055, 1.055, 0.385))),
        (1.36, dict(lean, **fists(1.015, 1.015))),
        (1.70, dict(lean, head=(-10, 7, -9), chest=(5, 4, -2), **fists(1.062, 0.990))),
        (2.10, dict(lean, head=(-10, -7, 11), chest=(5, -4, 2), **fists(0.990, 1.062))),
        (2.50, dict(lean, head=(-10, 6, -7), chest=(5, 3, -1), **fists(1.050, 1.000))),
        (2.90, dict(lean, head=(-13, 0, 9), **fists(1.018, 1.018))),
        (3.70, dict(lean, head=(-12, 0, 11), **fists(1.020, 1.020))),
        (4.30, {}),
    ]
    return keyed("offer_two_fists", 4.3, keys, lag=0.7)


def point():
    out = arm_r((0.140, 1.205, 0.425), (0.8, -1, 0), (-0.02, 0.04, 1), (-1, -0.4, 0), "root")
    over = arm_r((0.140, 1.245, 0.420), (0.8, -1, 0), (-0.02, 0.18, 1), (-1, -0.4, 0), "root")
    aim = dict(root=V(0.015, -0.055, 0.035), hips=(6, -9, -3), spine=(4, -5, 2), chest=(3, -12, 2), neck=(0, 9, 0),
               head=(0, 17, 7), armL=HIP_L, fingR=POINT, fingL=SOFT, footR=(0.012, 0, 0.130, -3, 0),
               footL=(-0.015, 0, -0.055, -12, 0))
    return keyed("point", 2.0, [
        (0.00, {}),
        (0.24, dict(root=V(-0.020, -0.030, -0.030), hips=(-3, 12, 3), chest=(-6, 17, -3), head=(3, -20, -3),
                    armR=arm_r((0.150, 1.150, 0.070), (1, -0.5, -0.6), (-0.3, 0.5, 0.8), (-1, 0, 0)), armL=HIP_L,
                    fingR=POINT)),
        (0.44, dict(aim, armR=over, chest=(6, -16, 2), head=(3, 20, 8))),
        (0.60, dict(aim, armR=out)),
        (0.95, dict(aim, armR=out, head=(-2, 16, 9))),
        (1.10, dict(aim, armR=over, chest=(6, -14, 2), head=(5, 17, 6))),          # jabs
        (1.28, dict(aim, armR=out)),
        (1.55, dict(aim, armR=out)),
        (2.00, {}),
    ], lag=0.55)


def gasp():
    hands = dict(both((0.058, 1.228, 0.140), (0.85, -1, 0.05), (-0.42, 0.9, -0.1), (0, 0, -1), "head"),
                 fingR=(0.9, 0.45, 0.95, 0.5, 0.8), fingL=(0.9, 0.45, 0.95, 0.5, 0.8))
    back = dict(root=V(-0.010, -0.040, -0.062), hips=(-4, 0, 0), spine=(-7, 0, 0), chest=(-10, 0, -2), neck=(-4, 0, 0),
                head=(-6, 0, -7), footR=(0.012, 0, -0.140, -4, 16), footL=(-0.012, 0, -0.010, -9, 0))
    keys = [
        (0.00, {}),
        (0.10, dict(root=V(0, -0.052, 0), chest=(9, 0, 0), head=(10, 0, 0))),
        (0.30, dict(back, root=V(-0.010, 0.000, -0.070), chest=(-16, 0, -2), head=(-13, 0, -7),
                    footR=(0.012, 0.085, -0.110, -4, 26), **hands)),
        (0.48, dict(back, chest=(-12, 0, -2), head=(-8, 0, -7), **hands)),
        (0.75, dict(back, **hands)),
        (1.35, dict(back, chest=(-6, 3, -2), head=(3, -4, -5), **hands)),
        (2.00, {}),
    ]

    def extra(t, ch):
        k = math.exp(-((t - 0.85) / 0.35) ** 2)
        ch["head"] = ch["head"] @ rz(2.0 * k * S(t * 9))
        ch["upR"] = rz(1.4 * k * S(t * 10)) @ ch["upR"]
        ch["upL"] = rz(-1.4 * k * S(t * 10)) @ ch["upL"]

    return keyed("gasp", 2.0, keys, lag=0.45, extra=extra)


def swing_knife():
    rest_dir, rest_edge = (0.52, 0.73, -0.45), (0.83, -0.56, 0.0)

    def hold(g, kdir, edge, pole=(0.8, -0.6, -0.3)):
        return grip(g, kdir, edge, pole)

    wind = dict(root=V(0.050, -0.070, -0.030), hips=(0, 22, 2), spine=(-3, 14, 3), chest=(-6, 22, 4), neck=(0, -18, 0),
                head=(6, -32, -6), footL=(-0.035, 0, 0.130, -14, 0), footR=(0.045, 0, -0.085, 24, 0), fingL=FIST,
                fingR=FIST, two=1.0)
    feet = dict(footL=(-0.035, 0, 0.130, -14, 0), footR=(0.045, 0, -0.085, 24, 14), fingL=FIST, fingR=FIST, two=1.0)
    keys = [
        (0.00, dict(armR=hold((0.300, 0.745, 0.075), rest_dir, rest_edge, (1, 0, -0.5)), fingR=FIST)),
        (0.18, dict(armR=hold((0.250, 0.985, 0.155), (0.30, 0.92, -0.26), (0.92, -0.2, 0.34)), root=V(0.030, -0.050, 0),
                    chest=(0, 12, 0), head=(4, -10, 0), fingL=FIST, fingR=FIST, two=1.0)),
        (0.37, dict(wind, armR=hold((0.245, 1.170, 0.000), (0.50, 0.42, -0.76), (0.82, -0.05, 0.55)))),
        (0.43, dict(wind, chest=(-7, 27, 4), hips=(0, 25, 2), head=(7, -38, -7),
                    armR=hold((0.255, 1.180, -0.025), (0.55, 0.36, -0.75), (0.80, -0.05, 0.60)))),
        (0.53, dict(feet, root=V(-0.020, -0.085, 0.060), hips=(8, -8, 0), spine=(7, -9, 0), chest=(7, -14, -2),
                    neck=(0, 9, 0), head=(2, 14, 3), armR=hold((0.045, 1.040, 0.385), (0.08, 0.04, 1.0), (-1, 0, 0.08),
                                                               (1, -0.6, 0)))),
        (0.65, dict(feet, root=V(-0.055, -0.090, 0.050), hips=(7, -28, -2), spine=(5, -19, -2), chest=(5, -31, -3),
                    neck=(0, 22, 0), head=(3, 36, 5), armR=hold((-0.195, 1.020, 0.250), (-0.93, 0.08, 0.35),
                                                                (-0.35, 0, -0.94), (0.7, -0.8, 0.2)))),
        (0.80, dict(feet, root=V(-0.062, -0.076, 0.030), hips=(5, -32, -2), spine=(3, -21, -2), chest=(3, -36, -4),
                    neck=(0, 25, 0), head=(0, 42, 8), armR=hold((-0.215, 1.075, 0.130), (-0.72, 0.28, -0.63),
                                                                (0.65, 0, -0.76), (0.6, -0.9, 0.2)))),
        (1.05, dict(feet, root=V(-0.055, -0.070, 0.028), hips=(5, -28, -2), spine=(3, -18, -2), chest=(4, -31, -3),
                    neck=(0, 22, 0), head=(5, 37, 10), armR=hold((-0.200, 1.045, 0.150), (-0.74, 0.22, -0.63),
                                                                 (0.65, 0, -0.76), (0.6, -0.9, 0.2)))),
        (1.20, dict(armR=hold((0.020, 1.020, 0.240), (-0.35, 0.93, -0.12), (0.93, 0.35, 0.0)), root=V(-0.025, -0.055, 0.010),
                    chest=(3, -14, -2), head=(5, 18, 6), fingR=FIST, fingL=FIST, two=0.7)),
        (1.36, dict(armR=hold((0.190, 0.880, 0.200), (0.28, 0.95, -0.08), (0.92, -0.25, 0.25)), root=V(0, -0.050, 0),
                    chest=(5, -4, 0), head=(4, 6, 4), fingR=FIST)),
        (1.66, dict(armR=hold((0.300, 0.745, 0.075), rest_dir, rest_edge, (1, 0, -0.5)), fingR=FIST)),
    ]
    return keyed("swing_knife", 1.66, keys, lag=0.22, look="snapped")


def backhug():
    wide = dict(both((0.400, 1.150, 0.110), (0.6, -1, -0.5), (0.7, 0.05, 0.7), (-0.6, 0, 0.8)), fingR=OPEN, fingL=OPEN)
    wrap = dict(armR=arm_r((-0.048, 1.062, 0.338), (1, -0.35, 0.05), (-1, 0, 0.12), (0, 0, -1)),
                armL=arm_l((-0.052, 0.995, 0.362), (1, -0.35, 0.05), (-1, 0, 0.12), (0, 0, -1)),
                fingR=(0.6, 0.35, 0.7, 0.4, 0.5), fingL=(0.6, 0.35, 0.7, 0.4, 0.5))

    def cling(x, turn, tilt, sq=0.0):
        return dict(root=V(x, -0.060 - sq * 0.5, 0.055), hips=(6, turn * 0.4, -x * 90), spine=(8 + sq * 60, turn * 0.3, x * 70),
                    chest=(7 + sq * 80, turn, tilt * 0.3), neck=(-2, 4, tilt * 0.35), head=(0, 12 + turn, tilt),
                    footR=(0.0, 0, 0.180, -6, 0), footL=(-0.010, 0, -0.050, -10, 20), **wrap)

    return keyed("backhug", 3.6, [
        (0.00, {}),
        (0.38, dict(root=V(0, -0.040, -0.035), chest=(-10, 0, 0), head=(-8, 0, -5), **wide)),
        (0.60, dict(root=V(0, -0.045, 0.010), chest=(0, 0, 0), head=(-3, 0, 4), footR=(0.0, 0.075, 0.090, -6, 6), **wide)),
        (0.92, cling(0.000, 0, 18, 0.06)),
        (1.35, cling(0.032, 6, 25)),
        (1.85, cling(-0.030, -6, 14, 0.05)),
        (2.35, cling(0.030, 6, 26)),
        (2.85, cling(0.000, 0, 20, 0.07)),
        (3.60, {}),
    ])


def celebrate():
    vee = dict(both((0.355, 1.475, 0.075), (1, -0.35, -0.25), (0.45, 0.9, 0), (0, 0, 1)), fingR=OPEN, fingL=OPEN)
    low = dict(both((0.215, 0.960, 0.110), (1, -0.5, -0.4), (-0.1, -0.3, 0.9), (-1, 0, 0)), fingR=FIST, fingL=FIST)
    pull = dict(both((0.245, 1.175, 0.140), (1, -0.9, -0.2), (-0.1, 0.9, 0.3), (-1, 0, 0)), fingR=FIST, fingL=FIST)
    air = lambda y, z, p: (0.0, y, z, 0, p)
    return keyed("celebrate", 2.9, [
        (0.00, {}),
        (0.24, dict(root=V(0, -0.130, -0.020), hips=(14, 0, 0), chest=(10, 0, 0), head=(8, 0, 0), **low)),
        (0.48, dict(root=V(0, 0.170, 0), chest=(-10, 0, 0), head=(-12, 0, 6), footR=air(0.200, -0.170, 55),
                    footL=air(0.200, -0.170, 55), **vee)),
        (0.74, dict(root=V(0, -0.095, 0), hips=(8, 0, 0), chest=(6, 0, 0), head=(2, 0, 3), **pull)),
        (1.02, dict(root=V(-0.02, 0.135, 0), hips=(0, -8, 5), chest=(-10, 8, -6), head=(-10, -5, 13),
                    footR=air(0.135, 0.010, 30), footL=air(0.270, -0.230, 65), **vee)),
        (1.30, dict(root=V(0, -0.080, 0), chest=(5, 0, 0), head=(0, 0, 0), **pull)),
        (1.55, dict(root=V(0.035, -0.010, 0), hips=(0, 8, -7), chest=(-8, -5, 6), head=(-6, 5, -13), **vee)),
        (1.85, dict(root=V(-0.035, -0.030, 0), hips=(0, -8, 7), chest=(-8, 5, -6), head=(-6, -5, 13), **vee)),
        (2.15, dict(root=V(0.020, -0.015, 0), hips=(0, 5, -4), chest=(-7, -3, 4), head=(-5, 3, -8), **vee)),
        (2.90, {}),
    ], lag=0.55)


def shush():
    lips = arm_r((0.012, 1.210, 0.158), (0.65, -1, 0.1), (-0.15, 1, -0.32), (-1, 0, -0.2), "head")
    lean = dict(root=V(0.012, -0.050, 0.012), hips=(9, 5, -4), spine=(6, 0, 3), chest=(5, -6, 4), neck=(-4, 0, 3),
                head=(-7, 4, 14), armR=lips, armL=BACK_L, fingR=POINT, fingL=SOFT, footL=(0.01, 0, -0.085, 8, 36))
    return keyed("shush", 2.4, [
        (0.00, {}),
        (0.22, dict(root=V(-0.008, -0.010, -0.018), chest=(-7, 3, 0), head=(-5, -3, -5), armL=BACK_L, fingR=POINT,
                    armR=arm_r((0.150, 1.060, 0.160), (1, -0.7, -0.3), (-0.3, 0.8, 0.4), (-1, 0, -0.1)))),
        (0.56, dict(lean, root=V(0.012, -0.056, 0.022), head=(-9, 5, 17))),
        (0.80, lean),
        (1.10, dict(lean, root=V(0.012, -0.062, 0.028), chest=(8, -6, 4), head=(-4, 4, 15))),      # shhh
        (1.35, lean),
        (1.75, dict(lean, head=(-7, -3, 11))),
        (2.40, {}),
    ])


# ================================================================================================ mimes
def mime_heavy():
    def hold(x, y, z, pole=(1, -0.3, -0.4), fd=(-0.35, -0.2, 0.9)):
        return dict(both((x, y, z), pole, fd, (-1, 0.15, 0), "root"), fingR=(0.45, 0.2, 0.5, 0.25, 0.5),
                    fingL=(0.45, 0.2, 0.5, 0.25, 0.5))

    wideR, wideL = (0.050, 0, 0.020, 14, 0), (-0.050, 0, -0.015, -14, 0)
    feet = dict(footR=wideR, footL=wideL)
    keys = [
        (0.00, {}),
        (0.28, dict(root=V(0, -0.040, 0), chest=(-4, 0, 0), head=(2, 0, 0), **feet,
                    **both((0.300, 0.95, 0.20), (1, -0.3, -0.4), (-0.3, -0.4, 0.8), (-1, 0, 0)))),
        (0.65, dict(root=V(0, -0.300, -0.070), hips=(32, 0, 0), spine=(14, 0, 0), chest=(10, 0, 0), neck=(-8, 0, 0),
                    head=(-10, 0, 0), **feet, **hold(0.185, 0.480, 0.305))),
        (0.95, dict(root=V(0, -0.320, -0.075), hips=(34, 0, 0), spine=(15, 0, 0), chest=(11, 0, 0), head=(-4, 0, 0),
                    **feet, **hold(0.160, 0.460, 0.305))),                              # grips it
        (1.40, dict(root=V(0.012, -0.235, -0.085), hips=(20, 0, 0), spine=(4, 0, 0), chest=(-4, 0, 0), head=(-12, 0, 4),
                    **feet, **hold(0.160, 0.600, 0.310))),                              # strains
        (1.95, dict(root=V(-0.015, -0.110, -0.055), hips=(-2, 0, 0), spine=(-9, 0, 0), chest=(-13, 0, 0),
                    neck=(5, 0, 0), head=(10, 0, -5), **feet, **hold(0.155, 0.860, 0.295))),
        (2.30, dict(root=V(0.075, -0.085, -0.040), hips=(-3, 8, -8), spine=(-9, 0, 7), chest=(-12, 5, 8), head=(6, -8, -8),
                    footR=(0.090, 0, 0.020, 16, 0), footL=(-0.030, 0.070, -0.010, -14, 10),
                    **hold(0.160, 0.870, 0.290))),                                      # staggers
        (2.70, dict(root=V(-0.070, -0.100, -0.040), hips=(-3, -8, 8), spine=(-8, 0, -7), chest=(-11, -5, -8),
                    head=(6, 8, 8), footR=(0.050, 0.070, 0.020, 14, 10), footL=(-0.100, 0, -0.015, -18, 0),
                    **hold(0.160, 0.850, 0.290))),
        (3.05, dict(root=V(0, -0.230, -0.050), hips=(24, 0, 0), spine=(10, 0, 0), chest=(9, 0, 0), head=(12, 0, 0),
                    **feet, **hold(0.205, 0.560, 0.300, fd=(-0.1, -0.8, 0.6)))),        # thud
        (3.45, dict(root=V(0.015, -0.050, 0), hips=(0, 4, -4), chest=(-7, 0, 3), head=(-13, 6, 9), armL=HIP_L,
                    armR=arm_r((0.075, 1.420, 0.150), (1, -0.5, 0), (-1, 0.15, 0), (0, 0, 1), "head"), fingR=SOFT, **feet)),
        (3.80, dict(root=V(-0.012, -0.045, 0), hips=(0, -3, 4), chest=(-5, 0, -2), head=(-9, -5, -4), armL=HIP_L,
                    armR=arm_r((-0.050, 1.430, 0.150), (1, -0.5, 0), (-1, 0.0, -0.1), (0, 0, 1), "head"), fingR=SOFT,
                    **feet)),                                                           # wipes her brow
        (4.40, {}),
    ]

    def extra(t, ch):
        k = smooth((t - 0.95) / 0.3) * (1 - smooth((t - 2.75) / 0.25))
        ch["chest"] = ch["chest"] @ rz(1.1 * k * S(t * 9))
        ch["upR"] = rz(1.8 * k * S(t * 11)) @ ch["upR"]
        ch["upL"] = rz(-1.8 * k * S(t * 11 + 0.3)) @ ch["upL"]
        ch["head"] = ch["head"] @ rz(-1.3 * k * S(t * 9 + 0.2))

    return keyed("mime_heavy", 4.4, keys, lag=0.45, extra=extra)


def mime_fragile():
    def cradle(y, z, x=0.052, sp="chest"):
        return dict(both((x, y, z), (1, -0.6, -0.3), (-0.35, 0.05, 0.93), (-0.45, 1, 0), sp), fingR=CUP, fingL=CUP)

    tip = dict(footR=(0.0, 0, 0.030, -6, 26), footL=(0.0, 0, -0.020, -6, 26))
    bend = dict(root=V(0, -0.075, -0.015), hips=(9, 0, 0), spine=(7, 0, 0), chest=(6, 0, 0), neck=(7, 0, 0),
                head=(17, 0, 6))
    keys = [
        (0.00, {}),
        (0.45, dict(bend, **cradle(1.070, 0.255))),
        (0.95, dict(bend, root=V(0.028, -0.055, -0.010), head=(19, -5, 9), footR=(0.0, 0.070, 0.090, -4, 30),
                    footL=(0.0, 0, -0.050, -6, 26), **cradle(1.078, 0.262))),            # tiptoe
        (1.45, dict(bend, root=V(-0.028, -0.078, -0.010), head=(16, 6, -4), footR=(0.0, 0, 0.085, -4, 26),
                    footL=(0.0, 0.070, 0.020, -6, 30), **cradle(1.066, 0.258))),
        (1.95, dict(bend, head=(20, -4, 8), **tip, **cradle(1.074, 0.260))),
        (2.14, dict(root=V(0, -0.195, 0.025), hips=(20, 0, 0), spine=(14, 0, 0), chest=(14, 0, 0), neck=(6, 0, 0),
                    head=(14, 0, -6), **tip, **cradle(0.840, 0.325, 0.070))),             # oh no -
        (2.34, dict(root=V(0, -0.165, 0.020), hips=(16, 0, 0), spine=(10, 0, 0), chest=(10, 0, 0), head=(16, 0, 0),
                    **cradle(0.905, 0.315))),                                             # - caught it
        (2.80, dict(bend, root=V(0, -0.075, -0.015), head=(13, 0, 3), **cradle(1.070, 0.245))),
        (3.30, dict(root=V(0.014, -0.028, 0), chest=(-6, 0, 0), head=(-6, 0, 11), **cradle(1.110, 0.215))),
        (3.90, {}),
    ]

    def extra(t, ch):
        k = smooth((t - 0.4) / 0.3) * (1 - smooth((t - 2.9) / 0.3))
        ch["upR"] = rz(0.7 * k * S(t * 12)) @ ch["upR"]
        ch["upL"] = rz(-0.7 * k * S(t * 12)) @ ch["upL"]

    return keyed("mime_fragile", 3.9, keys, lag=0.45, extra=extra)


def mime_monster():
    def claws(x, y, z, fd=(0.12, 0.75, 0.65), pn=(-0.15, -0.55, 0.85)):
        return (x, y, z), (1, -0.8, -0.3), fd, pn

    def two(r, l):
        return dict(armR=arm_r(*r), armL=arm_l(*l), fingR=CLAW, fingL=CLAW)

    high = claws(0.255, 1.340, 0.215)
    low = claws(0.150, 1.085, 0.340, (0.0, 0.15, 1), (0, -1, 0.2))
    prowl = dict(root=V(0, -0.110, 0.025), hips=(8, 0, 0), spine=(8, 0, 0), neck=(-8, 0, 0), footR=(0.055, 0, 0.130, 12, 0),
                 footL=(-0.055, 0, -0.045, -16, 0))
    keys = [
        (0.00, {}),
        (0.34, dict(root=V(0, -0.150, -0.030), hips=(12, 0, 0), spine=(14, 0, 0), chest=(15, 0, 0), head=(18, 0, 0),
                    **two(claws(0.085, 1.050, 0.170), claws(0.085, 1.050, 0.170)))),
        (0.62, dict(root=V(0, -0.040, 0.055), hips=(2, 0, 0), spine=(-4, 0, 0), chest=(-8, 0, 0), head=(-18, 0, 9),
                    footR=(0.055, 0.090, 0.100, 12, 0), footL=(-0.055, 0, -0.045, -16, 0), **two(high, high))),
        (0.82, dict(prowl, chest=(11, 0, 0), head=(-12, 0, 8), **two(high, high))),                    # RAWR
        (1.20, dict(prowl, root=V(0.055, -0.100, 0.025), chest=(10, -15, 7), head=(-10, 12, 12), **two(low, high))),
        (1.60, dict(prowl, root=V(-0.055, -0.100, 0.025), chest=(10, 15, -7), head=(-10, -12, -12), **two(high, low))),
        (2.00, dict(prowl, root=V(0.045, -0.100, 0.025), chest=(10, -12, 6), head=(-10, 10, 11), **two(low, high))),
        (2.45, dict(root=V(0, -0.030, 0), chest=(-6, 0, 0), head=(-4, 0, 14), **two(high, high))),
        (3.20, {}),
    ]

    def extra(t, ch):
        k = math.exp(-((t - 0.98) / 0.22) ** 2)
        ch["head"] = ch["head"] @ rz(5 * k * S(t * 8))
        ch["chest"] = ch["chest"] @ rz(2 * k * S(t * 8 + 0.3))

    return keyed("mime_monster", 3.2, keys, lag=0.55, extra=extra)


def mime_drink():
    cup = (0.55, 0.22, 0.6, 0.25, 0.75)
    low = arm_r((0.135, 1.070, 0.265), (1, -0.8, -0.3), (-0.35, 0.15, 0.92), (-1, 0, -0.3))
    lips = arm_r((0.078, 1.258, 0.142), (1, -0.3, -0.25), (-0.72, 0.65, -0.22), (-0.45, -0.25, -0.86), "head")
    held = dict(armL=HIP_L, fingR=cup, fingL=SOFT)
    keys = [
        (0.00, {}),
        (0.28, dict(root=V(0, -0.035, 0), head=(9, -4, 0), armR=arm_r((0.215, 0.95, 0.195), (1, -0.5, -0.4),
                    (-0.2, -0.2, 0.96), (-1, 0, 0)), **held)),
        (0.60, dict(root=V(-0.015, -0.020, 0), hips=(0, -3, 5), chest=(-2, 4, -2), head=(8, 6, 6), armR=low, **held)),
        (0.95, dict(root=V(-0.025, -0.012, -0.015), hips=(-3, -4, 7), spine=(-6, 0, -3), chest=(-8, 0, -2),
                    neck=(-10, 0, 0), head=(-17, 0, 3), armR=lips, **held)),
        (1.30, dict(root=V(-0.027, -0.010, -0.020), hips=(-4, -4, 7), spine=(-8, 0, -3), chest=(-10, 0, -2),
                    neck=(-13, 0, 0), head=(-23, 0, 5), armR=lips, **held)),
        (1.90, dict(root=V(-0.027, -0.010, -0.020), hips=(-4, -4, 7), spine=(-8, 0, -3), chest=(-11, 0, -2),
                    neck=(-14, 0, 0), head=(-26, 0, 6), armR=lips, **held)),
        (2.30, dict(root=V(0.012, -0.050, 0), hips=(3, 0, -3), chest=(9, 0, 2), neck=(3, 0, 0), head=(9, 0, 10), armR=low,
                    armL=HIP_L, fingR=cup, fingL=SOFT)),                                  # ahh
        (2.70, dict(root=V(0.016, -0.025, 0), chest=(-7, 0, 3), head=(-8, 0, 14), armR=low, fingR=cup, fingL=OPEN,
                    armL=arm_l((0.015, 0.985, 0.150), (1, -0.4, -0.3), (-1, 0.25, 0), (0, 0, -1)))),
        (2.95, dict(root=V(0.016, -0.045, 0), chest=(2, 0, 3), head=(2, 0, 11), armR=low, fingR=cup, fingL=OPEN,
                    armL=arm_l((0.015, 0.945, 0.150), (1, -0.4, -0.3), (-1, 0.25, 0), (0, 0, -1)))),
        (3.20, dict(root=V(0.016, -0.025, 0), chest=(-5, 0, 3), head=(-6, 0, 13), armR=low, fingR=cup, fingL=OPEN,
                    armL=arm_l((0.015, 0.990, 0.150), (1, -0.4, -0.3), (-1, 0.25, 0), (0, 0, -1)))),
        (3.90, {}),
    ]

    def extra(t, ch):
        k = smooth((t - 1.05) / 0.2) * (1 - smooth((t - 1.85) / 0.2))
        gulp = max(0.0, S(t * 3.3)) ** 2
        ch["neck"] = ch["neck"] @ rx(4 * k * gulp)

    return keyed("mime_drink", 3.9, keys, lag=0.5, extra=extra)


# ================================================================================================ copy-me poses
def pose_crouch():
    knees = dict(armR=ik((0.092, 0.530, 0.215), (1, 0.1, -0.2), (0.0, -0.75, 0.65), (-0.2, -0.65, -0.75), "root"),
                 armL=ik((-0.092, 0.530, 0.215), (-1, 0.1, -0.2), (0.0, -0.75, 0.65), (0.2, -0.65, -0.75), "root"),
                 fingR=OPEN, fingL=OPEN)
    down = dict(root=V(0, -0.370, -0.050), hips=(18, 0, 0), spine=(12, 0, 0), chest=(8, 0, 0), neck=(-12, 0, 0),
                head=(-24, 0, 8), footR=(0.028, 0, 0.040, 12, 0), footL=(-0.028, 0, 0.000, -12, 0), **knees)
    return keyed("pose_crouch", 2.4, [
        (0.00, {}),
        (0.18, dict(root=V(0, 0.010, 0), chest=(-8, 0, 0), head=(-6, 0, 0),
                    **both((0.300, 1.000, 0.100), (1, -0.4, -0.5), (0.4, -0.6, 0.6), (-1, 0, 0)))),
        (0.50, dict(down, root=V(0, -0.410, -0.050), head=(-15, 0, 8))),
        (0.72, down),
        (1.20, dict(down, head=(-23, 6, -9), root=V(0.015, -0.368, -0.050))),
        (1.80, dict(down, head=(-23, -5, 10), root=V(-0.010, -0.372, -0.050))),
        (2.40, {}),
    ])


def pose_jump():
    up = dict(both((0.235, 1.600, 0.035), (1, -0.1, -0.3), (0.1, 1, 0), (0, 0, 1)), fingR=OPEN, fingL=OPEN)
    back = dict(both((0.265, 0.860, -0.140), (1, 0.1, -0.5), (0, -1, -0.35), (-1, 0, 0)), fingR=SOFT, fingL=SOFT)
    tuck = lambda y, z, p: dict(footR=(0.0, y, z, -6, p), footL=(0.0, y * 1.18, z * 1.25, 6, p))
    return keyed("pose_jump", 2.0, [
        (0.00, {}),
        (0.32, dict(root=V(0, -0.180, -0.030), hips=(20, 0, 0), spine=(10, 0, 0), chest=(8, 0, 0), head=(-8, 0, 0), **back)),
        (0.56, dict(root=V(0, 0.170, 0), chest=(-6, 0, 0), head=(-4, 0, 0), **tuck(0.130, -0.030, 45), **up)),
        (0.74, dict(root=V(0, 0.310, 0), chest=(-11, 0, 0), head=(-14, 0, 7), **tuck(0.375, -0.170, 55), **up)),
        (0.94, dict(root=V(0, 0.170, 0), chest=(-7, 0, 0), head=(-7, 0, 7), **tuck(0.175, -0.050, 35), **up)),
        (1.14, dict(root=V(0, -0.150, -0.020), hips=(13, 0, 0), spine=(8, 0, 0), chest=(8, 0, 0), head=(5, 0, 0),
                    **both((0.310, 1.000, 0.170), (1, -0.6, -0.3), (0.3, -0.2, 0.9), (-1, 0, 0)))),
        (1.42, dict(root=V(0, -0.010, 0), chest=(-5, 0, 0), head=(-6, 0, 10),
                    **both((0.300, 0.940, 0.060), (1, -0.4, -0.5), (0.5, -0.8, 0.2), (-0.8, 0, 0.6)))),
        (2.00, {}),
    ], lag=0.45)


def pose_spin():
    out = dict(both((0.430, 1.085, 0.020), (0.1, -1, -0.5), (1, -0.05, 0.1), (0, -1, 0)), fingR=OPEN, fingL=OPEN)
    onToe = dict(footR=(-0.030, 0, 0.000, 0, 30), footL=(0.040, 0.165, -0.120, 8, 45))
    tada = dict(armR=arm_r((0.330, 1.020, 0.120), (0.7, -1, -0.4), (0.8, -0.3, 0.5), (-0.3, 0.2, 0.9)),
                armL=arm_l((0.052, 1.290, 0.135), (1, -0.9, 0), (-0.5, 0.85, -0.1), (-1, 0, -0.2)), fingR=OPEN,
                fingL=(0.1, 0.1, 1.0, 1.0, 0.3))
    return keyed("pose_spin", 2.5, [
        (0.00, {}),
        (0.26, dict(rootyaw=-38.0, root=V(0, -0.085, 0), chest=(7, -18, 0), head=(6, 24, 0),
                    armR=arm_r((-0.050, 1.050, 0.220), (1, -0.6, -0.2), (-1, 0, 0.2), (0, 0, -1)),
                    armL=arm_l((0.280, 1.000, -0.100), (1, -0.3, -0.5), (0.5, -0.6, -0.4), (-1, 0, 0)))),
        (0.55, dict(rootyaw=75.0, root=V(0, -0.010, 0), head=(-4, -30, 8), flare=34.0, **onToe, **out)),
        (0.85, dict(rootyaw=215.0, root=V(0, 0.000, 0), head=(-5, 0, 8), flare=42.0, **onToe, **out)),
        (1.15, dict(rootyaw=335.0, root=V(0, -0.010, 0), head=(-4, 24, 6), flare=30.0, **onToe, **out)),
        (1.36, dict(rootyaw=374.0, root=V(0.020, -0.075, 0), chest=(2, 8, -4), head=(-2, -8, 12), flare=10.0,
                    footR=(0.015, 0, 0.040, 10, 0), footL=(-0.015, 0, -0.050, -14, 0), **tada)),
        (1.60, dict(rootyaw=360.0, root=V(0.030, -0.035, 0), hips=(0, 6, -7), chest=(-5, 0, 5), head=(-7, -3, 15),
                    footR=(0.015, 0, 0.040, 10, 0), footL=(0.020, 0, -0.085, 6, 34), **tada)),
        (2.00, dict(rootyaw=360.0, root=V(0.030, -0.040, 0), hips=(0, 6, -7), chest=(-5, 0, 5), head=(-6, -3, 14),
                    footR=(0.015, 0, 0.040, 10, 0), footL=(0.020, 0, -0.085, 6, 34), **tada)),
        (2.50, dict(rootyaw=360.0)),
    ], lag=0.5)


def pose_lookup():
    look = dict(root=V(-0.012, 0.004, -0.020), hips=(-5, 0, 4), spine=(-8, 0, -2), chest=(-9, 0, 0), neck=(-12, 0, 0),
                head=(-27, 0, 5), armR=arm_r((0.112, 1.392, 0.128), (1, -0.35, 0.3), (-1, 0.1, 0.05), (0, -1, 0), "head"),
                armL=BACK_L, fingR=(1.0, 1.0, 1.0, 1.0, 0.5), fingL=SOFT, footR=(0.0, 0, 0.022, -5, 14),
                footL=(0.0, 0, -0.012, -9, 14))
    return keyed("pose_lookup", 2.8, [
        (0.00, {}),
        (0.24, dict(root=V(0, -0.050, 0), chest=(9, 0, 0), head=(16, 0, 0))),
        (0.66, dict(look, chest=(-11, 0, 0), head=(-31, 0, 6))),
        (0.90, look),
        (1.50, dict(look, chest=(-9, 15, 0), head=(-25, 17, 9))),
        (2.15, dict(look, chest=(-9, -13, 0), head=(-25, -15, -3))),
        (2.80, {}),
    ])


def toss():
    wind = arm_r((0.330, 0.930, -0.190), (1, 0.1, -0.5), (0.0, -0.75, -0.65), (-0.2, -0.6, 0.8), "root")
    rel = arm_r((0.265, 1.130, 0.385), (1, -0.8, -0.1), (-0.05, 0.3, 0.95), (0, 0.95, -0.3), "root")
    thru = arm_r((0.290, 1.390, 0.270), (1, -0.7, 0), (-0.08, 0.86, 0.5), (0, 0.5, -0.86), "root")
    hold = (0.5, 0.25, 0.55, 0.3, 0.6)
    bal = arm_l((0.300, 1.050, 0.170), (0.8, -0.8, -0.3), (0.4, -0.2, 0.9), (-0.6, -0.6, 0.3))
    keys = [
        (0.00, {}),
        (0.18, dict(armR=arm_r((0.180, 0.980, 0.240), (1, -0.6, -0.3), (-0.2, -0.1, 1), (-0.3, 1, 0)), fingR=hold,
                    root=V(0, -0.030, 0), head=(12, -5, 0))),
        (0.50, dict(armR=wind, armL=bal, fingR=hold, root=V(0.030, -0.095, -0.035), hips=(8, 16, 0), spine=(4, 8, 0),
                    chest=(5, 17, 2), head=(-3, -28, 0), footL=(-0.012, 0, 0.105, -9, -8), footR=(0.012, 0, -0.060, 14, 0))),
        (0.72, dict(armR=rel, fingR=OPEN, armL=HIP_L, root=V(-0.015, -0.050, 0.055), hips=(6, -9, 0), spine=(2, -5, 0),
                    chest=(0, -13, -2), head=(-5, 16, 6), footL=(-0.012, 0, 0.105, -9, 0), footR=(0.012, 0, -0.060, 14, 30))),
        (0.95, dict(armR=thru, fingR=OPEN, armL=HIP_L, root=V(-0.022, -0.015, 0.060), chest=(-8, -16, -3),
                    head=(-13, 16, 9), footL=(-0.012, 0, 0.105, -9, 0), footR=(0.012, 0.025, -0.040, 12, 50))),
        (1.35, dict(armR=arm_r((0.280, 1.280, 0.250), (1, -0.8, 0), (-0.1, 0.75, 0.65), (0, 0.65, -0.75), "root"),
                    fingR=OPEN, armL=HIP_L, root=V(0.0, -0.040, 0.030), chest=(-3, -8, 0), head=(-8, 8, 13),
                    footL=(-0.012, 0, 0.105, -9, 0), footR=(0.012, 0, -0.030, 10, 20))),
        (2.00, {}),
    ]
    return keyed("toss", 2.0, keys, lag=0.55)


def nod():
    hands = dict(both((0.030, 1.085, 0.165), (1, -0.8, -0.25), (-0.65, 0.7, 0.2), (-1, 0, -0.3)), fingR=SOFT, fingL=SOFT)

    def k(head, chest, y, tilt=4):
        return dict(head=(head, 0, tilt), neck=(head * 0.3, 0, 0), chest=(chest, 0, 0), root=V(0, y, 0), **hands)

    return keyed("nod", 1.8, [
        (0.00, {}),
        (0.22, k(-12, -6, -0.004)),
        (0.42, k(21, 9, -0.050)),
        (0.60, k(-9, -4, -0.006, 8)),
        (0.79, k(19, 8, -0.046, 8)),
        (0.98, k(-7, -3, -0.008, 11)),
        (1.17, k(8, 3, -0.026, 11)),
        (1.35, k(0, -2, -0.016, 12)),
        (1.80, {}),
    ], lag=0.6)


def shake_head():
    hands = dict(armR=arm_r((0.232, 0.810, -0.050), (0.9, 0.1, -0.5), (0.1, -1, -0.15), (-1, 0, 0), "hips"),
                 armL=arm_l((0.232, 0.810, -0.050), (0.9, 0.1, -0.5), (0.1, -1, -0.15), (-1, 0, 0), "hips"),
                 fingR=(0.05, 0.05, 0.1, 0.1, 0.1), fingL=(0.05, 0.05, 0.1, 0.1, 0.1))

    def k(turn, tilt, fwd=7, amp=1.0):
        return dict(head=(fwd, turn, tilt), neck=(2, turn * 0.3, 0), chest=(2, -turn * 0.30, -tilt * 0.3),
                    hips=(0, turn * 0.22, -2.5 + turn * 0.06), root=V(-turn * 0.0006, -0.026, 0), **hands)

    return keyed("shake_head", 2.0, [
        (0.00, {}),
        (0.20, k(10, -3, 10)),
        (0.40, k(-37, 8)),
        (0.63, k(37, -8)),
        (0.86, k(-35, 8)),
        (1.09, k(31, -7)),
        (1.32, k(-14, 3, 9)),
        (1.55, k(3, -2, 11)),
        (2.00, {}),
    ], lag=0.75)


# ================================================================================================ all
def all_clips():
    return [
        idle_sweet(), idle_pout(), idle_angry(), walk(), skip(), sneak(), run_unhinged(),
        peek(True), peek(False), hide_crouch(), carry(), count_eyes_covered(), cry(), tired(),
        wave(), clap(), blush(), stomp(), cross_arms(), head_tilt(), giggle(), beckon(), offer_two_fists(), point(),
        gasp(), swing_knife(), backhug(), celebrate(), shush(),
        mime_heavy(), mime_fragile(), mime_monster(), mime_drink(),
        pose_crouch(), pose_jump(), pose_spin(), pose_lookup(), toss(), nod(), shake_head(),
    ]
