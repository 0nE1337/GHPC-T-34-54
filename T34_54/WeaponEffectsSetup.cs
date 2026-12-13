using System;
using System.Collections;
using System.Linq;
using GHPC.Camera;
using GHPC.Equipment.Optics;
using GHPC.Vehicle;
using GHPC.Weapons;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

namespace T34_54
{
    internal static class WeaponEffectsSetup
    {
        // The two groups' mesh vertices were baked relative to these different source pivots.
        static readonly Vector3 CoaxPivotShift = new Vector3(0f, -0.54f, -1.07f);

        internal static void ApplyExhaust(Vehicle vehicle, Transform hullVisual)
        {
            var left = vehicle.transform.Find("Particles/Exhaust T34 L");
            var right = vehicle.transform.Find("Particles/Exhaust T34 R");
            if (hullVisual == null || left == null || right == null
                || left.GetComponent<ParticleSystem>() == null || right.GetComponent<ParticleSystem>() == null)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: the model or stock exhaust emitters were not found; exhaust positions were not changed.");
                return;
            }

            left.position = hullVisual.TransformPoint(new Vector3(-0.4825f, 1.10f, -2.79f));
            right.position = hullVisual.TransformPoint(new Vector3(0.4825f, 1.10f, -2.79f));
            MelonLogger.Msg($"{T34_54Mod.FriendlyName}: aligned the engine exhaust emitters to the model's rear outlets.");
        }

        internal static IEnumerator ApplyWhenReady(Vehicle vehicle, Transform gun, Transform gunVisual, Transform turretVisual)
        {
            var barrel = FindMesh(gunVisual, "gun_barrel_");
            var coax = FindMesh(turretVisual, "bone_mg_gun_twin_");
            bool mainDone = !TryTip(barrel, out var barrelTip);
            var coaxTip = Vector3.zero;
            bool coaxDone = gunVisual == null || !TryTip(coax, out coaxTip);
            if (mainDone)
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: cannot identify the visible main-gun muzzle; stock effects were not moved.");
            if (coaxDone)
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: cannot identify the visible coaxial muzzle; stock MG position was not changed.");
            else
            {
                coax.transform.SetParent(gunVisual, false);
                coax.transform.localPosition = CoaxPivotShift;
                coax.transform.localRotation = Quaternion.identity;
            }

            for (int frame = 0; frame < 300 && (!mainDone || !coaxDone); frame++)
            {
                yield return null;
                if (vehicle == null || gun == null) yield break;
                var weapons = vehicle.GetComponent<WeaponsManager>()?.Weapons;
                if (weapons == null) continue;
                if (!mainDone)
                {
                    var main = weapons.FirstOrDefault(entry => entry != null && entry.Role == WeaponSystemRole.MainGun)?.Weapon;
                    var muzzle = main != null ? main.MuzzleIdentity : null;
                    var effects = muzzle != null ? muzzle.Find("GameObject") : null;
                    if (muzzle != null && muzzle.IsChildOf(gun) && effects != null
                        && !barrel.transform.IsChildOf(muzzle)
                        && muzzle.GetComponentInChildren<CameraSlot>(true) == null
                        && muzzle.GetComponentInChildren<UsableOptic>(true) == null
                        && effects.Find("Bore Evac FX Large") != null && effects.Find("105mm Muzzle Flash") != null)
                    {
                        muzzle.position = barrel.transform.TransformPoint(barrelTip);
                        effects.localPosition = Vector3.zero;
                        AddMuzzleSmoke(effects);
                        mainDone = true;
                        MelonLogger.Msg($"{T34_54Mod.FriendlyName}: aligned the main-gun firing origin and effects to the model's barrel tip.");
                    }
                }
                if (!coaxDone)
                {
                    var mg = weapons.FirstOrDefault(entry => entry != null && entry.Name == "7.62mm MG DT")?.Weapon;
                    var muzzle = mg != null ? mg.MuzzleIdentity : null;
                    if (muzzle != null && muzzle == mg.transform && muzzle.parent == gun)
                    {
                        muzzle.position = coax.transform.TransformPoint(coaxTip);
                        coaxDone = true;
                        MelonLogger.Msg($"{T34_54Mod.FriendlyName}: aligned the coaxial MG muzzle and effect to its gun model.");
                    }
                }
            }
            if (!mainDone)
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: main-gun muzzle and effects were unavailable or unsafe to move; their original positions were retained.");
            if (!coaxDone)
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: coaxial MG did not become ready; its original muzzle position was retained.");
        }

        static void AddMuzzleSmoke(Transform effects)
        {
            var bore = effects.Find("Bore Evac FX Large");
            var source = bore != null ? bore.Find("Side Gunsmoke") : null;
            var sourceParticles = source != null ? source.GetComponent<ParticleSystem>() : null;
            if (sourceParticles == null || source.GetComponent<ParticleSystemRenderer>() == null)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: the stock gun-smoke particle source was not found; retaining the existing muzzle effects.");
                return;
            }

            var puff = Object.Instantiate(source.gameObject, bore, false);
            puff.name = "T-34-54 muzzle smoke puff";
            puff.transform.localPosition = Vector3.zero;
            var particles = puff.GetComponent<ParticleSystem>();
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = particles.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 0.15f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1f, 2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.65f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 2.5f);
            var shape = particles.shape;
            shape.angle = 12f;
            shape.radius = 0.03f;
            var emission = particles.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 3, 5) });
            MelonLogger.Msg($"{T34_54Mod.FriendlyName}: added a short muzzle-smoke puff using the stock gun-smoke material.");
        }

        internal static MeshFilter FindMesh(Transform group, string prefix)
        {
            if (group == null) return null;
            var matches = group.GetComponentsInChildren<MeshFilter>(true)
                .Where(filter => filter.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        internal static bool TryTip(MeshFilter filter, out Vector3 tip)
        {
            tip = Vector3.zero;
            var mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null || !mesh.isReadable || mesh.vertexCount == 0) return false;
            float front = mesh.bounds.max.z;
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            foreach (var vertex in mesh.vertices)
            {
                if (vertex.z < front - 0.01f) continue;
                minX = Mathf.Min(minX, vertex.x);
                maxX = Mathf.Max(maxX, vertex.x);
                minY = Mathf.Min(minY, vertex.y);
                maxY = Mathf.Max(maxY, vertex.y);
            }
            if (float.IsInfinity(minX)) return false;
            tip = new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, front);
            return true;
        }
    }
}
