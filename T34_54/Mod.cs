using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.IO;
using GHPC;
using GHPC.AI;
using GHPC.Effects;
using GHPC.Equipment;
using GHPC.Mission;
using GHPC.Mission.Data;
using GHPC.PhysicsHelpers;
using GHPC.UI.Menu;
using GHPC.Utility;
using GHPC.Vehicle;
using HarmonyLib;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;
using UnityEngine.AddressableAssets;

[assembly: MelonInfo(typeof(T34_54.T34_54Mod), "T-34-54", "0.1.34", "0nE")]
[assembly: MelonGame("Radian Simulations LLC", "GHPC")]

namespace T34_54
{
    internal sealed class T34_54ConversionMarker : MonoBehaviour
    {
        internal WeaponSystemCodexScriptable GunCodex;
        internal bool GunLoadConfigured;
        internal bool ReloadAttempted;
        internal bool SightInstallFailed;
        internal Reticle.ReticleSO GunnerReticle;
        internal readonly List<GameObject> ArmorFollowers = new List<GameObject>();
        internal readonly List<GHPC.Weaponry.AmmoCodexScriptable> AmmoCodices = new List<GHPC.Weaponry.AmmoCodexScriptable>();
        internal readonly List<GHPC.Weaponry.AmmoClipCodexScriptable> LoadoutClips = new List<GHPC.Weaponry.AmmoClipCodexScriptable>();

        void OnDestroy()
        {
            foreach (var follower in ArmorFollowers)
                ArmorSetup.Release(follower);
            if (GunCodex != null) UnityEngine.Object.Destroy(GunCodex);
            if (GunnerReticle != null)
            {
                SightSetup.Release(GunnerReticle);
                UnityEngine.Object.Destroy(GunnerReticle);
            }
            foreach (var codex in AmmoCodices)
                if (codex != null) UnityEngine.Object.Destroy(codex);
            foreach (var clip in LoadoutClips)
                if (clip != null) UnityEngine.Object.Destroy(clip);
        }
    }

    [DefaultExecutionOrder(2100)]
    internal sealed class T34_54WheelAnimator : MonoBehaviour
    {
        sealed class Wheel
        {
            internal Transform Transform;
            internal float Radius;
            internal float Angle;
            internal Transform Bone;
            internal Vector3 RestPosition;
            internal Vector3 BoneRest;
            internal float BoneStartAngle;
        }

        sealed class Track
        {
            internal Renderer Renderer;
            internal MaterialPropertyBlock Properties;
            internal Vector2 Scale;
            internal Vector2 Offset;
            internal float Phase;
        }

        const float TrackTextureCyclesPerMetre = 1.34f;
        static readonly int MainTextureTransform = Shader.PropertyToID("_MainTex_ST");
        readonly List<Wheel> _wheels = new List<Wheel>();
        readonly List<Track> _tracks = new List<Track>();
        Rigidbody _body;
        Transform _vehicleRoot;

