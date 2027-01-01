using RepoModKit;
using UnityEngine;

namespace ChibiClub
{
    /// <summary>
    /// What every client has of a chibi or the girl: a root that the host's brain (or the network) moves,
    /// and a model under it that is grounded and animated here.
    /// </summary>
    internal abstract class Puppet : MonoBehaviour
    {
        internal int LevelKey;
        /// <summary>World point it points or looks at.</summary>
        internal Vector3 Aim;
        internal bool HasAim;
        internal float Speed { get; private set; }

        protected Rig Rig;
        protected Transform Model;
        /// <summary>The skinned model, or null while the rigid placeholder is worn.</summary>
        protected SkinBody Skin;

        private Vector3 _netPos, _last;
        private float _netYaw, _groundY;
        private bool _hasNet, _hasLast, _hasGround;

        protected void Attach(GameObject model, SkinBody skin)
        {
            Model = model.transform;
            Skin = skin;
            Rig = new Rig(Model);
            LevelKey = CurrentLevel();
        }

        internal static int CurrentLevel() => LevelGenerator.Instance != null ? LevelGenerator.Instance.GetInstanceID() : 0;

        internal void SetNet(Vector3 pos, float yaw)
        {
            _netPos = pos;
            _netYaw = yaw;
            _hasNet = true;
        }

        protected void Update()
        {
            if (!_hasNet || LevelState.IsHost) return;
            float ease = 1f - Mathf.Exp(-12f * Time.deltaTime);
            transform.position = (transform.position - _netPos).sqrMagnitude > 16f ? _netPos : Vector3.Lerp(transform.position, _netPos, ease);
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, _netYaw, 0f), ease);
        }

        protected void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || Model == null) return;

            Vector3 pos = transform.position;
            Vector3 delta = _hasLast ? pos - _last : Vector3.zero;
            delta.y = 0f;
            _last = pos;
            _hasLast = true;
            float raw = delta.magnitude / dt;
            Speed = raw > 12f ? 0f : Mathf.Lerp(Speed, raw, 1f - Mathf.Exp(-10f * dt));   // a warp is not running

            // the navmesh floats a little above or below the real floor
            float target = Ground.Ray(pos + Vector3.up * 0.5f, 1.5f, out RaycastHit hit) ? hit.point.y : pos.y;
            _groundY = _hasGround && Mathf.Abs(target - _groundY) < 1f ? Mathf.Lerp(_groundY, target, 1f - Mathf.Exp(-14f * dt)) : target;
            _hasGround = true;
            Vector3 p = Model.position;
            p.y = _groundY;
            Model.position = p;

            Animate(dt);
        }

        protected abstract void Animate(float dt);
    }
}
