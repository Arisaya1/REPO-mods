using RepoModKit;
using UnityEngine;

namespace ToiletFrogMod
{
    /// <summary>
    /// Sits on every spawned toilet frog. Exactly one player holding it makes it far heavier (crawl speed);
    /// nobody or two or more holding it uses the lighter mass. Physics runs on the host, so the host's
    /// setting is what players feel.
    /// </summary>
    internal class HeavyCarry : MonoBehaviour
    {
        private PhysGrabObject _grabObject;
        private ValuableObject _valuable;
        private Rigidbody _body;
        private float _mass = -1f;
        private float _reportAt;

        private void Awake()
        {
            _grabObject = GetComponent<PhysGrabObject>();
            _valuable = GetComponent<ValuableObject>();
            _body = GetComponent<Rigidbody>();
            // private field, may not survive Instantiate: set it again on every copy
            if (_valuable != null) _valuable.dollarValueOverride = Plugin.DollarValue;
        }

        private void Start()
        {
            _reportAt = Time.time + 5f;
        }

        private void Update()
        {
            if (_reportAt <= 0f || Time.time < _reportAt) return;
            _reportAt = 0f;
            // one line to check in LogOutput.log that value and collider registration worked
            Kit.Info($"in level at {transform.position}: value ${(_valuable != null ? _valuable.dollarValueCurrent : -1f):0} " +
                     $"(configured ${Plugin.DollarValue}), mass {(_body != null ? _body.mass : -1f)}, " +
                     $"grab colliders {(_grabObject != null && _grabObject.colliders != null ? _grabObject.colliders.Count : 0)}");
        }

        private void FixedUpdate()
        {
            if (_grabObject == null || _body == null || _grabObject.playerGrabbing == null) return;

            int grabbers = 0;
            foreach (PhysGrabber g in _grabObject.playerGrabbing)
                if (g != null) grabbers++;

            float want = grabbers == 1 ? Plugin.MassOnePlayer : Plugin.MassTwoPlayers;
            if (!Mathf.Approximately(want, _mass))
            {
                _mass = want;
                _grabObject.massOriginal = want;   // what ResetMass() restores after a game override
                _body.mass = want;
                Kit.Info($"mass -> {want} ({grabbers} grabbing)");
            }
            else if (_grabObject.timerAlterMass <= 0f && !Mathf.Approximately(_body.mass, want))
            {
                _body.mass = want;   // something else wrote it and no timed override is running
            }
        }
    }
}
