using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GHPC.Equipment.Optics;
using GHPC.Vehicle;
using GHPC.Weaponry;
using GHPC.Weapons;
using HarmonyLib;
using MelonLoader;
using Reticle;
using UnityEngine;

namespace T34_54
{
    internal static class SightSetup
    {
        static readonly MethodInfo Clone = AccessTools.Method(typeof(object), "MemberwiseClone");
        static readonly FieldInfo BallisticComputer = AccessTools.Field(typeof(ReticleTree.VerticalBallistic), "bc");
        static readonly FieldInfo RendererField = AccessTools.Field(typeof(ReticleMesh), "SMR");
        static readonly FieldInfo ReticleCache = AccessTools.Field(typeof(ReticleMesh), "cachedReticles");
        static int _reticleSerial;

        internal static bool Apply(Vehicle vehicle, bool reportFailure = true)
        {
            var marker = vehicle.GetComponent<T34_54ConversionMarker>();
            var fcs = vehicle.GetComponentInChildren<FireControlSystem>(true);
            var optic = fcs != null ? fcs.MainOptic : null;
            if (optic?.slot != null && optic.slot.IsLinkedNightSight && optic.slot.LinkedDaySight != null)
                optic = optic.slot.LinkedDaySight.PairedOptic;
            var mesh = optic?.reticleMesh;
            var renderer = mesh != null ? mesh.GetComponent<SkinnedMeshRenderer>() : null;
            var weapon = vehicle.GetComponent<WeaponsManager>()?.Weapons?.Select(info => info?.Weapon)
                .FirstOrDefault(candidate => candidate?.Feed?.ReadyRack?.ClipTypes != null
                    && candidate.Feed.ReadyRack.ClipTypes.Any(clip => clip?.Name == "BR-412D APCBC"));
            var clips = weapon?.Feed?.ReadyRack?.ClipTypes;
            if (marker == null || !marker.GunLoadConfigured || optic?.slot == null || mesh?.reticleSO == null
                || renderer == null || clips == null || Clone == null || BallisticComputer == null
                || RendererField == null || BallisticComputerRepository.Instance == null)
            {
                if (reportFailure)
                    MelonLogger.Warning($"{T34_54Mod.FriendlyName}: sight or D-10T ammunition is not ready; retaining the base sight.");
                return false;
            }

            AmmoCodexScriptable Round(string name) => clips.FirstOrDefault(clip => clip?.Name == name)
                ?.MinimalPattern?.FirstOrDefault();
            var ap = Round("BR-412D APCBC");
            var apcr = Round("BR-412P APCR");
            var he = Round("OF-412 HE");
            if (ap?.AmmoType == null)
            {
                if (reportFailure) MelonLogger.Warning($"{T34_54Mod.FriendlyName}: APCBC sight ammunition is missing; retaining the base sight.");
                return false;
            }

            var host = mesh.reticleSO;
            var roots = host.planes?.SelectMany(plane => plane.elements).ToArray();
            var groups = roots?.OfType<ReticleTree.GroupBase>()
                .SelectMany(group => group.elements).OfType<ReticleTree.Angular>()
                .Where(group => group.name != null && group.name.StartsWith("Ammo", StringComparison.Ordinal))
                .ToDictionary(group => group.name);
            if (groups == null || !new[] { "Ammo1", "Ammo2", "Ammo3", "Ammo4" }.All(groups.ContainsKey)
                || groups.Values.Any(group => group.elements.OfType<ReticleTree.VerticalBallistic>().Count() != 1))
            {
                if (reportFailure) MelonLogger.Warning($"{T34_54Mod.FriendlyName}: the base reticle layout is incompatible; retaining the base sight.");
                return false;
            }

            var reticle = ScriptableObject.CreateInstance<ReticleSO>();
            reticle.name = $"T3454_TSh20_{++_reticleSerial}";
            reticle.lights = new List<ReticleTree.Light>(host.lights);
            reticle.planes = host.planes.Select(plane =>
            {
                var copy = (ReticleTree.FocalPlane)Clone.Invoke(plane, null);
                copy.elements = plane.elements.Select(element => CopyElement(element, null)).ToList();
                return copy;
            }).ToList();

            var copiedGroups = reticle.planes.SelectMany(plane => plane.elements)
                .OfType<ReticleTree.GroupBase>().SelectMany(group => group.elements)
                .OfType<ReticleTree.Angular>().Where(group => group.name != null && group.name.StartsWith("Ammo", StringComparison.Ordinal))
                .ToDictionary(group => group.name);
            SetScale(copiedGroups["Ammo2"], ap, "412D", "AP");
            if (he?.AmmoType != null) SetScale(copiedGroups["Ammo1"], he, "HE", "");
            else RemoveScale(reticle, copiedGroups["Ammo1"]);
            if (apcr?.AmmoType != null) SetScale(copiedGroups["Ammo3"], apcr, "APCR", "412P");
            else RemoveScale(reticle, copiedGroups["Ammo3"]);

            var oldReticle = mesh.reticleSO;
            mesh.reticleSO = reticle;
            renderer.sharedMesh = null;
            RendererField.SetValue(mesh, null);
            mesh.Load();
            if (renderer.sharedMesh == null)
            {
                mesh.reticleSO = oldReticle;
                RendererField.SetValue(mesh, null);
                mesh.Load();
                UnityEngine.Object.Destroy(reticle);
                marker.SightInstallFailed = true;
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: adapted sight mesh failed to build; restored the base sight.");
                return false;
            }

            marker.GunnerReticle = reticle;
            if (fcs.CurrentWeaponSystem == weapon && weapon.CurrentAmmoType != null
                && fcs.CurrentAmmoType != weapon.CurrentAmmoType)
            {
                fcs.CurrentAmmoType = weapon.CurrentAmmoType;
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: synchronized fire-control ammunition with the main gun.");
            }
            mesh.SetRange(fcs.CurrentAmmoType, new LinearLength(fcs.ReportedRange), true);
            if (optic.slot.FovIndex != 0) optic.slot.CycleZoom(false, true);
            optic.slot.DefaultFov = 16f;
            optic.slot.OtherFovs = new float[0];
            optic.slot.AllowFreeZoom = false;
            optic.slot.fovAspect = true;
            optic.slot.ForceUpdateFov();
            MelonLogger.Msg($"{T34_54Mod.FriendlyName}: adapted the TSh-16 reticle to D-10T ballistics and a fixed approximate TSh-20 4x/16-degree sight (fire control: {fcs.CurrentAmmoType?.Name ?? "none"}; gun: {weapon.CurrentAmmoType?.Name ?? "none"}).");
            return true;
        }

