using UnityEngine;

namespace RepoModKit
{
    /// <summary>
    /// Put on the model root (child of the EnemyRigidbody) inside the template's Customise. Runs on EVERY client
    /// as a normal component, so animation never depends on a host-only brain.
    ///  - speed from the moving body's position delta (EnemyRigidbody moves, EnemyParent doesn't)
    ///  - stride phase advances by real metres travelled, so feet don't skate
    ///  - faces horizontal velocity
    ///  - raycasts down every frame and pins feet to the floor (vanilla bodies hover 0.7-1.75 m up)
    ///  - logs speed / floor / model y every 2 s
    /// Only serialized (public) fields survive Instantiate: configure via fields, not delegates.
    /// Subclass and override Pose() for custom animation; default swings LegL/LegR/ArmL/ArmR, bobs Body, nods Head.
    /// </summary>
    public class RigidWalker : MonoBehaviour
    {
        public float yOffset = 0f;            // fine tune only; grounding does the real work
        public float yawOffset = 0f;
        public float strideLength = 1.2f;     // metres per full leg cycle
        public float walkThreshold = 0.15f;   // m/s
        public float legSwing = 24f, armSwing = 14f;
        public bool faceVelocity = true;
        public bool debugLog = true;

        protected Transform body, legL, legR, armL, armR, head, torso;
        protected Quaternion legL0, legR0, armL0, armR0, head0, torso0;
        protected Vector3 torsoP0;
        protected float speed, phase, amp;
        private Vector3 _last; private bool _hasLast;
        private float _snapY; private bool _hasSnap;
        private float _nextLog;
        private Transform _enemyRoot;

        protected virtual void Awake()
        {
            body = transform.parent != null ? transform.parent : transform;
            EnemyParent ep = GetComponentInParent<EnemyParent>();
            _enemyRoot = ep != null ? ep.transform.root : transform.root;
            legL = Find("LegL"); legR = Find("LegR"); armL = Find("ArmL"); armR = Find("ArmR"); head = Find("Head"); torso = Find("Body");
            if (legL) legL0 = legL.localRotation; if (legR) legR0 = legR.localRotation;
            if (armL) armL0 = armL.localRotation; if (armR) armR0 = armR.localRotation;
            if (head) head0 = head.localRotation;
            if (torso) { torso0 = torso.localRotation; torsoP0 = torso.localPosition; }
        }

        protected Transform Find(string n)
        {
            foreach (Transform t in GetComponentsInChildren<Transform>(true)) if (t.name == n) return t;
            return null;
        }

        protected virtual void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Vector3 pos = body.position;
            Vector3 delta = _hasLast ? pos - _last : Vector3.zero;
            delta.y = 0f;
            _last = pos; _hasLast = true;
            float raw = delta.magnitude / dt;
            speed = Mathf.Lerp(speed, raw, 1f - Mathf.Exp(-8f * dt));

            bool walking = speed > walkThreshold;
            amp = Mathf.MoveTowards(amp, walking ? Mathf.Clamp01(speed / 2f) : 0f, dt * 4f);
            phase += (speed / Mathf.Max(0.1f, strideLength)) * Mathf.PI * 2f * dt;

            if (faceVelocity && raw > walkThreshold && delta.sqrMagnitude > 1e-6f)
            {
                Quaternion want = Quaternion.LookRotation(delta.normalized, Vector3.up) * Quaternion.Euler(0f, yawOffset, 0f);
                transform.rotation = Quaternion.Slerp(transform.rotation, want, 1f - Mathf.Exp(-10f * dt));
            }

            Pose();
            Snap(dt);

            if (debugLog && Time.time >= _nextLog)
            {
                _nextLog = Time.time + 2f;
                Kit.Info($"rig '{name}': speed {speed:0.00} m/s, amp {amp:0.00}, body y {pos.y:0.00}, model y {transform.position.y:0.00}, legs {(legL != null && legR != null)}");
            }
        }

        protected virtual void Pose()
        {
            float s = Mathf.Sin(phase);
            if (legL) legL.localRotation = legL0 * Quaternion.AngleAxis(s * legSwing * amp, Vector3.right);
            if (legR) legR.localRotation = legR0 * Quaternion.AngleAxis(-s * legSwing * amp, Vector3.right);
            if (armL) armL.localRotation = armL0 * Quaternion.AngleAxis(-s * armSwing * amp, Vector3.right);
            if (armR) armR.localRotation = armR0 * Quaternion.AngleAxis(s * armSwing * amp, Vector3.right);
            if (head) head.localRotation = head0 * Quaternion.AngleAxis(Mathf.Sin(phase * 2f) * 3f * amp, Vector3.right);
            if (torso)
            {
                torso.localPosition = torsoP0 + Vector3.up * (Mathf.Abs(s) * 0.04f * amp);
                torso.localRotation = torso0 * Quaternion.AngleAxis(s * 3f * amp, Vector3.forward);
            }
        }

        private void Snap(float dt)
        {
            Vector3 origin = body.position + Vector3.up * 0.3f;
            if (!Ground.Ray(origin, 8f, out RaycastHit h, _enemyRoot)) return;
            float target = h.point.y + yOffset;
            _snapY = _hasSnap ? Mathf.Lerp(_snapY, target, 1f - Mathf.Exp(-12f * dt)) : target;
            _hasSnap = true;
            Vector3 p = transform.position; p.y = _snapY; transform.position = p;
        }
    }
}
