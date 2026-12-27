using System;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>
    /// Placeholder emotes used until the user's clips exist, plus idle / walk / kill motion.
    /// The order of All is part of the network protocol (ids): only ever append.
    /// </summary>
    internal static class ProceduralEmotes
    {
        internal sealed class Def
        {
            internal string Name;
            internal float Length;
            internal Action<PoseBuilder, float> Pose;
        }

        private const int L = -1, R = 1;
        private const float Tau = Mathf.PI * 2f;

        private static float S(float t, float period, float phase = 0f) => Mathf.Sin(Tau * (t / period + phase));
        private static int Step(float t, float period, int count) => (int)(t / period) % count;
        private static float Ease(float x) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(x));
        private static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);
        /// <summary>A direction given with character-space x, for arms that move to the same side.</summary>
        private static Vector3 W(int side, float x, float y, float z) => new Vector3(side * x, y, z);
        private static Def D(string name, float length, Action<PoseBuilder, float> pose) =>
            new Def { Name = name, Length = length, Pose = pose };

        internal static readonly Def[] All =
        {
            D("Wave", 2.4f, Wave), D("Sky Sway", 3.2f, SkySway), D("Dab", 2.4f, Dab), D("T-Pose", 3.2f, TPose),
            D("Jumping Jacks", 3.2f, Jacks), D("Disco", 2.4f, Disco), D("Floss", 3.2f, Floss), D("Robot", 3.2f, Robot),
            D("Spin", 3.2f, Spin), D("Deep Bow", 3f, Bow), D("Victory Jumps", 2.4f, Victory), D("Clap", 2.4f, Clap),
            D("Big Heart", 3.2f, Heart), D("Salute", 3f, Salute), D("Chicken", 3.2f, Chicken), D("Egyptian", 3.2f, Egyptian),
            D("Macarena", 3.2f, Macarena), D("Can-Can", 3.2f, CanCan), D("Cossack", 3.2f, Cossack), D("Matrix Lean", 3.2f, Matrix),
            D("Toe Touch", 3.2f, ToeTouch), D("Headbang", 2.4f, Headbang), D("Shrug", 3.2f, Shrug), D("Crying", 3.2f, Crying),
            D("Flex", 3.2f, Flex), D("Moonwalk", 3.2f, Moonwalk), D("Zombie Claws", 3.2f, Claws), D("Superhero", 3.2f, Superhero),
            D("Hula", 3.2f, Hula), D("Karate Kick", 2.4f, Karate), D("Nae Nae", 3.2f, NaeNae), D("Point and Laugh", 2.4f, Laugh)
        };

        private static void Wave(PoseBuilder b, float t)
        {
            b.Arm(R, V(1f, 0.35f, 0.1f), V(0.15f + 0.6f * S(t, 0.6f), 1f, 0.1f));
            b.Head(0f, 0f, -8f);
            b.Torso(0f, 0f, -4f + 3f * S(t, 1.2f));
        }

        private static void SkySway(PoseBuilder b, float t)
        {
            float s = S(t, 1.6f);
            b.Arm(L, W(L, 0.5f * s - 0.2f, 1f, 0f), W(L, 0.9f * s, 1f, 0f));
            b.Arm(R, W(R, 0.5f * s + 0.2f, 1f, 0f), W(R, 0.9f * s, 1f, 0f));
            b.Torso(0f, 0f, -14f * s);
            b.Move(0.09f * s, 0f);
        }

        private static void Dab(PoseBuilder b, float t)
        {
            float u = t % 1.2f;
            float k = Ease(u / 0.18f) * (1f - Ease((u - 0.95f) / 0.25f));
            b.Arm(L, Vector3.Lerp(V(0.22f, -1f, 0f), V(1f, 0.75f, 0f), k).normalized);
            b.Arm(R, Vector3.Lerp(V(0.22f, -1f, 0f), V(-0.5f, 0.15f, 0.85f), k),
                Vector3.Lerp(V(0.18f, -1f, 0.08f), V(-1f, 0.65f, 0.15f), k));
            b.Head(40f * k, -30f * k, 10f * k);
            b.Torso(10f * k, -18f * k, -8f * k);
            b.Leg(L, V(0.3f, -1f, 0f), V(0.25f, -1f, 0f));
        }

        private static void TPose(PoseBuilder b, float t)
        {
            b.Arm(L, V(1f, 0f, 0f));
            b.Arm(R, V(1f, 0f, 0f));
            b.Leg(L, V(0f, -1f, 0f), V(0f, -1f, 0f));
            b.Leg(R, V(0f, -1f, 0f), V(0f, -1f, 0f));
            b.Head(0f, 25f * S(t, 3.2f), 0f);
            b.Jump(0.03f * Mathf.Abs(S(t, 1.6f)));
        }

        private static void Jacks(PoseBuilder b, float t)
        {
            float k = 0.5f - 0.5f * Mathf.Cos(Tau * t / 0.8f);
            float a = Mathf.Lerp(-70f, 68f, k) * Mathf.Deg2Rad;
            for (int s = L; s <= R; s += 2)
            {
                b.Arm(s, V(Mathf.Cos(a), Mathf.Sin(a), 0f));
                b.Leg(s, V(0.04f + 0.45f * k, -1f, 0f), V(0.04f + 0.45f * k, -1f, 0f));
            }
            b.Jump(0.16f * Mathf.Abs(S(t, 0.8f)));
        }

        private static void Disco(PoseBuilder b, float t)
        {
            bool up = Step(t, 0.6f, 2) == 0;
            float k = Ease((t % 0.6f) / 0.2f);
            Vector3 high = V(0.75f, 0.85f, 0.15f), low = V(-0.55f, -0.65f, 0.55f);
            b.Arm(R, Vector3.Lerp(up ? low : high, up ? high : low, k));
            b.Arm(L, V(0.8f, -0.6f, -0.05f), V(-0.7f, -0.7f, 0.1f));
            b.Torso(0f, up ? 20f : -20f, up ? -6f : 6f);
            b.Head(up ? -15f : 15f, 0f, 0f);
            b.Move(up ? 0.08f : -0.08f, 0f);
            b.Leg(L, V(0.18f, -1f, 0f), V(0.12f, -1f, 0f));
        }

        private static void Floss(PoseBuilder b, float t)
        {
            float s = Mathf.Clamp(S(t, 0.8f) * 1.6f, -1f, 1f);
            float z = Step(t, 0.8f, 2) == 0 ? 0.45f : -0.45f;
            b.Arm(L, W(L, 0.85f * s, -0.75f, z));
            b.Arm(R, W(R, 0.85f * s, -0.75f, z));
            b.Move(-0.13f * s, 0f);
            b.Hips(0f, 0f, -10f * s);
            b.Torso(0f, 0f, 12f * s);
        }

        private static readonly Vector3[][] RobotKeys =
        {
            // R upper, R fore, L upper, L fore, (torsoYaw, headYaw, headRoll)
            new[] { V(1f, 0f, 0f), V(0f, 1f, 0f), V(1f, 0f, 0f), V(0f, -1f, 0f), V(0f, 30f, 0f) },
            new[] { V(0.1f, -1f, 0f), V(0f, 0f, 1f), V(0.1f, -1f, 0f), V(0f, 0f, 1f), V(30f, 0f, 0f) },
            new[] { V(1f, 0f, 0f), V(0f, -1f, 0f), V(1f, 0f, 0f), V(0f, 1f, 0f), V(0f, -30f, 0f) },
            new[] { V(0.1f, 0f, 1f), V(0f, 0f, 1f), V(0.1f, -1f, 0f), V(0f, -1f, 0f), V(-30f, 0f, 15f) }
        };

        private static void Robot(PoseBuilder b, float t)
        {
            int i = Step(t, 0.8f, 4);
            float k = Ease((t % 0.8f) / 0.22f);
            Vector3[] a = RobotKeys[(i + 3) % 4], c = RobotKeys[i];
            b.Arm(R, Vector3.Lerp(a[0], c[0], k), Vector3.Lerp(a[1], c[1], k));
            b.Arm(L, Vector3.Lerp(a[2], c[2], k), Vector3.Lerp(a[3], c[3], k));
            Vector3 r = Vector3.Lerp(a[4], c[4], k);
            b.Torso(0f, r.x, 0f);
            b.Head(0f, r.y, r.z);
        }

        private static void Spin(PoseBuilder b, float t)
        {
            b.Hips(0f, t / 1.6f * 360f, 0f);
            b.Arm(L, V(1f, 0.2f, 0f));
            b.Arm(R, V(1f, 0.2f, 0f));
            b.Leg(R, V(0.15f, -1f, 0.5f), V(-0.05f, -1f, -0.5f));
            b.Head(-10f, 0f, 0f);
        }

        private static void Bow(PoseBuilder b, float t)
        {
            float k = Ease(t / 0.8f) * (1f - Ease((t - 2.2f) / 0.7f));
            b.Hips(30f * k, 0f, 0f);
            b.Torso(55f * k, 0f, 0f);
            b.Head(15f * k, 0f, 0f);
            b.Arm(R, V(0.5f, -0.8f, 0.3f), Vector3.Lerp(V(0.18f, -1f, 0.08f), V(-1f, -0.2f, 0.4f), k));
            b.Arm(L, V(0.5f, -0.8f, -0.3f), Vector3.Lerp(V(0.18f, -1f, 0.08f), V(-0.9f, -0.2f, -0.5f), k));
            b.Leg(R, V(0f, -1f, -0.35f * k), V(0f, -1f, -0.35f * k));
        }

        private static void Victory(PoseBuilder b, float t)
        {
            float p = Mathf.Abs(S(t, 1.2f));
            for (int s = L; s <= R; s += 2)
            {
                b.Arm(s, V(0.8f - 0.2f * p, 0.45f + 0.55f * p, 0.1f), V(0.45f, 1f, 0.1f));
                b.Leg(s, V(0.12f, -1f, 0.35f * (1f - p)), V(0.08f, -1f, -0.45f * (1f - p)));
            }
            b.Head(-18f, 0f, 0f);
            b.Jump(0.3f * p * p);
        }

        private static void Clap(PoseBuilder b, float t)
        {
            float k = Mathf.Abs(S(t, 0.8f));
            for (int s = L; s <= R; s += 2)
                b.Arm(s, V(0.3f, -0.45f, 0.85f), Vector3.Lerp(V(-0.75f, 0.35f, 0.65f), V(0.35f, 0.35f, 0.85f), k));
            b.Head(0f, 0f, 12f * S(t, 1.2f));
            b.Jump(0.04f * k);
        }

        private static void Heart(PoseBuilder b, float t)
        {
            float s = S(t, 1.6f);
            for (int side = L; side <= R; side += 2)
                b.Arm(side, V(0.95f, 0.55f, 0.05f), V(-0.85f, 0.55f, 0.05f));
            b.Torso(0f, 0f, 10f * s);
            b.Head(0f, 0f, -12f * s);
            b.Leg(R, V(0f, -1f, -0.2f), V(0f, -0.2f, -1f));   // one foot kicked up behind
        }

        private static void Salute(PoseBuilder b, float t)
        {
            float k = Ease(t / 0.3f);
            b.Arm(R, Vector3.Lerp(V(0.22f, -1f, 0f), V(1f, 0.05f, 0.25f), k),
                Vector3.Lerp(V(0.18f, -1f, 0.08f), V(-0.85f, 0.55f, 0.2f), k));
            b.Arm(L, V(0.05f, -1f, 0f));
            b.Leg(L, V(0f, -1f, 0f), V(0f, -1f, 0f));
            b.Torso(-6f, 0f, 0f);
            b.Head(-6f, 0f, 0f);
            float m = t > 1.4f ? Mathf.Abs(S(t - 1.4f, 0.8f)) : 0f;   // marching stomp
            b.Leg(R, V(0f, -1f + 0.7f * m, m), V(0f, -1f, 0f));
        }

        private static void Chicken(PoseBuilder b, float t)
        {
            float f = 0.5f + 0.5f * S(t, 0.5f);
            float c = Mathf.Abs(S(t, 1.6f));
            for (int s = L; s <= R; s += 2)
            {
                b.Arm(s, V(0.7f, -0.9f + 0.9f * f, -0.1f), V(-0.75f, -0.15f + 0.3f * f, 0.55f));
                b.Leg(s, V(0.2f, -1f, 0.55f * c), V(0.05f, -1f, -0.65f * c));
            }
            b.Torso(18f, 0f, 0f);
            b.Head(-18f + 22f * S(t, 0.4f), 0f, 0f);
        }

        private static void Egyptian(PoseBuilder b, float t)
        {
            bool flip = Step(t, 0.8f, 2) == 1;
            int front = flip ? L : R, back = flip ? R : L;
            b.Arm(front, V(0.25f, 0f, 1f), V(0f, 1f, 0.15f));
            b.Arm(back, V(0.25f, -0.1f, -1f), V(0f, -1f, -0.15f));
            b.Hips(0f, flip ? 30f : -30f, 0f);
            b.Head(0f, flip ? -45f : 45f, 0f);
            b.Leg(front, V(0f, -1f, 0.35f), V(0f, -1f, 0f));
            b.Leg(back, V(0f, -1f, -0.25f), V(0f, -1f, -0.25f));
        }

        private static void Macarena(PoseBuilder b, float t)
        {
            int i = Step(t, 0.4f, 8);
            MacarenaArm(b, R, i < 2 ? i : i < 4 ? 1 : i < 6 ? 2 : 3);
            MacarenaArm(b, L, i == 0 ? -1 : i < 3 ? 0 : i < 5 ? 1 : i < 7 ? 2 : 3);
            float s = S(t, 0.8f);
            b.Hips(0f, 12f * s, -9f * s);
            b.Move(0.08f * s, 0f);
        }

        private static void MacarenaArm(PoseBuilder b, int side, int stage)
        {
            if (stage == 0) b.Arm(side, V(0.15f, 0f, 1f));                                  // straight out
            else if (stage == 1) b.Arm(side, V(0.2f, -0.6f, 0.75f), V(-0.95f, 0.45f, 0.2f)); // to the other shoulder
            else if (stage == 2) b.Arm(side, V(0.8f, 0.55f, 0.15f), V(-0.8f, 0.45f, -0.3f));  // behind the head
            else if (stage == 3) b.Arm(side, V(0.45f, -0.9f, 0.1f), V(-0.8f, -0.55f, 0.2f));  // on the hip
        }

        private static void CanCan(PoseBuilder b, float t)
        {
            float u = (t % 0.8f) / 0.8f;
            float k = Mathf.Sin(Mathf.PI * u);
            int leg = Step(t, 0.8f, 2) == 0 ? R : L;
            b.Arm(L, V(1f, 0.05f, 0f));
            b.Arm(R, V(1f, 0.05f, 0f));
            b.Leg(leg, V(0.1f, -1f + 1.15f * k, k), V(0.1f, -1f + 1.3f * k, k * 1.1f));
            b.Torso(-14f * k, 0f, 0f);
            b.Jump(0.07f * k);
        }

        private static void Cossack(PoseBuilder b, float t)
        {
            int kick = Step(t, 0.8f, 2) == 0 ? R : L;
            float k = Mathf.Sin(Mathf.PI * (t % 0.8f) / 0.8f);
            b.Leg(-kick, V(0.3f, -0.35f, 1f), V(0f, -0.7f, -0.75f));
            b.Leg(kick, Vector3.Lerp(V(0.3f, -0.35f, 1f), V(0.1f, -0.45f, 1f), k),
                Vector3.Lerp(V(0f, -0.7f, -0.75f), V(0.1f, -0.35f, 1f), k));
            b.Arm(L, V(0.6f, -0.45f, 0.65f), V(-1f, 0.05f, 0.35f));
            b.Arm(R, V(0.6f, -0.35f, 0.65f), V(-1f, 0.2f, 0.45f));
            b.Torso(5f, 0f, 0f);
        }

        private static void Matrix(PoseBuilder b, float t)
        {
            float k = Ease(t / 0.6f) * (1f - Ease((t - 2.7f) / 0.5f));
            b.Hips(-22f * k, 0f, 0f);
            b.Torso(-48f * k, 0f, 5f * S(t, 1.6f) * k);
            b.Head(-12f * k, 0f, 0f);
            float a = Tau * t / 0.8f;
            b.Arm(L, V(1f, Mathf.Sin(a) * 0.7f, Mathf.Cos(a) * 0.5f));
            b.Arm(R, V(1f, Mathf.Sin(a + 2f) * 0.7f, Mathf.Cos(a + 2f) * 0.5f));
            for (int s = L; s <= R; s += 2) b.Leg(s, V(0.3f, -1f, 0.6f * k), V(0.1f, -1f, -0.6f * k));
        }

        private static void ToeTouch(PoseBuilder b, float t)
        {
            float s = Mathf.Clamp(S(t, 1.6f) * 1.5f, -1f, 1f);
            b.Hips(35f, 0f, 0f);
            b.Torso(35f, -55f * s, 0f);
            b.Head(-35f, 0f, 0f);
            b.Arm(L, V(1f, 0f, 0f));
            b.Arm(R, V(1f, 0f, 0f));
            for (int side = L; side <= R; side += 2) b.Leg(side, V(0.45f, -1f, 0f), V(0.45f, -1f, 0f));
        }

        private static void Headbang(PoseBuilder b, float t)
        {
            float k = Mathf.Pow(Mathf.Abs(S(t, 0.8f)), 2f);
            b.Torso(-8f + 42f * k, 0f, 0f);
            b.Head(-20f + 60f * k, 0f, 0f);
            b.Arm(R, V(0.45f, 0.75f, 0.45f), V(0f, 1f, 0.15f));
            b.Arm(L, V(0.65f, -0.65f, 0.4f), V(-0.65f, 0.1f, 0.65f));
            for (int s = L; s <= R; s += 2) b.Leg(s, V(0.4f, -1f, 0.15f), V(0.2f, -1f, -0.15f));
        }

        private static void Shrug(PoseBuilder b, float t)
        {
            float k = Ease(Mathf.Abs(S(t, 1.6f)) * 1.6f);
            float side = Step(t, 0.8f, 2) == 0 ? 1f : -1f;
            for (int s = L; s <= R; s += 2)
                b.Arm(s, V(0.55f, -0.85f + 0.2f * k, 0.05f), Vector3.Lerp(V(0.3f, -0.9f, 0.3f), V(0.85f, 0.2f, 0.5f), k));
            b.Head(0f, 0f, 20f * side * k);
            b.Torso(0f, 0f, -5f * side * k);
        }

        private static void Crying(PoseBuilder b, float t)
        {
            float sob = S(t, 0.4f);
            for (int s = L; s <= R; s += 2)
            {
                b.Arm(s, V(0.15f, -0.65f, 0.75f), V(-0.55f, 0.85f, 0.1f + 0.08f * sob));
                b.Leg(s, V(-0.08f, -1f, 0.35f), V(0.1f, -1f, -0.35f));
            }
            b.Torso(22f + 4f * sob, 8f * S(t, 1.6f), 0f);
            b.Head(30f, 14f * S(t, 0.8f), 0f);
        }

        private static void Flex(PoseBuilder b, float t)
        {
            bool down = Step(t, 1.6f, 2) == 1;
            float pump = 0.08f * S(t, 0.4f);
            for (int s = L; s <= R; s += 2)
            {
                if (down) b.Arm(s, V(0.75f, -0.45f, 0.45f), V(-0.65f, -0.55f + pump, 0.55f));
                else b.Arm(s, V(1f, 0.1f, 0f), V(-0.25f + pump, 1f, 0.05f));
                b.Leg(s, V(0.3f, -1f, 0f), V(0.2f, -1f, 0f));
            }
            b.Torso(down ? 18f : -8f, 30f * S(t, 3.2f), 0f);
        }

        private static void Moonwalk(PoseBuilder b, float t)
        {
            float s = S(t, 1.6f);
            Step1(b, R, s);
            Step1(b, L, -s);
            b.Torso(14f, 0f, 0f);
            b.Head(14f, 0f, 0f);
            b.Arm(L, V(0.25f, -1f, 0.35f * s), V(0.15f, -0.7f, 0.5f + 0.3f * s));
            b.Arm(R, V(0.25f, -1f, -0.35f * s), V(0.15f, -0.7f, 0.5f - 0.3f * s));
            b.Move(0f, -0.22f * S(t, 3.2f));
        }

        private static void Step1(PoseBuilder b, int side, float s)
        {
            float z = 0.45f * s;
            float bend = Mathf.Max(0f, s) * 0.55f;
            b.Leg(side, V(0.03f, -1f, z + bend), V(0.02f, -1f, z - bend));
        }

        private static void Claws(PoseBuilder b, float t)
        {
            float dir = Step(t, 1.6f, 2) == 0 ? 1f : -1f;
            float claw = 0.3f * S(t, 0.8f);
            b.Arm(L, W(L, 0.7f * dir - 0.1f, -0.05f + claw, 0.75f), W(L, 0.55f * dir, -0.35f + claw, 0.8f));
            b.Arm(R, W(R, 0.7f * dir + 0.1f, -0.05f - claw, 0.75f), W(R, 0.55f * dir, -0.35f - claw, 0.8f));
            b.Torso(8f, 28f * dir, -10f * dir);
            b.Head(0f, 20f * dir, 18f * dir);
            b.Leg(dir > 0f ? R : L, V(0.35f, -1f, 0.2f), V(0.15f, -1f, -0.25f));
            b.Jump(0.04f * Mathf.Abs(S(t, 0.8f)));
        }

        private static void Superhero(PoseBuilder b, float t)
        {
            float s = S(t, 3.2f);
            b.Arm(R, V(0.15f, 0.75f, 0.65f));
            b.Arm(L, V(0.85f, -0.55f, -0.05f), V(-0.75f, -0.65f, 0.1f));
            b.Hips(18f, 15f * s, 0f);
            b.Torso(8f, 0f, 0f);
            b.Head(-28f, 0f, 0f);
            b.Leg(R, V(0.05f, -0.85f, -0.6f), V(0f, -0.25f, -1f));
            b.Jump(0.14f + 0.06f * S(t, 1.6f));
        }

        private static void Hula(PoseBuilder b, float t)
        {
            float a = Tau * t / 1.6f;
            b.Move(0.11f * Mathf.Cos(a), 0.08f * Mathf.Sin(a));
            b.Hips(9f * Mathf.Sin(a), 0f, -12f * Mathf.Cos(a));
            b.Torso(-9f * Mathf.Sin(a), 0f, 12f * Mathf.Cos(a));
            float w = S(t, 1.6f);
            b.Arm(L, W(L, -1f, 0.3f * w - 0.1f, 0.25f), W(L, -1f, 0.55f * S(t, 1.6f, 0.25f), 0.2f));
            b.Arm(R, W(R, 0.35f, -0.35f * w, 0.95f), W(R, -0.7f, 0.4f * S(t, 1.6f, 0.25f), 0.7f));
            for (int s = L; s <= R; s += 2) b.Leg(s, V(0.05f, -1f, 0.25f), V(0.02f, -1f, -0.25f));
        }

        private static void Karate(PoseBuilder b, float t)
        {
            float u = t % 1.2f;
            float k = Ease((u - 0.35f) / 0.15f) * (1f - Ease((u - 0.85f) / 0.25f));
            b.Arm(L, V(0.45f, -0.7f, 0.55f), V(-0.35f, 0.75f, 0.55f));
            b.Arm(R, V(0.55f, -0.75f, 0.2f), V(-0.55f, 0.15f, 0.8f));
            b.Leg(R, Vector3.Lerp(V(0.35f, -1f, 0.2f), V(1f, 0.05f, 0.1f), k),
                Vector3.Lerp(V(0.2f, -1f, -0.2f), V(1f, 0.1f, 0.1f), k));
            b.Leg(L, V(0.3f, -1f, 0.1f - 0.1f * k), V(0.15f, -1f, -0.15f + 0.15f * k));
            b.Torso(0f, -10f * k, 35f * k);
        }

        private static void NaeNae(PoseBuilder b, float t)
        {
            float s = S(t, 1.6f);
            b.Arm(R, V(0.3f, 1f, 0.2f), W(R, 0.55f * s, 1f, 0.2f));
            b.Arm(L, V(0.9f, -0.4f, 0.25f), V(0.9f, -0.15f, 0.45f));
            float bounce = Mathf.Abs(S(t, 0.8f));
            for (int side = L; side <= R; side += 2)
                b.Leg(side, V(0.5f, -1f, 0.35f * bounce), V(0.2f, -1f, -0.45f * bounce));
            b.Move(0.1f * s, 0f);
            b.Torso(8f, 0f, -8f * s);
            b.Head(0f, 0f, 10f * s);
        }

        private static void Laugh(PoseBuilder b, float t)
        {
            float ha = Mathf.Abs(S(t, 0.4f));
            b.Arm(R, V(0.05f, 0.05f, 1f));
            b.Arm(L, V(0.45f, -0.8f, 0.3f), V(-0.85f, -0.15f, 0.5f));
            b.Torso(-14f + 18f * ha, 0f, 0f);
            b.Head(-22f + 14f * ha, 0f, 10f);
            b.Leg(L, V(0.2f, -1f, 0.2f), V(0.1f, -1f, -0.2f));
            b.Jump(0.03f * ha);
        }

        // ---- locomotion and kill ----------------------------------------------------------------------

        internal static void Idle(PoseBuilder b, float t)
        {
            float s = S(t, 3.6f);
            b.Torso(1.5f * S(t, 3.6f, 0.25f), 0f, 1.5f * s);
            b.Head(0f, 10f * S(t, 7.2f), 4f * s);
            b.Move(0.015f * s, 0f);
        }

        /// <summary>phase is 0..1 over one full stride (two steps); amount 0..1 scales the swing.</summary>
        internal static void Walk(PoseBuilder b, float phase, float amount)
        {
            for (int side = L; side <= R; side += 2)
            {
                float a = Tau * phase + (side > 0 ? 0f : Mathf.PI);
                float z = 0.45f * Mathf.Sin(a) * amount;
                float bend = Mathf.Max(0f, Mathf.Cos(a)) * 0.6f * amount;   // knee folds while the foot swings forward
                b.Leg(side, V(0.02f, -1f, z + bend * 0.3f), V(0.01f, -1f, z - bend));
                b.Arm(side, V(0.2f, -1f, -z * 0.8f), V(0.16f, -1f, -z * 0.8f + 0.2f));
            }
            b.Torso(5f * amount, 7f * Mathf.Sin(Tau * phase) * amount, 0f);
        }

        /// <summary>Raise both arms, slam at 0.8 s, slam again, recover. t in seconds from the start of the kill.</summary>
        internal static void Kill(PoseBuilder b, float t)
        {
            float raise = Ease(t / 0.55f);
            float slam = Ease((t - 0.68f) / 0.12f) - Ease((t - 0.95f) / 0.22f) + Ease((t - 1.2f) / 0.12f);
            float back = Ease((t - 1.55f) / 0.35f);
            Vector3 up = V(0.25f, 1f, -0.25f), down = V(0.1f, -0.65f, 0.8f), rest = V(0.22f, -1f, 0f);
            Vector3 arm = Vector3.Lerp(Vector3.Lerp(rest, Vector3.Lerp(up, down, slam), raise), rest, back);
            for (int s = L; s <= R; s += 2)
            {
                b.Arm(s, arm);
                b.Leg(s, V(0.3f, -1f, 0.5f * slam * (1f - back)), V(0.12f, -1f, -0.45f * slam * (1f - back)));
            }
            b.Hips(18f * slam * (1f - back), 0f, 0f);
            b.Torso((-18f * raise + 58f * slam) * (1f - back), 0f, 0f);
            b.Head(10f * slam * (1f - back), 0f, 14f * Ease((t - 1.4f) / 0.2f) * (1f - back));
        }
    }
}