        internal static void Release(ReticleSO reticle)
        {
            if (ReticleCache?.GetValue(null) is IDictionary cache) cache.Remove(reticle.name);
        }

        static ReticleTree.TransformElement CopyElement(ReticleTree.TransformElement source, ReticleTree.TransformElement parent)
        {
            var copy = (ReticleTree.TransformElement)Clone.Invoke(source, null);
            copy.parent = parent;
            if (source.position != null)
                copy.position = (ReticleTree.Position)Clone.Invoke(source.position, null);
            if (source is ReticleTree.GroupBase group && copy is ReticleTree.GroupBase copiedGroup)
                copiedGroup.elements = group.elements.Select(element => CopyElement(element, copiedGroup)).ToList();
            return copy;
        }

        static void SetScale(ReticleTree.Angular group, AmmoCodexScriptable round, string first, string second)
        {
            var ballistic = group.elements.OfType<ReticleTree.VerticalBallistic>().Single();
            ballistic.projectile = round;
            BallisticComputer.SetValue(ballistic, null);
            ballistic.UpdateBC();
            var labels = group.elements.OfType<ReticleTree.Text>().ToArray();
            if (labels.Length > 0) labels[0].text = first;
            if (labels.Length > 1) labels[1].text = second;
            if (group.name == "Ammo1" && labels.Length > 0) labels[0].position.x = 0f;
        }

        static void RemoveScale(ReticleSO reticle, ReticleTree.Angular scale)
        {
            foreach (var group in reticle.planes.SelectMany(plane => plane.elements).OfType<ReticleTree.GroupBase>())
                group.elements.Remove(scale);
        }
    }
}
