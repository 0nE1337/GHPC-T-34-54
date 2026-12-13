using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GHPC;
using GHPC.Mission;
using GHPC.PhysicsHelpers;
using GHPC.Utility;
using GHPC.Vehicle;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace T34_54
{
    internal static class ArmorSetup
    {
        static readonly FieldInfo GroupColliders = AccessTools.Field(typeof(RaycastColliderGroup), "childColliders");
        static readonly FieldInfo Followers = AccessTools.Field(typeof(LateFollowTarget), "_lateFollowers");
        static readonly FieldInfo FollowRotation = AccessTools.Field(typeof(LateFollow), "_localRotShift");
        static AsyncOperationHandle<GameObject> _donor;
        static bool _loading;
        static bool _failed;
        static Transform _turretSource;
        static Transform _turretBone;
        static Transform _mantletSource;
        static Transform _gunBone;

        internal static bool Prepare(UnitPrefabLookupScriptable lookup)
        {
            if (_turretSource != null || _failed) return true;
            if (!_loading)
            {
                var metadata = lookup.AllUnits.FirstOrDefault(unit => unit != null && unit.Name == "T54A");
                if (metadata?.PrefabReference == null || !metadata.PrefabReference.RuntimeKeyIsValid())
                {
                    MelonLogger.Error($"{T34_54Mod.FriendlyName}: T-54A armor donor is unavailable; retaining T-34 turret armor.");
                    _failed = true;
                    return true;
                }
                _donor = Addressables.LoadAssetAsync<GameObject>(metadata.PrefabReference.RuntimeKey);
                _loading = true;
            }
            if (!_donor.IsDone) return false;
            if (_donor.Status == AsyncOperationStatus.Succeeded && _donor.Result != null)
            {
                var root = _donor.Result.transform;
                _turretSource = root.Find("TURRET ARMOR/model/Turret");
                _mantletSource = root.Find("GUN ARMOR/mantlet");
                _turretBone = _turretSource != null ? _turretSource.GetComponentInParent<LateFollow>(true)?.FollowTarget : null;
                _gunBone = _mantletSource != null ? _mantletSource.GetComponentInParent<LateFollow>(true)?.FollowTarget : null;
                if (ValidSource(_turretSource) && ValidSource(_mantletSource) && _turretBone != null && _gunBone != null)
                {
                    MelonLogger.Msg($"{T34_54Mod.FriendlyName}: loaded native T-54A turret and mantlet armor.");
                    return true;
                }
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: T-54A donor '{root.name}' validation: "
                    + $"turret [{DescribeSource(_turretSource, _turretBone)}]; "
                    + $"mantlet [{DescribeSource(_mantletSource, _gunBone)}]; "
                    + $"root children [{string.Join(", ", Enumerable.Range(0, root.childCount).Select(index => root.GetChild(index).name))}].");
            }
            MelonLogger.Error($"{T34_54Mod.FriendlyName}: T-54A armor donor is incompatible or failed to load ({_donor.OperationException}); retaining T-34 turret armor.");
            _turretSource = null;
            _failed = true;
            return true;
        }

        static bool ValidSource(Transform source)
        {
            var filter = source != null ? source.GetComponent<MeshFilter>() : null;
            var collider = source != null ? source.GetComponent<MeshCollider>() : null;
            return source != null && source.GetComponent<VariableArmor>() != null
                && filter != null && filter.sharedMesh != null && collider != null
                && collider.sharedMesh == filter.sharedMesh && !collider.convex;
        }

        static string DescribeSource(Transform source, Transform bone)
        {
            if (source == null) return "object missing";
            var filter = source.GetComponent<MeshFilter>();
            var collider = source.GetComponent<MeshCollider>();
            var follow = source.GetComponentInParent<LateFollow>(true);
            return $"armor={source.GetComponent<VariableArmor>() != null}, "
                + $"filter={filter != null}, mesh={filter != null && filter.sharedMesh != null}, "
                + $"collider={collider != null}, colliderMesh={collider != null && collider.sharedMesh != null}, "
                + $"sameMesh={filter != null && collider != null && filter.sharedMesh == collider.sharedMesh}, "
                + $"convex={collider != null && collider.convex}, "
                + $"follow={(follow != null ? follow.name : "none")}, bone={(bone != null ? bone.name : "none")}";
        }

        internal static void FitHull(Vehicle vehicle)
        {
            var root = vehicle.transform;
            var follower = root.GetComponent<LateFollowTarget>()?.LateFollowers
                .FirstOrDefault(f => f != null && f.FollowTarget == root
                    && f.transform.Find("T34_Hull_armour") != null);
            var armor = follower != null ? follower.transform.Find("T34_Hull_armour") : null;
            var front = armor != null ? armor.Find("front glacis") : null;
            var hatch = armor != null ? armor.Find("driver's hatch") : null;
            var shutters = armor != null ? armor.Find("shutters") : null;
            if (FollowRotation == null || front == null || front.GetComponent<VariableArmor>() == null
                || hatch == null || hatch.GetComponent<VariableArmor>() == null
                || shutters == null || shutters.GetComponent<VariableArmor>() == null)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: cannot safely identify hull front armor and follower "
                    + $"(rotation={FollowRotation != null}, follower={follower != null}, "
                    + $"glacis={front != null && front.GetComponent<VariableArmor>() != null}, "
                    + $"hatch={hatch != null && hatch.GetComponent<VariableArmor>() != null}, "
                    + $"shutters={shutters != null && shutters.GetComponent<VariableArmor>() != null}); "
                    + "leaving hull armor in its original position.");
                return;
            }

            var pieces = new[] { front, hatch, shutters };
            var oldPositions = pieces.Select(piece => piece.localPosition).ToArray();
            try
            {
                foreach (var piece in pieces)
                    ShiftFollowingPiece(piece, follower, new Vector3(0f, 0f, -0.35f));
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: moved the stock front glacis, driver's hatch and shutters 0.35 m rearward; side armor unchanged.");
            }
            catch (Exception exception)
            {
                for (int i = 0; i < pieces.Length; i++)
                    pieces[i].localPosition = oldPositions[i];
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: hull front fitting failed; restored original positions: {exception}");
                return;
            }
            RemoveMismatchedFrontAccessories(vehicle, armor);
            FitHullComponents(follower);
        }

        static void FitHullComponents(LateFollow follower)
        {
            var aar = follower.transform.Find("HULL AAR");
            var left = aar != null ? aar.Find("driver_periscope_a") : null;
            var right = aar != null ? aar.Find("driver_periscope_a001") : null;
            var machineGun = aar != null ? aar.Find("DT") : null;
            if (left == null || left.GetComponent<UniformArmor>() == null || left.GetComponent<MeshCollider>() == null
                || right == null || right.GetComponent<UniformArmor>() == null || right.GetComponent<MeshCollider>() == null
                || machineGun == null || machineGun.GetComponent<VariableArmor>() == null
                || machineGun.GetComponent<MeshCollider>() == null)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: cannot safely identify driver periscopes and hull machine-gun hitbox; leaving them in their original positions.");
                return;
            }

            var pieces = new[] { left, right, machineGun };
            var oldPositions = pieces.Select(piece => piece.localPosition).ToArray();
            try
            {
                ShiftFollowingPiece(left, follower, new Vector3(0f, 0f, -0.35f));
                ShiftFollowingPiece(right, follower, new Vector3(0f, 0f, -0.35f));
                ShiftFollowingPiece(machineGun, follower, new Vector3(-0.025f, -0.114f, 0f));
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: fitted the driver periscope and hull machine-gun hitboxes.");
            }
            catch (Exception exception)
            {
                for (int i = 0; i < pieces.Length; i++)
                    pieces[i].localPosition = oldPositions[i];
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: hull component fitting failed; restored original positions: {exception}");
            }
        }

        internal static void RemoveUnsupportedTurretPeriscopes(Vehicle vehicle, Transform turret)
        {
            var follower = turret.GetComponent<LateFollowTarget>()?.LateFollowers
                .FirstOrDefault(f => f != null && f.FollowTarget == turret
                    && f.transform.Find("TURRET AAR") != null
                    && f.transform.Find("T34_Turret_armour") != null);
            var aar = follower != null ? follower.transform.Find("TURRET AAR") : null;
            var armor = follower != null ? follower.transform.Find("T34_Turret_armour") : null;
            var internals = new[]
            {
                aar != null ? aar.Find("periscope_1") : null,
                aar != null ? aar.Find("periscope_002") : null,
                aar != null ? aar.Find("periscope_003") : null
            };
            var external = new[]
            {
                armor != null ? armor.Find("periscope commander") : null,
                armor != null ? armor.Find("periscope L") : null,
                armor != null ? armor.Find("periscope R") : null,
                armor != null ? armor.Find("periscopes") : null
            };
            var pieces = internals.Concat(external).ToArray();
            var group = vehicle.GetComponent<RaycastColliderGroup>();
            var colliders = group != null && GroupColliders != null
                ? GroupColliders.GetValue(group) as List<Collider> : null;
            if (colliders == null || pieces.Any(piece => piece == null
                || piece.GetComponent<UniformArmor>() == null || piece.GetComponent<MeshCollider>() == null
                || piece.GetComponent<GHPC.Equipment.DestructibleComponent>() != null)
                || internals.Any(piece => piece.GetComponent<AarVisual>() == null))
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: cannot safely identify unsupported turret periscopes or collider group; retaining the original hitboxes.");
                return;
            }

            var oldState = pieces.Select(piece => (piece, active: piece.gameObject.activeSelf, layer: piece.gameObject.layer)).ToArray();
            var oldColliders = pieces.SelectMany(piece => piece.GetComponentsInChildren<Collider>(true))
                .Select(collider => (collider, enabled: collider.enabled, registered: colliders.Contains(collider))).ToArray();
            try
            {
                foreach (var piece in pieces)
                    DisableOriginal(piece, colliders);
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: removed unsupported stock turret-periscope internals and exterior armor.");
            }
            catch (Exception exception)
            {
                foreach (var state in oldState)
                {
                    state.piece.gameObject.layer = state.layer;
                    state.piece.gameObject.SetActive(state.active);
                }
                foreach (var state in oldColliders)
                {
                    state.collider.enabled = state.enabled;
                    if (state.registered && !colliders.Contains(state.collider))
                        colliders.Add(state.collider);
                }
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: turret periscope removal failed; restored original hitboxes: {exception}");
            }
        }

        static void RemoveMismatchedFrontAccessories(Vehicle vehicle, Transform armor)
        {
            var splash = armor.Find("splash board");
            var track = armor.Find("spare track");
            var group = vehicle.GetComponent<RaycastColliderGroup>();
            var colliders = group != null && GroupColliders != null
                ? GroupColliders.GetValue(group) as List<Collider> : null;
            if (splash == null || splash.GetComponent<UniformArmor>() == null || splash.GetComponent<MeshCollider>() == null
                || track == null || track.GetComponent<UniformArmor>() == null || track.GetComponent<MeshCollider>() == null
                || colliders == null)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: cannot safely identify splash guard, spare-track armor or collider group; retaining the original front accessories.");
                return;
            }

            var pieces = new[] { splash, track };
            var oldState = pieces.Select(piece => (piece, active: piece.gameObject.activeSelf, layer: piece.gameObject.layer)).ToArray();
            var oldColliders = pieces.SelectMany(piece => piece.GetComponentsInChildren<Collider>(true))
                .Select(collider => (collider, enabled: collider.enabled, registered: colliders.Contains(collider))).ToArray();
            try
            {
                foreach (var piece in pieces)
                    DisableOriginal(piece, colliders);
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: removed the misaligned stock splash guard and spare-track hitboxes; the fitted front plate remains in place.");
            }
            catch (Exception exception)
            {
                foreach (var state in oldState)
                {
                    state.piece.gameObject.layer = state.layer;
                    state.piece.gameObject.SetActive(state.active);
                }
                foreach (var state in oldColliders)
                {
                    state.collider.enabled = state.enabled;
                    if (state.registered && !colliders.Contains(state.collider))
                        colliders.Add(state.collider);
                }
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: front accessory removal failed; restored the original hitboxes: {exception}");
            }
        }

        internal static void ShiftFollowingPiece(Transform piece, LateFollow follower, Vector3 shiftInBone)
        {
            var rotation = (Quaternion)FollowRotation.GetValue(follower);
            var parentInFollower = follower.transform.worldToLocalMatrix * piece.parent.localToWorldMatrix;
            var shiftInFollower = Quaternion.Inverse(rotation) * shiftInBone;
            piece.localPosition += parentInFollower.inverse.MultiplyVector(shiftInFollower);
        }

        internal static void Apply(Vehicle vehicle, Transform turret, Transform gun, T34_54ConversionMarker marker)
        {
            if (_turretSource == null || _mantletSource == null) return;
            var followers = turret.GetComponent<LateFollowTarget>()?.LateFollowers;
            var oldGroup = followers?.Where(f => f != null && f.FollowTarget == turret)
                .Select(f => f.transform.Find("T34_Turret_armour")).FirstOrDefault(t => t != null);
            var oldTurret = oldGroup != null ? oldGroup.Find("turret casting") : null;
            var oldMantlet = oldGroup != null ? oldGroup.Find("mantlet") : null;
            var oldTurretBarrel = oldGroup != null ? oldGroup.Find("gun barrel") : null;
            var gunFollower = gun.GetComponent<LateFollowTarget>()?.LateFollowers
                .FirstOrDefault(f => f != null && f.FollowTarget == gun
                    && f.transform.Find("gun barrel armor") != null
                    && f.transform.Find("mantlet armor") != null);
            var gunBarrel = gunFollower != null ? gunFollower.transform.Find("gun barrel armor") : null;
            var oldGunMantlet = gunFollower != null ? gunFollower.transform.Find("mantlet armor") : null;
            var group = vehicle.GetComponent<RaycastColliderGroup>();
            var colliders = group != null && GroupColliders != null
                ? GroupColliders.GetValue(group) as List<Collider> : null;
            if (oldTurret == null || oldTurret.GetComponent<VariableArmor>() == null
                || oldMantlet == null || oldMantlet.GetComponent<UniformArmor>() == null || colliders == null
                || oldTurretBarrel == null || oldTurretBarrel.GetComponent<UniformArmor>() == null
                || gunBarrel == null || gunBarrel.GetComponent<VariableArmor>() == null
                || oldGunMantlet == null || oldGunMantlet.GetComponent<VariableArmor>() == null
                || Followers == null || FollowRotation == null)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: cannot safely identify original turret, gun armor or collider group; retaining T-34 turret and gun armor.");
                return;
            }

            var created = new List<GameObject>();
            var oldPieces = new[] { oldTurret, oldMantlet, oldTurretBarrel, oldGunMantlet };
            var oldState = oldPieces.Select(piece => (piece, active: piece.gameObject.activeSelf, layer: piece.gameObject.layer)).ToArray();
            var oldColliders = oldPieces.SelectMany(piece => piece.GetComponentsInChildren<Collider>(true))
                .Select(collider => (collider, enabled: collider.enabled, registered: colliders.Contains(collider))).ToArray();
            var oldBarrelPosition = gunBarrel.localPosition;
            bool originalChanged = false;
            try
            {
                // Fit the later T-54A casting to the narrower, more rearward model.
                var shell = CreateFollower(turret, _turretSource, _turretBone,
                    new Vector3(0f, 0f, -0.2f), 0.9f, "turret", created);
                // The replacement gun mesh is below and behind the T-34's elevation pivot.
                var mantlet = CreateFollower(gun, _mantletSource, _gunBone,
                    new Vector3(0f, -0.35f, -0.2f) + T34_54Mod.GunModelOffset, 1.5f, "mantlet", created);
                foreach (var piece in new[] { shell, mantlet })
                {
                    var armor = piece.GetComponent<VariableArmor>();
                    if (armor == null || !armor.enabled || !ReferenceEquals(armor.Unit, vehicle))
                        throw new InvalidOperationException($"{piece.name} did not initialize on this vehicle");
                }

                RaycastColliderGroup.AddNewColliderSetToParentGroup(shell.transform);
                RaycastColliderGroup.AddNewColliderSetToParentGroup(mantlet.transform);
                if (!colliders.Contains(shell.GetComponent<Collider>()) || !colliders.Contains(mantlet.GetComponent<Collider>()))
                    throw new InvalidOperationException("new armor did not register with the vehicle collider group");
                originalChanged = true;
                ShiftFollowingPiece(gunBarrel, gunFollower, new Vector3(0f, -0.35f, 0.57f) + T34_54Mod.GunModelOffset);
                foreach (var piece in oldPieces)
                    DisableOriginal(piece, colliders);
                marker.ArmorFollowers.AddRange(created);
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: installed native T-54A turret and mantlet, removed duplicate old gun armor and fitted the gun-following barrel hitbox.");
            }
            catch (Exception exception)
            {
                if (originalChanged)
                {
                    gunBarrel.localPosition = oldBarrelPosition;
                    foreach (var state in oldState)
                    {
                        state.piece.gameObject.layer = state.layer;
                        state.piece.gameObject.SetActive(state.active);
                    }
                    foreach (var state in oldColliders)
                    {
                        state.collider.enabled = state.enabled;
                        if (state.registered && !colliders.Contains(state.collider))
                            colliders.Add(state.collider);
                    }
                }
                foreach (var holder in created)
                    if (holder != null)
                    {
                        foreach (var collider in holder.GetComponentsInChildren<Collider>(true))
                            colliders.Remove(collider);
                        Release(holder);
                    }
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: T-54A turret armor setup failed: {exception}");
            }
        }

        static GameObject CreateFollower(Transform bone, Transform source, Transform donorBone,
            Vector3 offset, float widthScale, string name, List<GameObject> created)
        {
            var holder = new GameObject($"{T34_54Mod.FriendlyName} {name} armor follow");
            created.Add(holder);
            holder.SetActive(false);
            holder.transform.SetParent(bone, false);
            var follow = holder.AddComponent<LateFollow>();
            follow.FollowTarget = bone;
            follow.ForceToRoot = true;

            var piece = UnityEngine.Object.Instantiate(source.gameObject, holder.transform, false);
            piece.name = $"T-54A {name} armor";
            var local = donorBone.worldToLocalMatrix * source.localToWorldMatrix;
            piece.transform.localPosition = (Vector3)local.GetColumn(3) + offset;
            piece.transform.localRotation = local.rotation;
            var scale = local.lossyScale;
            scale.x *= widthScale;
            piece.transform.localScale = scale;
            piece.layer = 8;
            piece.tag = "Penetrable";
            var renderer = piece.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.enabled = false;
                var aar = piece.AddComponent<AarVisual>();
                aar.HideUntilAar = true;
            }
            holder.SetActive(true);
            return piece;
        }

        static void DisableOriginal(Transform old, List<Collider> registered)
        {
            foreach (var collider in old.GetComponentsInChildren<Collider>(true))
            {
                registered.Remove(collider);
                collider.enabled = false;
            }
            old.gameObject.SetActive(false);
            old.gameObject.layer = 0;
        }

        internal static void Release(GameObject holder)
        {
            if (holder == null) return;
            var follow = holder.GetComponent<LateFollow>();
            var target = follow != null && follow.FollowTarget != null
                ? follow.FollowTarget.GetComponent<LateFollowTarget>() : null;
            if (target != null && Followers?.GetValue(target) is IList<LateFollow> followers)
                followers.Remove(follow);
            holder.SetActive(false);
            UnityEngine.Object.Destroy(holder);
        }
    }
}
