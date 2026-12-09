using UnityEngine;

namespace WilsonMod
{
    /// <summary>
    /// Spawns a genuine R.E.P.O. explosion using a vanilla ParticleScriptExplosion (from the explosive
    /// grenade / mine item prefabs), with a full procedural fireball + shockwave + light fallback if
    /// no vanilla explosion prefab is loaded yet.
    /// </summary>
    internal static class WilsonExplosion
    {
        private static ParticleScriptExplosion _cachedSpawner;

        internal static void Spawn(Vector3 position, bool dealSplashDamage)
        {
            float size = Mathf.Max(0.4f, WilsonPlugin.ExplosionSize.Value);
            float forceMulti = Mathf.Max(0f, WilsonPlugin.ExplosionForce.Value);
            int splash = dealSplashDamage ? Mathf.Max(0, WilsonPlugin.ExplosionSplashDamage.Value) : 0;

            try { SemiFunc.CameraShake(4.5f, 0.55f); } catch { }

            ParticleScriptExplosion spawner = FindVanillaSpawner();
            if (spawner != null)
            {
                try
                {
                    spawner.Spawn(
                        position,
                        size,
                        splash,
                        splash,
                        forceMulti,
                        onlyParticleEffect: false,
                        disableSound: false,
                        shakeMultiplier: 2.2f,
                        investigateRadius: 24f);
                    WilsonPlugin.Log.LogInfo($"Spawned vanilla explosion at {position} (size={size:F1}, splash={splash}).");
                    return;
                }
                catch (System.Exception e)
                {
                    WilsonPlugin.Log.LogWarning($"Vanilla ParticleScriptExplosion.Spawn failed, using fallback: {e.Message}");
                }
            }

            SpawnProceduralFallback(position, size, forceMulti);
        }

        private static ParticleScriptExplosion FindVanillaSpawner()
        {
            if (_cachedSpawner != null && _cachedSpawner.explosionPrefab != null)
                return _cachedSpawner;

            // 1. Check StatsManager item dictionary for explosive grenade / mine prefabs.
            try
            {
                StatsManager stats = StatsManager.instance;
                if (stats != null && stats.itemDictionary != null)
                {
                    foreach (Item item in stats.itemDictionary.Values)
                    {
                        if (item == null || item.prefab == null)
                            continue;
                        GameObject prefab = null;
                        try { prefab = item.prefab.Prefab; } catch { }
                        if (prefab == null)
                            continue;

                        ParticleScriptExplosion pse = prefab.GetComponentInChildren<ParticleScriptExplosion>(true);
                        if (pse != null && pse.explosionPrefab != null)
                        {
                            _cachedSpawner = pse;
                            WilsonPlugin.Log.LogInfo($"Cached vanilla ParticleScriptExplosion from item '{item.name}'.");
                            return _cachedSpawner;
                        }
                    }
                }
            }
            catch { }

            // 2. Fallback: scan already-loaded ParticleScriptExplosion objects.
            try
            {
                foreach (ParticleScriptExplosion pse in Resources.FindObjectsOfTypeAll<ParticleScriptExplosion>())
                {
                    if (pse != null && pse.explosionPrefab != null)
                    {
                        _cachedSpawner = pse;
                        WilsonPlugin.Log.LogInfo($"Cached vanilla ParticleScriptExplosion from '{pse.gameObject.name}'.");
                        return _cachedSpawner;
                    }
                }
            }
            catch { }

            return null;
        }

        private static void SpawnProceduralFallback(Vector3 position, float size, float forceMulti)
        {
            WilsonPlugin.Log.LogInfo($"Spawning procedural fallback explosion at {position}.");

            var root = new GameObject("WilsonFallbackExplosion");
            root.transform.position = position;

            // Bright explosion flash light
            var lightGo = new GameObject("FlashLight");
            lightGo.transform.SetParent(root.transform, false);
            Light l = lightGo.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(1f, 0.55f, 0.15f);
            l.intensity = 12f;
            l.range = 12f * size;
            lightGo.AddComponent<FlashFade>();

            // Fiery burst particle system
            var psGo = new GameObject("FireBurst");
            psGo.transform.SetParent(root.transform, false);
            ParticleSystem ps = psGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.6f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 1.1f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3f * size, 9f * size);
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f * size, 0.9f * size);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.8f, 0.2f), new Color(0.95f, 0.25f, 0.05f));
            main.gravityModifier = 0.4f;

            var emission = ps.emission;
            emission.enabled = true;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 65) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.25f * size;

            var psr = psGo.GetComponent<ParticleSystemRenderer>();
            Shader s = Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default");
            if (s != null)
                psr.material = new Material(s);

            ps.Play();

            // Physics push on nearby loose objects
            if (forceMulti > 0f)
            {
                Collider[] cols = Physics.OverlapSphere(position, 5f * size);
                foreach (Collider c in cols)
                {
                    if (c == null || c.attachedRigidbody == null)
                        continue;
                    c.attachedRigidbody.AddExplosionForce(450f * forceMulti, position, 5f * size, 1.2f, ForceMode.Impulse);
                }
            }

            Object.Destroy(root, 3f);
        }

        private class FlashFade : MonoBehaviour
        {
            private Light _light;
            private float _t;

            private void Awake() { _light = GetComponent<Light>(); }

            private void Update()
            {
                if (_light == null) return;
                _t += Time.deltaTime;
                _light.intensity = Mathf.Lerp(12f, 0f, _t / 0.45f);
                if (_t >= 0.45f)
                    Destroy(gameObject);
            }
        }
    }
}
