using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GHPC;
using GHPC.Camera;
using GHPC.Crew;
using GHPC.Equipment;
using GHPC.Equipment.Optics;
using GHPC.Mission;
using GHPC.Player;
using GHPC.Utility;
using GHPC.Vehicle;
using GHPC.Weapons;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace T34_54
{
    internal static class RoofMgSetup
    {
        static readonly FieldInfo SlotParent = AccessTools.Field(typeof(CameraSlot), "_reparentTarget");
        static readonly FieldInfo UnitSlots = AccessTools.Field(typeof(Unit), "_designatedCameraSlots");
        static readonly FieldInfo UnitStatuses = AccessTools.Field(typeof(Unit), "DamageStatuses");
        static readonly PropertyInfo UnitPlatforms = AccessTools.Property(typeof(Unit), nameof(Unit.AimablePlatforms));
        static readonly FieldInfo CameraSlots = AccessTools.Field(typeof(CameraManager), "_allCamSlots");
        static readonly MethodInfo RescanCamera = AccessTools.Method(typeof(CameraManager), "RescanCamSlots");
        static readonly FieldInfo RackClips = AccessTools.Field(typeof(GHPC.Weapons.AmmoRack), "_clipTypes");
        static readonly FieldInfo RackCounts = AccessTools.Field(typeof(GHPC.Weapons.AmmoRack), "_initialClipCounts");
        static AsyncOperationHandle<GameObject> _donor;
        static bool _loading;
        static bool _failed;
        static GameObject _source;

        static readonly Vector3 TraversePivot = new Vector3(0.29f, 0.88f, -0.30f);
        static readonly Vector3 ElevationPivot = new Vector3(0.29f, 1.04f, -0.30f);
        static readonly Vector3 SightPosition = new Vector3(0.29f, 1.48f, -0.43f);

        internal sealed class Station : MonoBehaviour
        {
            internal Vehicle Vehicle;
            internal WeaponSystemInfo Info;
            internal CameraSlot Slot;
            internal CameraSlot CommanderHead;
            internal Transform Traverse;
            internal Transform HorizontalVisual;
            internal Transform VerticalVisual;
            internal Transform OriginalParent;
            internal Vector3 HorizontalPosition, VerticalPosition;
            internal Quaternion HorizontalRotation, VerticalRotation;
            internal Vector3 HorizontalScale, VerticalScale;

            void OnDestroy()
            {
                if (HorizontalVisual != null && OriginalParent != null)
                    Restore(HorizontalVisual, OriginalParent, HorizontalPosition, HorizontalRotation, HorizontalScale);
                if (VerticalVisual != null && OriginalParent != null)
                    Restore(VerticalVisual, OriginalParent, VerticalPosition, VerticalRotation, VerticalScale);
                if (Traverse != null) Object.Destroy(Traverse.gameObject);
            }
        }

        internal static bool Prepare(UnitPrefabLookupScriptable lookup)
        {
            if (_source != null || _failed) return true;
            if (!_loading)
            {
                var donor = lookup.AllUnits.Where(unit => unit?.Name != null
                        && unit.Name.StartsWith("T64", StringComparison.OrdinalIgnoreCase)
                        && unit.PrefabReference != null && unit.PrefabReference.RuntimeKeyIsValid())
                    .OrderByDescending(unit => (unit.Name.StartsWith("T64B", StringComparison.OrdinalIgnoreCase) ? 2 : 0)
                        + (unit.Name.EndsWith("84", StringComparison.OrdinalIgnoreCase) ? 1 : 0))
                    .FirstOrDefault();
                if (donor == null)
                {
                    MelonLogger.Error($"{T34_54Mod.FriendlyName}: no T-64 roof-MG donor is available; the roof gun remains cosmetic.");
                    _failed = true;
                    return true;
                }
                _donor = Addressables.LoadAssetAsync<GameObject>(donor.PrefabReference.RuntimeKey);
                _loading = true;
            }
            if (!_donor.IsDone) return false;
            if (_donor.Status != AsyncOperationStatus.Succeeded || _donor.Result == null)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: roof-MG donor failed to load ({_donor.OperationException}); the roof gun remains cosmetic.");
                _failed = true;
                return true;
            }

            var root = _donor.Result.transform;
            var scripts = root.Cast<Transform>().FirstOrDefault(child => child.name.StartsWith("---CUPOLA SCRIPTS", StringComparison.Ordinal));
            if (scripts == null || !ValidSource(scripts))
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: T-64 roof-MG donor is incompatible; the roof gun remains cosmetic.");
                _failed = true;
                return true;
            }

            var store = new GameObject("T-34-54 roof MG donor");
            store.SetActive(false);
            Object.DontDestroyOnLoad(store);
            try
            {
                _source = Object.Instantiate(scripts.gameObject, store.transform, false);
                _source.name = "T-34-54 roof MG donor scripts";
                StripDonorBehaviours(_source);
                ScrubDonorReferences(_source, root);
                CopyRack(scripts, _source.transform);
                if (!ValidSource(_source.transform))
                    throw new InvalidOperationException("the copied station lost required components");
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: copied the native T-64 independent roof-MG station.");
            }
            catch (Exception exception)
            {
                Object.Destroy(store);
                _source = null;
                _failed = true;
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: roof-MG donor copy failed; the roof gun remains cosmetic: {exception}");
            }
            return true;
        }

        static bool ValidSource(Transform scripts)
        {
            var weapon = scripts.GetComponentsInChildren<WeaponSystem>(true).FirstOrDefault(w => w.name.Contains("NSV"));
            var fcs = scripts.GetComponentsInChildren<FireControlSystem>(true)
                .FirstOrDefault(f => f.LinkedWeaponSystems != null && f.LinkedWeaponSystems.Contains(weapon));
            return weapon != null && weapon.Feed != null && weapon.Feed.ReadyRack != null
                && weapon.Feed.ReadyRack.transform.IsChildOf(weapon.transform)
                && fcs != null && fcs.Mounts != null && fcs.Mounts.Length == 2
                && fcs.Mounts.All(mount => mount != null)
                && fcs.GetComponentInChildren<UsableOptic>(true)?.slot != null;
        }

        static void CopyRack(Transform source, Transform clone)
        {
            var original = source.GetComponentsInChildren<WeaponSystem>(true).Single(weapon => weapon.name.Contains("NSV"))
                .Feed.ReadyRack;
            var target = clone.GetComponentsInChildren<WeaponSystem>(true).Single(weapon => weapon.name.Contains("NSV"))
                .Feed.ReadyRack;
            var clips = original.ClipTypes;
            var counts = RackCounts?.GetValue(original) as int[];
            if (RackClips == null || clips == null || clips.Length == 0 || counts == null
                || counts.Length != clips.Length || clips.Any(clip => clip?.MinimalPattern == null
                    || clip.MinimalPattern.Length == 0 || clip.MinimalPattern.Any(round => round == null)))
                throw new InvalidOperationException($"the donor roof-MG ammunition rack is incomplete "
                    + $"(field={RackClips != null}, clips={clips?.Length ?? -1}, counts={counts?.Length ?? -1}, "
                    + $"rounds={clips?.FirstOrDefault()?.MinimalPattern?.Length ?? -1}, "
                    + $"firstRound={clips?.FirstOrDefault()?.MinimalPattern?.FirstOrDefault() != null})");
            RackClips.SetValue(target, clips.Select(clip => new AmmoType.AmmoClip
            {
                Name = clip.Name,
                Capacity = clip.Capacity,
                MinimalPattern = clip.MinimalPattern.ToArray()
            }).ToArray());
            RackCounts.SetValue(target, counts.ToArray());
        }

        static void StripDonorBehaviours(GameObject clone)
        {
            foreach (var behaviour in clone.GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour is Reparent || behaviour.GetType().Name == "AnimationFrameSyncer")
                    Object.DestroyImmediate(behaviour);
        }

        static void ScrubDonorReferences(GameObject clone, Transform donor)
        {
            bool Owned(Object value) => value != null
                && (value is Component component ? component.transform.IsChildOf(donor)
                    : value is GameObject go && go.transform.IsChildOf(donor));
            foreach (var component in clone.GetComponentsInChildren<MonoBehaviour>(true))
                for (var type = component.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                    foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (field.IsInitOnly || field.IsLiteral) continue;
                        if (typeof(Object).IsAssignableFrom(field.FieldType))
                        {
                            if (Owned(field.GetValue(component) as Object)) field.SetValue(component, null);
                        }
                        else if (field.FieldType.IsArray && typeof(Object).IsAssignableFrom(field.FieldType.GetElementType())
                            && field.GetValue(component) is Array values)
                            for (int i = 0; i < values.Length; i++)
                                if (Owned(values.GetValue(i) as Object)) values.SetValue(null, i);
                    }
        }

        internal static IEnumerator ApplyWhenReady(Vehicle vehicle, Transform turret, Transform visual, T34_54ConversionMarker marker)
        {
            if (_source == null) yield break;
            for (int frame = 0; frame < 650; frame++)
            {
                if (vehicle == null || turret == null || visual == null) yield break;
                var weapons = vehicle.GetComponent<WeaponsManager>();
                var crew = vehicle.GetComponent<CrewManager>();
                if (weapons?.Weapons != null && weapons.Weapons.Length >= 2
                    && crew?.CrewMembers != null
                    && crew.CrewMembers.Any(member => member?.Position == CrewPosition.Gunner
                        && member.Brain?.WeaponsModule?.Weapons != null)
                    && (marker.GunnerReticle != null || marker.SightInstallFailed))
                {
                    Apply(vehicle, turret, visual, weapons, crew);
                    yield break;
                }
                yield return null;
            }
            MelonLogger.Error($"{T34_54Mod.FriendlyName}: roof MG could not find the initialized weapons, crew and main sight; the roof gun remains cosmetic.");
        }

        static void Apply(Vehicle vehicle, Transform turret, Transform visual, WeaponsManager weapons, CrewManager crew)
        {
            var horizontal = WeaponEffectsSetup.FindMesh(visual, "bone_mg_aa_h_01_");
            var vertical = WeaponEffectsSetup.FindMesh(visual, "bone_mg_aa_v_01_");
            var gunnerSight = vehicle.GetComponentsInChildren<UsableOptic>(true)
                .FirstOrDefault(optic => optic.FCS == weapons.Weapons[0].FCS && optic.slot != null && !optic.slot.IsLinkedNightSight);
            if (horizontal == null || vertical == null || horizontal.transform.parent != visual
                || vertical.transform.parent != visual || !WeaponEffectsSetup.TryTip(vertical, out var muzzleTip)
                || gunnerSight?.slot == null || SlotParent == null || UnitSlots == null || UnitStatuses == null
                || UnitPlatforms == null || CameraSlots == null || RescanCamera == null)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: roof-MG meshes, sight or required game fields are unavailable; the roof gun remains cosmetic.");
                return;
            }

            var holder = new GameObject("T-34-54 roof MG setup");
            holder.SetActive(false);
            holder.transform.SetParent(vehicle.transform, false);
            GameObject scripts = null;
            Station station = null;
            var oldWeapons = weapons.Weapons;
            var oldPlatforms = vehicle.AimablePlatforms;
            var oldStatuses = (IDamageStatus[])UnitStatuses.GetValue(vehicle);
            var oldSlots = vehicle.DesignatedCameraSlots;
            var oldGunnerWeapons = gunnerSight.slot.ExclusiveWeapons;
            var night = gunnerSight.slot.LinkedNightSight;
            var oldNightWeapons = night != null ? night.ExclusiveWeapons : null;
            var addedTo = new List<CrewBrainWeaponsModule>();
            var cameraManager = PlayerInput.Instance != null && PlayerInput.Instance.CurrentPlayerUnit == vehicle
                ? CameraManager.Instance : null;
            var oldCameraSlots = cameraManager != null ? CameraSlots.GetValue(cameraManager) as CameraSlot[] : null;
            try
            {
                scripts = Object.Instantiate(_source, holder.transform, false);
                scripts.SetActive(false);
                CopyRack(_source.transform, scripts.transform);
                var gun = scripts.GetComponentsInChildren<WeaponSystem>(true).Single(w => w.name.Contains("NSV"));
                var fcs = scripts.GetComponentsInChildren<FireControlSystem>(true)
                    .Single(f => f.LinkedWeaponSystems != null && f.LinkedWeaponSystems.Contains(gun));
                var optic = fcs.GetComponentInChildren<UsableOptic>(true);
                var slot = optic.slot;
                var azimuth = fcs.Mounts[0];
                var elevation = fcs.Mounts[1];
                var rack = gun.Feed.ReadyRack;
                var round = rack.ClipTypes?.FirstOrDefault()?.MinimalPattern?.FirstOrDefault();
                if (round == null || gun.MuzzleIdentity != gun.transform || gun.Feed == null
                    || azimuth.gameObject != scripts || elevation == azimuth || slot == null)
                    throw new InvalidOperationException($"invalid donor station references (round={round != null}, "
                        + $"muzzle={gun.MuzzleIdentity != null}, muzzleIsGun={gun.MuzzleIdentity == gun.transform}, "
                        + $"feed={gun.Feed != null}, traverseIsRoot={azimuth.gameObject == scripts}, "
                        + $"distinctMounts={elevation != azimuth}, sight={slot != null})");

                var extraOptics = scripts.GetComponentsInChildren<UsableOptic>(true).Where(other => other != optic).ToArray();
                foreach (var extra in extraOptics) extra.gameObject.SetActive(false);
                elevation.gameObject.SetActive(false);
                gun.gameObject.SetActive(false);
                fcs.gameObject.SetActive(false);
                optic.gameObject.SetActive(false);
                optic.transform.SetParent(scripts.transform, false);

                var traverse = new GameObject("T-34-54 roof MG traverse").transform;
                traverse.SetParent(visual, false);
                traverse.localPosition = TraversePivot;
                var cradle = new GameObject("T-34-54 roof MG elevation").transform;
                cradle.SetParent(traverse, false);
                cradle.position = visual.TransformPoint(ElevationPivot);
                var reference = new GameObject("T-34-54 roof MG aim reference").transform;
                reference.SetParent(traverse, false);
                reference.position = visual.TransformPoint(SightPosition);
                var sight = new GameObject("T-34-54 roof MG sight").transform;
                sight.SetParent(cradle, false);
                sight.position = visual.TransformPoint(SightPosition);
                station = scripts.AddComponent<Station>();
                station.Vehicle = vehicle;
                station.Traverse = traverse;
                station.HorizontalVisual = horizontal.transform;
                station.VerticalVisual = vertical.transform;
                station.OriginalParent = visual;
                station.HorizontalPosition = horizontal.transform.localPosition;
                station.VerticalPosition = vertical.transform.localPosition;
                station.HorizontalRotation = horizontal.transform.localRotation;
                station.VerticalRotation = vertical.transform.localRotation;
                station.HorizontalScale = horizontal.transform.localScale;
                station.VerticalScale = vertical.transform.localScale;
                horizontal.transform.SetParent(traverse, true);
                vertical.transform.SetParent(cradle, true);

                azimuth.Transform = traverse;
                azimuth.HitZones = new GHPC.Equipment.DestructibleComponent[0];
                azimuth.ParentPlatform = null;
                elevation.Transform = cradle;
                elevation.HitZones = new GHPC.Equipment.DestructibleComponent[0];
                elevation.ParentPlatform = null;
                fcs.ReferenceTransform = reference;
                fcs.LinkedWeaponSystems = new[] { gun };
                fcs.Mounts = new[] { azimuth, elevation };
                optic.FCS = fcs;
                optic.LevelTransform = turret;
                optic.RegisteredAmmoTypes = new[] { round };
                slot.ExclusiveWeapons = new[] { gun };
                SlotParent.SetValue(slot, sight);
                slot.SlotToUseOnDestroy = vehicle.GetComponentsInChildren<CameraSlot>(true)
                    .FirstOrDefault(candidate => candidate.name == "commander head");
                station.CommanderHead = slot.SlotToUseOnDestroy;
                if (station.CommanderHead == null)
                    MelonLogger.Error($"{T34_54Mod.FriendlyName}: commander head camera was not found; roof-MG control from that view is unavailable.");
                var muzzle = vertical.transform.TransformPoint(muzzleTip);
                gun.transform.SetParent(cradle, false);
                gun.transform.position = muzzle;
                gun.transform.rotation = cradle.rotation;
                gun.DamageName = "DShKM";
                scripts.name = "T-34-54 commander MG station";
                scripts.transform.SetParent(vehicle.transform, false);
                scripts.SetActive(true);
                elevation.gameObject.SetActive(true);
                gun.gameObject.SetActive(true);
                fcs.gameObject.SetActive(true);
                optic.transform.SetParent(sight, false);
                optic.transform.localPosition = Vector3.zero;
                optic.transform.localRotation = Quaternion.identity;
                optic.gameObject.SetActive(true);

                var info = new WeaponSystemInfo
                {
                    Name = "12.7mm Machine Gun DShKM",
                    Role = WeaponSystemRole.RoofGun,
                    Weapon = gun,
                    FCS = fcs,
                    PreAimWeapon = WeaponSystemRole.MainGun,
                    PreAimAngleThreshold = 3f
                };
                station.Info = info;
                station.Slot = slot;
                weapons.Weapons = oldWeapons.Concat(new[] { info }).ToArray();
                UnitPlatforms.SetValue(vehicle, (oldPlatforms ?? new AimablePlatform[0]).Concat(new[] { azimuth, elevation }).ToArray());
                var statuses = oldStatuses ?? new IDamageStatus[0];
                var ours = new Component[] { azimuth, elevation, gun, gun.Feed, fcs, slot }
                    .OfType<IDamageStatus>().Where(status => !statuses.Contains(status)).ToArray();
                UnitStatuses.SetValue(vehicle, statuses.Concat(ours).ToArray());
                if (oldSlots != null && oldSlots.Length > 0) UnitSlots.SetValue(vehicle, oldSlots.Concat(new[] { slot }).ToArray());
                var gunnerWeapons = new[] { oldWeapons[0].Weapon, oldWeapons[1].Weapon };
                gunnerSight.slot.ExclusiveWeapons = gunnerWeapons;
                if (night != null) night.ExclusiveWeapons = gunnerWeapons;
                foreach (var member in crew.CrewMembers)
                {
                    var module = member?.Brain?.WeaponsModule;
                    if (member?.Position != CrewPosition.Gunner || module?.Weapons == null || module.Weapons.Contains(info)) continue;
                    module.Weapons.Add(info);
                    addedTo.Add(module);
                }
                if (addedTo.Count == 0) throw new InvalidOperationException("the player gunner's weapon list was not available");
                RoofMgBelt.TryAttach(vertical, gun);
                RefreshPlayerCamera(vehicle, slot);
                Object.Destroy(holder);
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: installed the independent commander DShKM station with its own sight, ammunition and muzzle.");
            }
            catch (Exception exception)
            {
                foreach (var module in addedTo)
                    if (station?.Info != null) module.Weapons.Remove(station.Info);
                weapons.Weapons = oldWeapons;
                UnitPlatforms.SetValue(vehicle, oldPlatforms);
                UnitStatuses.SetValue(vehicle, oldStatuses);
                UnitSlots.SetValue(vehicle, oldSlots);
                gunnerSight.slot.ExclusiveWeapons = oldGunnerWeapons;
                if (night != null) night.ExclusiveWeapons = oldNightWeapons;
                if (station != null) station.Slot = null;
                if (cameraManager != null && oldCameraSlots != null)
                {
                    try { RescanCamera.Invoke(cameraManager, new object[] { oldCameraSlots }); }
                    catch (Exception cameraException)
                    {
                        MelonLogger.Error($"{T34_54Mod.FriendlyName}: could not restore the original camera slots: {cameraException}");
                    }
                }
                if (scripts != null) { scripts.SetActive(false); Object.Destroy(scripts); }
                Object.Destroy(holder);
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: roof-MG setup failed; restored the original weapons and visuals: {exception}");
            }
        }

        static void RefreshPlayerCamera(Vehicle vehicle, CameraSlot slot)
        {
            var manager = CameraManager.Instance;
            if (manager == null || PlayerInput.Instance == null || PlayerInput.Instance.CurrentPlayerUnit != vehicle) return;
            var slots = CameraSlots.GetValue(manager) as CameraSlot[];
            if (slots == null || slots.Length == 0) return;
            RescanCamera.Invoke(manager, new object[] { slots.Contains(slot) ? slots : slots.Concat(new[] { slot }).ToArray() });
        }

        static void Restore(Transform part, Transform parent, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            part.SetParent(parent, false);
            part.localPosition = position;
            part.localRotation = rotation;
            part.localScale = scale;
        }

        [HarmonyPatch(typeof(CameraManager), "RescanCamSlots")]
        static class CameraSlotsPatch
        {
            static void Prefix(ref CameraSlot[] __0)
            {
                if (__0 == null || __0.Length == 0) return;
                var vehicle = __0.FirstOrDefault(slot => slot != null)?.GetComponentInParent<Vehicle>();
                var station = vehicle != null ? vehicle.GetComponentInChildren<Station>(true) : null;
                if (station?.Slot != null && !__0.Contains(station.Slot)) __0 = __0.Concat(new[] { station.Slot }).ToArray();
            }
        }

        static readonly FieldInfo FixedSlots = AccessTools.Field(typeof(CameraManager), "_allFixedCamSlots");
        static readonly FieldInfo FreeSlots = AccessTools.Field(typeof(CameraManager), "_allFreeLookCamSlots");
        static readonly FieldInfo ValidSlots = AccessTools.Field(typeof(CameraManager), "_validCamSlots");
        static readonly FieldInfo InteriorIndex = AccessTools.Field(typeof(CameraManager), "_interiorSlotIndex");
        static readonly FieldInfo ExteriorIndex = AccessTools.Field(typeof(CameraManager), "_exteriorSlotIndex");
        static CameraSlot _lastFixedSlot;

        static bool ContainsStation(IEnumerable<CameraSlot> slots)
        {
            var vehicle = slots?.FirstOrDefault(slot => slot != null)?.GetComponentInParent<Vehicle>();
            return vehicle != null && vehicle.GetComponentInChildren<Station>(true) != null;
        }

        [HarmonyPatch(typeof(CameraManager), "AttachCamToSlotDirect")]
        static class RememberSightPatch
        {
            static void Postfix(CameraSlot __0)
            {
                if (__0 != null && !__0.AllowFreeLook)
                    _lastFixedSlot = __0.IsLinkedNightSight && __0.LinkedDaySight != null ? __0.LinkedDaySight : __0;
            }
        }

        [HarmonyPatch(typeof(CameraManager), "ToggleCameraSlotSet")]
        static class CameraSetPatch
        {
            static bool Prepare() => FixedSlots != null && FreeSlots != null && InteriorIndex != null && ExteriorIndex != null;

            static void Prefix(CameraManager __instance)
            {
                bool entering = __instance.ExteriorMode;
                var slots = (CameraSlot[])(entering ? FixedSlots : FreeSlots).GetValue(__instance);
                if (slots == null || !ContainsStation(slots)) return;
                var usable = slots.Where(slot => slot != null && slot.IsAvailable).ToList();
                if (usable.Count == 0) return;
                var field = entering ? InteriorIndex : ExteriorIndex;
                int old = (int)field.GetValue(__instance);
                int index = entering && _lastFixedSlot != null ? usable.IndexOf(_lastFixedSlot) : old;
                if (index < 0 || index >= usable.Count) index = 0;
                if (index != old) field.SetValue(__instance, index);
            }
        }

        [HarmonyPatch(typeof(CameraManager), "ResetTempAttach")]
        static class CameraResetPatch
        {
            static bool Prepare() => ValidSlots != null && InteriorIndex != null && ExteriorIndex != null;

            static void Prefix(CameraManager __instance)
            {
                var slots = ValidSlots.GetValue(__instance) as List<CameraSlot>;
                if (slots == null || slots.Count == 0 || !ContainsStation(slots)) return;
                var field = __instance.ExteriorMode ? ExteriorIndex : InteriorIndex;
                int old = (int)field.GetValue(__instance);
                if (old >= 0 && old < slots.Count) return;
                int index = _lastFixedSlot != null ? slots.IndexOf(_lastFixedSlot) : -1;
                field.SetValue(__instance, index < 0 ? 0 : index);
            }
        }

        static bool _inPlayerInput;

        [HarmonyPatch(typeof(PlayerInput), "Update")]
        static class InputScopePatch
        {
            static void Prefix() => _inPlayerInput = true;
            static Exception Finalizer(Exception __exception) { _inPlayerInput = false; return __exception; }
        }

        [HarmonyPatch]
        static class PreventFreeLookFiringPatch
        {
            static IEnumerable<MethodBase> TargetMethods()
            {
                var type = typeof(CrewBrainWeaponsModule);
                return new[]
                {
                    AccessTools.Method(type, nameof(CrewBrainWeaponsModule.Fire), new[] { typeof(WeaponSystemRole), typeof(IUnit) }),
                    AccessTools.Method(type, nameof(CrewBrainWeaponsModule.AdjustAimByRatio), new[] { typeof(WeaponSystemRole), typeof(float), typeof(float) }),
                    AccessTools.Method(type, nameof(CrewBrainWeaponsModule.SetAimVector), new[] { typeof(WeaponSystemRole), typeof(Vector3), typeof(bool) })
                }.Where(method => method != null);
            }

            static bool Prefix(CrewBrainWeaponsModule __instance, WeaponSystemRole __0)
            {
                if (!_inPlayerInput || __0 != WeaponSystemRole.RoofGun) return true;
                var slot = CameraSlot.ActiveInstance;
                if (slot == null || !slot.AllowFreeLook || PlayerInput.Instance?.CurrentPlayerCrewBrain?.WeaponsModule != __instance) return true;
                var weapon = __instance.ActiveWeapon?.Weapon;
                var station = weapon != null ? weapon.GetComponentInParent<Vehicle>()?.GetComponentInChildren<Station>(true) : null;
                return station == null || station.Info?.Weapon != weapon || station.Slot == slot
                    || station.CommanderHead == slot;
            }
        }
    }
}