        internal void Initialize(Vehicle vehicle, Transform hullVisual, Transform baseHull, bool useNativeTracks)
        {
            _body = vehicle.GetComponent<Rigidbody>();
            _vehicleRoot = vehicle.transform;
            foreach (var filter in GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                var name = filter.transform.name;
                if (name.IndexOf("wheel_l_", StringComparison.OrdinalIgnoreCase) < 0
                    && name.IndexOf("wheel_r_", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                var extents = filter.sharedMesh.bounds.extents;
                _wheels.Add(new Wheel
                {
                    Transform = filter.transform,
                    Radius = Mathf.Max(0.05f, Mathf.Max(extents.y, extents.z)),
                    RestPosition = filter.transform.localPosition
                });
            }

            if (useNativeTracks && baseHull != null)
            {
                var bones = baseHull.GetComponentsInChildren<Transform>(true);
                foreach (var wheel in _wheels)
                {
                    string visualName = wheel.Transform.name;
                    string side = visualName.IndexOf("wheel_l_", StringComparison.OrdinalIgnoreCase) >= 0 ? "l" : "r";
                    string suffix = visualName.Substring(8);
                    string boneName;
                    if (suffix.StartsWith("front_", StringComparison.OrdinalIgnoreCase)) boneName = $"idler_{side}";
                    else if (suffix.StartsWith("drive_", StringComparison.OrdinalIgnoreCase)) boneName = $"sprocket_{side}";
                    else if (suffix.Length >= 3 && suffix[2] == '_' && int.TryParse(suffix.Substring(0, 2), out int number)
                        && number >= 1 && number <= 5) boneName = $"wheel_{side}_{number}";
                    else continue;
                    var matches = bones.Where(bone => bone.name == boneName).Take(2).ToArray();
                    if (matches.Length != 1) continue;
                    wheel.Bone = matches[0];
                    wheel.BoneRest = _vehicleRoot.InverseTransformPoint(wheel.Bone.position);
                    wheel.BoneStartAngle = BoneAngle(_vehicleRoot, wheel.Bone);
                    if (suffix.StartsWith("front_", StringComparison.OrdinalIgnoreCase) && transform.parent == _vehicleRoot)
                    {
                        wheel.RestPosition.z = wheel.BoneRest.z + TrackSetup.FitOffset(side == "l").z;
                        wheel.Transform.localPosition = wheel.RestPosition;
                    }
                }
                int followed = _wheels.Count(wheel => wheel.Bone != null);
                if (followed != _wheels.Count)
                    MelonLogger.Error($"{T34_54Mod.FriendlyName}: found native bones for {followed} of {_wheels.Count} wheels; unmatched wheels use speed-based animation.");
            }

            if (!useNativeTracks && hullVisual != null)
                foreach (var renderer in hullVisual.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!renderer.name.StartsWith("track_l_", StringComparison.OrdinalIgnoreCase)
                        && !renderer.name.StartsWith("track_r_", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var material = renderer.sharedMaterial;
                    if (material == null || !material.HasProperty("_MainTex")
                        || material.mainTexture == null || material.mainTexture.wrapModeV != TextureWrapMode.Repeat)
                    {
                        MelonLogger.Error($"{T34_54Mod.FriendlyName}: track '{renderer.name}' has no repeating main texture; leaving it static.");
                        continue;
                    }
                    _tracks.Add(new Track
                    {
                        Renderer = renderer,
                        Properties = new MaterialPropertyBlock(),
                        Scale = material.mainTextureScale,
                        Offset = material.mainTextureOffset
                    });
                }
            if (_body == null)
                MelonLogger.Warning($"{T34_54Mod.FriendlyName}: no vehicle Rigidbody; roadwheels and tracks will remain stationary.");
            else
                MelonLogger.Msg(useNativeTracks
                    ? $"{T34_54Mod.FriendlyName}: initialized {_wheels.Count} custom wheels with native track visuals."
                    : $"{T34_54Mod.FriendlyName}: speed-driven visuals enabled for {_wheels.Count} wheels and {_tracks.Count} track belts.");
            if (!useNativeTracks && _tracks.Count != 2)
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: expected two track belts, found {_tracks.Count}.");
        }

        static float BoneAngle(Transform root, Transform bone)
        {
            var forward = Quaternion.Inverse(root.rotation) * bone.rotation * Vector3.forward;
            return Mathf.Atan2(-forward.y, forward.z) * Mathf.Rad2Deg;
        }

        void LateUpdate()
        {
            if (_body == null || _vehicleRoot == null) return;
            foreach (var wheel in _wheels)
            {
                if (wheel.Transform == null) continue;
                if (wheel.Bone != null)
                {
                    wheel.Transform.localPosition = wheel.RestPosition
                        + _vehicleRoot.InverseTransformPoint(wheel.Bone.position) - wheel.BoneRest;
                    wheel.Transform.localRotation = Quaternion.AngleAxis(
                        BoneAngle(_vehicleRoot, wheel.Bone) - wheel.BoneStartAngle, Vector3.right);
                    continue;
                }
                float speed = Vector3.Dot(_body.GetPointVelocity(wheel.Transform.position), _vehicleRoot.forward);
                wheel.Angle = Mathf.Repeat(
                    wheel.Angle + speed / wheel.Radius * Mathf.Rad2Deg * Time.deltaTime,
                    360f);
                wheel.Transform.localRotation = Quaternion.AngleAxis(wheel.Angle, Vector3.right);
            }
            foreach (var track in _tracks)
            {
                if (track.Renderer == null) continue;
                float speed = Vector3.Dot(_body.GetPointVelocity(track.Renderer.bounds.center), _vehicleRoot.forward);
                track.Phase = Mathf.Repeat(track.Phase - speed * TrackTextureCyclesPerMetre * Time.deltaTime, 1f);
                track.Renderer.GetPropertyBlock(track.Properties);
                track.Properties.SetVector(MainTextureTransform,
                    new Vector4(track.Scale.x, track.Scale.y, track.Offset.x, track.Offset.y + track.Phase));
                track.Renderer.SetPropertyBlock(track.Properties);
            }
        }
    }

    internal sealed class T34_54HideBaseRenderers : MonoBehaviour
    {
        internal Renderer[] Renderers = new Renderer[0];

        void LateUpdate()
        {
            foreach (var renderer in Renderers)
                if (renderer != null && renderer.enabled)
                    renderer.enabled = false;
        }
    }

    internal sealed class T34_54Mod : MelonMod
    {
        internal const string UnitKey = "T3454";
        internal const string FriendlyName = "T-34-54";
        // Difference between the imported model's gun/turret pivots and the T-34 rig's pivots.
        internal static readonly Vector3 GunModelOffset = new Vector3(0f, 0.1645f, 0.1392f);
        const string BaseUnitKey = "T3485";
        const string SovietUnitKey = "T80B";
        const string BundleName = "t34_54";
        static AssetBundle _bundle;
        static GameObject _visual;
        static bool _enabled = true;
        static readonly FieldInfo UniqueName = AccessTools.Field(typeof(Unit), "_uniqueName");
        static readonly FieldInfo FriendlyNameField = AccessTools.Field(typeof(Unit), "_friendlyName");
        static readonly FieldInfo SpawnerCache = AccessTools.Field(typeof(UnitSpawner), "_prefabLookupCached");
        static readonly FieldInfo MenuCache = AccessTools.Field(typeof(MissionConfigMenuPanel), "_unitKeysByClassCached");
        static readonly FieldInfo ArmorTypeField = AccessTools.Field(typeof(UniformArmor), "_armorType");
        static readonly FieldInfo ArmorNameField = AccessTools.Field(typeof(UniformArmor), "_name");
        static readonly FieldInfo ColliderListField = AccessTools.Field(typeof(RaycastColliderGroup), "childColliders");
        static ArmorCodexScriptable _steelArmor;

        public override void OnInitializeMelon()
        {
            var settings = MelonPreferences.CreateCategory(FriendlyName);
            _enabled = settings.CreateEntry("Enabled", true).Value;
            if (!_enabled) return;

            string bundlePath = Path.Combine(MelonEnvironment.ModsDirectory, "T-34-54", BundleName);
            if (!File.Exists(bundlePath))
            {
                MelonLogger.Error($"{FriendlyName}: asset bundle not found: {bundlePath}");
                _enabled = false;
                return;
            }

            _bundle = AssetBundle.LoadFromFile(bundlePath);
            _visual = _bundle != null ? _bundle.LoadAsset<GameObject>("T34_54_visual") : null;
            if (_visual == null)
            {
                MelonLogger.Error($"{FriendlyName}: T34_54_visual is missing from {bundlePath}");
                _enabled = false;
                return;
            }
            _visual.hideFlags = HideFlags.DontUnloadUnusedAsset;

            HarmonyInstance.PatchAll(typeof(T34_54Mod).Assembly);
            MelonCoroutines.Start(RegisterWhenReady());
        }

        static IEnumerator RegisterWhenReady()
        {
            float started = Time.realtimeSinceStartup;
            bool warned = false;
            while (_enabled)
            {
                bool found = false;
                foreach (var lookup in Resources.FindObjectsOfTypeAll<UnitPrefabLookupScriptable>())
                    found |= Register(lookup);
                if (found) yield break;
                if (!warned && Time.realtimeSinceStartup - started >= 60f)
                {
                    warned = true;
                    MelonLogger.Warning($"{FriendlyName}: base unit '{BaseUnitKey}' or Soviet donor '{SovietUnitKey}' is not ready; will keep retrying.");
                }
                yield return new WaitForSecondsRealtime(1f);
            }
        }

        static bool Register(UnitPrefabLookupScriptable lookup)
        {
            if (lookup == null || lookup.AllUnits == null) return false;
            if (lookup.AllUnits.Any(unit => unit != null && unit.Name == UnitKey)) return true;

            var baseUnit = lookup.AllUnits.FirstOrDefault(unit => unit != null && unit.Name == BaseUnitKey);
            if (baseUnit == null || baseUnit.PrefabReference == null) return false;
            var sovietUnit = lookup.AllUnits.FirstOrDefault(unit => unit != null && unit.Name == SovietUnitKey);
            if (sovietUnit?.Army == null || !VoiceSetup.EnsureDonor(sovietUnit)) return false;
            if (!ArmorSetup.Prepare(lookup)) return false;
            if (!RoofMgSetup.Prepare(lookup)) return false;

            var units = lookup.AllUnits.ToList();
            units.Add(new UnitPrefabLookupScriptable.UnitPrefabMetadata
            {
                Name = UnitKey,
                FriendlyName = FriendlyName,
                PrefabReference = CopyReference(baseUnit.PrefabReference),
                BaseAmmoClipsReference = CopyReference(baseUnit.BaseAmmoClipsReference),
                UseDecalLayout = sovietUnit.UseDecalLayout,
                DecalLayout = sovietUnit.DecalLayout,
                Army = sovietUnit.Army,
                Class = baseUnit.Class,
                AlternativeClasses = baseUnit.AlternativeClasses,
                AllowInCustomizer = true,
            });
            lookup.AllUnits = units.ToArray();
            ClearSpawnerCache();
            ClearMenuCache();
            MelonLogger.Msg($"{FriendlyName}: registered on base unit {BaseUnitKey}.");
            return true;
        }

        static AssetReference CopyReference(AssetReference reference)
        {
            return reference == null
                ? null
                : new AssetReference(reference.AssetGUID) { SubObjectName = reference.SubObjectName };
        }

        static void ClearSpawnerCache()
        {
            foreach (var spawner in Resources.FindObjectsOfTypeAll<UnitSpawner>())
                SpawnerCache?.SetValue(spawner, null);
        }

        static void ClearMenuCache()
        {
            (MenuCache?.GetValue(null) as IDictionary)?.Clear();
        }

        static void Convert(Vehicle vehicle)
        {
            if (vehicle == null || _visual == null) return;
            if (vehicle.GetComponent<T34_54ConversionMarker>() != null) return;
            var marker = vehicle.gameObject.AddComponent<T34_54ConversionMarker>();
            VoiceSetup.Apply(vehicle);
            MelonCoroutines.Start(ApplyFirepowerWhenReady(vehicle));
            MelonCoroutines.Start(ApplySightWhenReady(vehicle));
            var root = vehicle.transform;
            var meshRoot = FindRigChild(root, "---MESH---");
            var hull = FindRigChild(meshRoot ?? root, "HULL");
            var turret = FindRigChild(hull, "TURRET");
            var gun = FindRigChild(turret, "GUN");
            var hullVisualParent = hull;
            if (meshRoot == null || hull == null || turret == null || gun == null)
            {
                var t34Rig = FindRigChild(root, "T34_rig");
                var t34Root = FindRigChild(t34Rig, "T34");
                if (t34Root != null)
                {
                    meshRoot = t34Rig ?? t34Root;
                    hull = FindRigChild(t34Root, "HULL");
                    turret = FindRigChild(hull, "TURRET");
                    gun = FindRigChild(turret, "MANTLET");
                    hullVisualParent = root;
                }
            }
            if (meshRoot == null || hull == null || turret == null || gun == null)
            {
                MelonLogger.Warning($"{FriendlyName}: base rig not found (mesh={meshRoot != null}, hull={hull != null}, turret={turret != null}, gun={gun != null}); keeping base visuals. Candidates: {DescribeRig(root)}");
                return;
            }

            var hullGroup = _visual.transform.Find("HULL");
            var turretGroup = _visual.transform.Find("TURRET");
            var gunGroup = _visual.transform.Find("GUN");
            if (hullGroup == null || turretGroup == null || gunGroup == null)
            {
                MelonLogger.Warning($"{FriendlyName}: bundle must contain HULL, TURRET and GUN groups; kept base visuals.");
                return;
            }

            var baseRenderers = meshRoot.GetComponentsInChildren<Renderer>(true)
                .Where(renderer => !(renderer is ParticleSystemRenderer)).ToArray();
            var visualRoot = UnityEngine.Object.Instantiate(_visual);
            visualRoot.name = FriendlyName + " visual";
            var wheelVisualGroup = visualRoot.transform.Find("WHEELS");
            var gunVisualGroup = visualRoot.transform.Find("GUN");
            var hullVisualGroup = visualRoot.transform.Find("HULL");
            var turretVisualGroup = visualRoot.transform.Find("TURRET");
            Attach(visualRoot.transform, hullVisualParent, "HULL");
            WeaponEffectsSetup.ApplyExhaust(vehicle, hullVisualGroup);
            Attach(visualRoot.transform, turret, "TURRET");
            Attach(visualRoot.transform, gun, "GUN");
            if (gunVisualGroup != null)
                gunVisualGroup.localPosition = GunModelOffset;
            else
                MelonLogger.Error($"{FriendlyName}: attached gun visual group not found; mantlet alignment was not applied.");
            Attach(visualRoot.transform, hullVisualParent, "WHEELS");
            var nativeTracks = TrackSetup.TryApply(vehicle, hullVisualGroup, baseRenderers);
            if (wheelVisualGroup != null)
                wheelVisualGroup.gameObject.AddComponent<T34_54WheelAnimator>().Initialize(vehicle, hullVisualGroup, hull, nativeTracks != null);
            MelonCoroutines.Start(WeaponEffectsSetup.ApplyWhenReady(vehicle, gun, gunVisualGroup, turretVisualGroup));
            ArmorSetup.FitHull(vehicle);
            ArmorSetup.Apply(vehicle, turret, gun, marker);
            ArmorSetup.RemoveUnsupportedTurretPeriscopes(vehicle, turret);
            CrewSetup.Apply(vehicle, turret);
            MelonCoroutines.Start(RoofMgSetup.ApplyWhenReady(vehicle, turret, turretVisualGroup, marker));
            UnityEngine.Object.Destroy(visualRoot);

            if (nativeTracks != null)
                baseRenderers = baseRenderers.Where(renderer => !nativeTracks.Contains(renderer)).ToArray();
            foreach (var renderer in baseRenderers)
                renderer.enabled = false;
            vehicle.gameObject.AddComponent<T34_54HideBaseRenderers>().Renderers = baseRenderers;

            MelonLogger.Msg($"{FriendlyName}: model groups attached; keeping {baseRenderers.Length} base rig renderers hidden.");
        }

        static IEnumerator ApplyFirepowerWhenReady(Vehicle vehicle)
        {
            for (int frame = 0; frame < 300; frame++)
            {
                if (vehicle == null) yield break;
                if (frame > 0 && Firepower.Apply(vehicle, false))
                {
                    for (int detailFrame = 0; detailFrame < 300; detailFrame++)
                    {
                        if (vehicle == null) yield break;
                        if (Firepower.ApplyGunDetails(vehicle, false)) yield break;
                        yield return null;
                    }
                    if (vehicle != null) Firepower.ApplyGunDetails(vehicle, true);
                    yield break;
                }
                yield return null;
            }
            if (vehicle != null) Firepower.Apply(vehicle);
        }

        static IEnumerator ApplySightWhenReady(Vehicle vehicle)
        {
            for (int frame = 0; frame < 650; frame++)
            {
                if (vehicle == null) yield break;
                if (SightSetup.Apply(vehicle, false)) yield break;
                if (vehicle.GetComponent<T34_54ConversionMarker>()?.SightInstallFailed == true) yield break;
                yield return null;
            }
            if (vehicle != null) SightSetup.Apply(vehicle);
        }

        static Transform FindRigChild(Transform parent, string name)
        {
            if (parent == null) return null;
            var direct = parent.Find(name);
            if (direct != null) return direct;
            for (int i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (string.Equals(child.name, name, StringComparison.OrdinalIgnoreCase)) return child;
            }
            for (int i = 0; i < parent.childCount; i++)
            {
                var found = FindRigChild(parent.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        static string DescribeRig(Transform root)
        {
            var relevant = root.GetComponentsInChildren<Transform>(true)
                .Where(node => node.name.IndexOf("MESH", StringComparison.OrdinalIgnoreCase) >= 0
                    || node.name.Equals("HULL", StringComparison.OrdinalIgnoreCase)
                    || node.name.Equals("TURRET", StringComparison.OrdinalIgnoreCase)
                    || node.name.Equals("GUN", StringComparison.OrdinalIgnoreCase))
                .Select(node =>
                {
                    var parts = new Stack<string>();
                    for (var current = node; current != null && current != root; current = current.parent)
                        parts.Push(current.name);
                    return string.Join("/", parts);
                })
                .Take(40)
                .ToArray();
            return relevant.Length > 0
                ? string.Join(" | ", relevant)
                : string.Join(", ", Enumerable.Range(0, root.childCount).Select(index => root.GetChild(index).name));
        }

        static HashSet<Component> InstallArmor(Vehicle vehicle, Transform hullGroup, Transform turretGroup, Transform hullBone, Transform turretBone)
        {
            if (ArmorTypeField == null || ArmorNameField == null || ColliderListField == null)
            {
                MelonLogger.Warning($"{FriendlyName}: GHPC armor or collider-group fields are unavailable; keeping base armor.");
                return null;
            }

            var hullTarget = ColliderGroup(vehicle, hullBone, "HULL COLLIDERS");
            var turretTarget = ColliderGroup(vehicle, turretBone, "TURRET COLLIDERS");
            var hullZones = ArmorMeshes(hullGroup, "DM_HULL_");
            var turretZones = ArmorMeshes(turretGroup, "DM_TURRET_");
            if (hullTarget == null || turretTarget == null || hullZones.Length == 0 || turretZones.Length == 0)
            {
                MelonLogger.Warning($"{FriendlyName}: custom armor setup lacks hull/turret meshes or collider groups; keeping base armor.");
                return null;
            }

            var installed = new HashSet<Component>();
            var created = new List<GameObject>();
            try
            {
                InstallArmorSet(vehicle, hullZones, hullTarget, "HULL", created, installed);
                InstallArmorSet(vehicle, turretZones, turretTarget, "TURRET", created, installed);
                return installed;
            }
            catch (Exception exception)
            {
                foreach (var piece in created)
                    if (piece != null) UnityEngine.Object.Destroy(piece);
                MelonLogger.Warning($"{FriendlyName}: custom armor installation failed; keeping base armor ({exception.GetType().Name}: {exception.Message}).");
                return null;
            }
        }

        static MeshFilter[] ArmorMeshes(Transform group, string prefix)
        {
            return group.GetComponentsInChildren<MeshFilter>(true)
                .Where(filter => filter.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && filter.sharedMesh != null
                    && filter.sharedMesh.triangles.Length > 0)
                .ToArray();
        }

        static Transform ColliderGroup(Vehicle vehicle, Transform bone, string token)
        {
            if (bone == null) return null;
            var follower = vehicle.GetComponentsInChildren<LateFollowTarget>(true)
                .SelectMany(target => target.LateFollowers)
                .FirstOrDefault(candidate => candidate != null
                    && candidate.FollowTarget == bone
                    && candidate.name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0);
            if (follower == null)
                follower = vehicle.GetComponentsInChildren<LateFollow>(true)
                    .FirstOrDefault(candidate => candidate.FollowTarget == bone
                        && candidate.name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0);
            if (follower != null) return follower.transform.Find("ARMOR") ?? follower.transform;
            var direct = vehicle.transform.Cast<Transform>()
                .FirstOrDefault(child => child.name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0);
            return direct != null ? direct.Find("ARMOR") ?? direct : null;
        }

        static void InstallArmorSet(
            Vehicle vehicle,
            MeshFilter[] zones,
            Transform target,
            string group,
            List<GameObject> created,
            HashSet<Component> installed)
        {
            if (target.GetComponentInParent<RaycastColliderGroup>(true) == null)
                throw new InvalidOperationException($"{group} collider group has no RaycastColliderGroup.");

            foreach (var zone in zones)
            {
                var piece = new GameObject(zone.name);
                piece.SetActive(false);
                piece.layer = 8;
                piece.tag = "Penetrable";
                piece.transform.position = zone.transform.position;
                piece.transform.rotation = zone.transform.rotation;
                piece.transform.SetParent(target, true);
                created.Add(piece);

                var collider = piece.AddComponent<MeshCollider>();
                collider.sharedMesh = zone.sharedMesh;
                collider.convex = false;

                var armor = piece.AddComponent<UniformArmor>();
                armor.ThicknessListed = UniformArmor.ThicknessMode.RHAE;
                armor.PrimarySabotRha = ArmorThickness(group, ZoneName(zone.name));
                armor.PrimaryHeatRha = armor.PrimarySabotRha;
                armor.SecondarySabotRha = armor.PrimarySabotRha;
                armor.SecondaryHeatRha = armor.PrimarySabotRha;
                armor.AngleMatters = true;
                ArmorTypeField.SetValue(armor, SteelArmor());
                ArmorNameField.SetValue(armor, $"{FriendlyName} {group.ToLowerInvariant()} {ZoneName(zone.name).ToLowerInvariant()}");
                installed.Add(armor);

                var aarTemplate = Resources.FindObjectsOfTypeAll<AarVisual>()
                    .FirstOrDefault(candidate => candidate != null && candidate.AarMaterial != null);
                if (aarTemplate != null)
                {
                    piece.AddComponent<MeshFilter>().sharedMesh = zone.sharedMesh;
                    piece.AddComponent<MeshRenderer>().sharedMaterials =
                        zone.transform.parent.GetComponentInChildren<MeshRenderer>(true).sharedMaterials;
                    var aar = piece.AddComponent<AarVisual>();
                    aar.RenderMode = aarTemplate.RenderMode;
                    aar.SwitchMaterials = aarTemplate.SwitchMaterials;
                    aar.PreserveLayerUntilAar = aarTemplate.PreserveLayerUntilAar;
                    aar.HideUntilAar = true;
                    aar.AarMaterial = aarTemplate.AarMaterial;
                }

                piece.SetActive(true);
                var visual = piece.GetComponent<AarVisual>();
                if (visual != null) visual.UpdateVisibility();
                RaycastColliderGroup.AddNewColliderSetToParentGroup(piece.transform);
            }
        }

        static string ZoneName(string objectName)
        {
            return objectName.Substring(objectName.LastIndexOf('_') + 1);
        }

        static float ArmorThickness(string group, string zone)
        {
            if (group == "HULL") return zone == "ROOF" || zone == "FLOOR" ? 20f : 45f;
            switch (zone)
            {
                case "FRONT": return 200f;
                case "SIDE": return 125f;
                case "REAR": return 52f;
                case "ROOF": return 30f;
                default: return 20f;
            }
        }

        static ArmorCodexScriptable SteelArmor()
        {
            if (_steelArmor != null) return _steelArmor;
            var type = new ArmorType
            {
                Name = "T-34-54 rolled armor",
                ThicknessSource = ArmorType.RhaSource.BHN,
                BHN = 313f,
                CanRicochet = true,
                NormalizesHits = true,
                CanShatterLongRods = true,
                HarderIsBetter = false,
                SpallAngleMultiplier = 1f,
                SpallPowerMultiplier = 1f,
                CrushThicknessModifier = 1f,
            };
            _steelArmor = ScriptableObject.CreateInstance<ArmorCodexScriptable>();
            _steelArmor.name = $"{FriendlyName} rolled armor";
            _steelArmor.ArmorType = type;
            _steelArmor.hideFlags = HideFlags.DontUnloadUnusedAsset;
            UnityEngine.Object.DontDestroyOnLoad(_steelArmor);
            return _steelArmor;
        }

        static void DisableBaseArmor(Vehicle vehicle, HashSet<Component> customArmor)
        {
            int disabled = 0;
            foreach (var armor in vehicle.GetComponentsInChildren<MonoBehaviour>(true).OfType<IArmor>().OfType<Component>())
            {
                if (customArmor.Contains(armor)) continue;
                if (armor is Behaviour behaviour) behaviour.enabled = false;
                foreach (var collider in armor.GetComponents<Collider>())
                {
                    collider.enabled = false;
                    foreach (var group in vehicle.GetComponentsInChildren<RaycastColliderGroup>(true))
                        if (ColliderListField.GetValue(group) is IList colliders)
                            colliders.Remove(collider);
                }
                foreach (var renderer in armor.GetComponents<Renderer>())
                    renderer.enabled = false;
                disabled++;
            }
            MelonLogger.Msg($"{FriendlyName}: disabled {disabled} base armor components.");
        }

        static int Attach(Transform instance, Transform bone, string groupName)
        {
            var group = instance.Find(groupName);
            if (group == null) return 0;
            group.SetParent(bone, false);
            group.localPosition = Vector3.zero;
            group.localRotation = Quaternion.identity;
            group.localScale = Vector3.one;
            return 1;
        }

        [HarmonyPatch(typeof(UnitSpawner), "GetMetadataByUniqueName")]
        static class LookupPatch
        {
            static void Prefix(UnitSpawner __instance, string __0)
            {
                if (!_enabled || !string.Equals(__0, UnitKey, StringComparison.OrdinalIgnoreCase)) return;
                var lookup = __instance != null ? __instance.PrefabLookup : null;
                if (lookup == null || lookup.AllUnits == null) return;
                if (Register(lookup)) SpawnerCache?.SetValue(__instance, null);
            }
        }

        [HarmonyPatch(typeof(UnitSpawner), nameof(UnitSpawner.SpawnUnit),
            new[] { typeof(string), typeof(UnitMetaData), typeof(WaypointHolder), typeof(Transform) })]
        static class SpawnPatch
        {
            static void Postfix(string __0, IUnit __result)
            {
                if (!_enabled || !string.Equals(__0, UnitKey, StringComparison.OrdinalIgnoreCase)) return;
                if (!(__result is Vehicle vehicle))
                {
                    MelonLogger.Warning($"{FriendlyName}: spawn returned no Vehicle.");
                    return;
                }

                UniqueName?.SetValue(vehicle, UnitKey);
                FriendlyNameField?.SetValue(vehicle, FriendlyName);
                try
                {
                    Convert(vehicle);
                }
                catch (Exception exception)
                {
                    MelonLogger.Error($"{FriendlyName}: conversion failed: {exception}");
                }
            }
        }

        [HarmonyPatch(typeof(MissionConfigMenuPanel), "GetUnitKeysByClass")]
        static class MenuPatch
        {
            static void Prefix(MissionConfigMenuPanel __instance)
            {
                if (!_enabled || __instance == null) return;
                foreach (var lookup in Resources.FindObjectsOfTypeAll<UnitPrefabLookupScriptable>())
                    Register(lookup);
            }
        }
    }
}
