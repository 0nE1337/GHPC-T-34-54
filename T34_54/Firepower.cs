using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GHPC.Vehicle;
using GHPC.Weaponry;
using GHPC.Weapons;
using MelonLoader;
using UnityEngine;

namespace T34_54
{
    // The T-34 has no LoadoutManager; its rounds live in AmmoRack clips, so the
    // ammunition is converted by swapping the round definitions inside those clips.
    internal static class Firepower
    {
        const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        sealed class RoundDefinition
        {
            internal string Name;
            internal float Penetration;
            internal float Mass;
            internal float MuzzleVelocity;
            internal float? TntEquivalent;
        }

        static readonly RoundDefinition Apcbc = new RoundDefinition
        {
            Name = "BR-412D APCBC", Penetration = 239f, Mass = 15.88f, MuzzleVelocity = 895f,
        };
        static readonly RoundDefinition Apcr = new RoundDefinition
        {
            Name = "BR-412P APCR", Penetration = 224f, Mass = 8.53f, MuzzleVelocity = 1050f, TntEquivalent = 0f,
        };
        static readonly RoundDefinition He = new RoundDefinition
        {
            Name = "OF-412 HE", Penetration = 27f, Mass = 15.6f, MuzzleVelocity = 900f, TntEquivalent = 1.46f,
        };

        internal static bool ApplyGunDetails(Vehicle vehicle, bool final)
        {
            const string gunName = "100 mm Gun D-10T";
            const int targetRounds = 34;
            var manager = vehicle.GetComponent<WeaponsManager>();
            var info = manager?.Weapons?.FirstOrDefault(candidate =>
                candidate?.Weapon?.Feed?.LoadedClipType?.Name == Apcbc.Name);
            var weapon = info?.Weapon;
            var feed = weapon?.Feed;
            var rack = feed?.ReadyRack;
            var clip = feed?.LoadedClipType;
            var codexField = typeof(WeaponSystem).GetField("CodexEntry", AllInstance);
            var codex = weapon != null ? codexField?.GetValue(weapon) as WeaponSystemCodexScriptable : null;
            var marker = vehicle.GetComponent<T34_54ConversionMarker>();
            if (marker == null || weapon == null || codex == null)
            {
                if (final)
                    MelonLogger.Warning($"{T34_54Mod.FriendlyName}: could not identify the main gun for its D-10T name (marker={marker != null}, weapon={weapon != null}, codex={codex != null}).");
                return false;
            }

            if (marker.GunCodex == null)
            {
                var ownCodex = UnityEngine.Object.Instantiate(codex);
                ownCodex.name = "T3454_D10T";
                ownCodex.FriendlyName = gunName;
                ownCodex.CaliberMm = 100f;
                marker.GunCodex = ownCodex;
                codexField.SetValue(weapon, ownCodex);
                info.Name = gunName;
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: named the main gun {gunName}.");
            }

            if (!marker.ReloadAttempted)
            {
                marker.ReloadAttempted = true;
                ReloadSetup.Apply(feed);
            }

            if (marker.GunLoadConfigured) return true;
            var sourceAmmo = clip?.MinimalPattern?.FirstOrDefault()?.AmmoType;
            bool matchingType = rack?.ClipTypes != null && clip != null
                && rack.ClipTypes.Any(type => type != null && type.Equals(clip));
            bool sameCaliber(AmmoType.AmmoClip candidate)
            {
                var pattern = candidate?.MinimalPattern;
                var ammo = pattern?.FirstOrDefault()?.AmmoType;
                return candidate != null && candidate.Capacity == 1 && pattern?.Length == 1
                    && ammo != null && sourceAmmo != null && sourceAmmo.Caliber > 0f
                    && Mathf.Approximately(ammo.Caliber, sourceAmmo.Caliber);
            }
            bool safeTypes = rack?.ClipTypes != null && rack.ClipTypes.All(sameCaliber);
            bool safeStored = rack?.StoredClips != null && rack.StoredClips.All(sameCaliber);
            bool safeQueued = feed.QueuedClipType != null && feed.QueuedClipType.Equals(clip);
            if (rack == null || rack.UseVisibleRounds || clip == null || clip.Capacity != 1
                || !matchingType || !safeTypes || !safeStored || !safeQueued)
            {
                if (final)
                {
                    string describe(AmmoType.AmmoClip item)
                    {
                        var ammo = item?.MinimalPattern?.FirstOrDefault()?.AmmoType;
                        return $"{item?.Name ?? "null"} (capacity={item?.Capacity}, caliber={ammo?.Caliber}, round={ammo?.Name})";
                    }
                    string types = rack?.ClipTypes == null ? "missing" : string.Join(", ", rack.ClipTypes.Select(describe));
                    string stored = rack?.StoredClips == null ? "missing" : string.Join(", ", rack.StoredClips.Select(describe).Distinct());
                    MelonLogger.Warning($"{T34_54Mod.FriendlyName}: could not safely set the 34-round load (rack={rack != null}, visible={rack?.UseVisibleRounds}, matching type={matchingType}, safe types={safeTypes}, safe stored={safeStored}, matching queued={safeQueued}); types: {types}; stored: {stored}. Retained the existing load.");
                }
                return false;
            }

            int loaded = feed.CurrentClipRemainingCount;
            if (loaded < 0 || loaded > targetRounds)
            {
                if (final)
                    MelonLogger.Warning($"{T34_54Mod.FriendlyName}: invalid loaded round count {loaded}; retained the existing load.");
                return false;
            }

            var sources = rack.ClipTypes.Select(type => type.MinimalPattern[0].AmmoType).ToList();
            if (final)
                sources.AddRange(Resources.FindObjectsOfTypeAll<AmmoCodexScriptable>()
                    .Where(entry => entry != null && entry.AmmoType != null)
                    .Select(entry => entry.AmmoType));
            var apcrSource = sources.Where(IsApcrDonor)
                .OrderByDescending(ammo => Mathf.Approximately(ammo.Caliber, sourceAmmo.Caliber))
                .FirstOrDefault();
            var heSource = sources.Where(IsHeDonor)
                .OrderByDescending(ammo => Mathf.Approximately(ammo.Caliber, sourceAmmo.Caliber))
                .FirstOrDefault();
            var ballistics = BallisticComputerRepository.Instance;
            bool mixedLoad = apcrSource != null && heSource != null && ballistics != null && loaded <= 20;
            if (!mixedLoad && !final) return false;

            AmmoType.AmmoClip apcrClip = null;
            AmmoType.AmmoClip heClip = null;
            if (mixedLoad)
            {
                apcrClip = MakeDonorClip(apcrSource, Apcr, marker);
                heClip = MakeDonorClip(heSource, He, marker);
                ballistics.RegisterAmmoType(sourceAmmo);
                ballistics.RegisterAmmoType(apcrClip.MinimalPattern[0].AmmoType);
                ballistics.RegisterAmmoType(heClip.MinimalPattern[0].AmmoType);
            }
            else
            {
                string available = string.Join(", ", rack.ClipTypes.Select(type =>
                {
                    var ammo = type.MinimalPattern[0].AmmoType;
                    return $"{ammo.Name} (category={ammo.Category}, pen={ammo.RhaPenetration}, TNT={ammo.TntEquivalentKg})";
                }));
                MelonLogger.Warning($"{T34_54Mod.FriendlyName}: could not build the mixed load (APCR donor={apcrSource?.Name ?? "missing"}, HE donor={heSource?.Name ?? "missing"}, ballistics={ballistics != null}, loaded={loaded}); using 34 APCBC rounds. Rack rounds: {available}.");
            }

            rack.ClipCapacity = Math.Max(rack.ClipCapacity, targetRounds);
            rack.ClipTypes = mixedLoad ? new[] { clip, apcrClip, heClip } : new[] { clip };
            rack.StoredClips.Clear();
            int apCount = mixedLoad ? 20 : targetRounds;
            for (int i = loaded; i < apCount; i++)
                rack.StoredClips.Add(clip);
            if (mixedLoad)
                for (int i = 0; i < 7; i++)
                {
                    rack.StoredClips.Add(apcrClip);
                    rack.StoredClips.Add(heClip);
                }
            LoadoutSetup.Install(vehicle, weapon, rack, mixedLoad ? new[] { 20, 7, 7 } : new[] { targetRounds });
            marker.GunLoadConfigured = true;
            if (mixedLoad)
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: configured 34 rounds: 20 APCBC, 7 APCR and 7 HE (donors: {apcrSource.Name}, {heSource.Name}; {loaded} in feed, {rack.StoredClips.Count} stored).");
            else
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: configured {targetRounds} APCBC rounds ({loaded} in feed, {rack.StoredClips.Count} stored).");
            return true;
        }

        static bool IsApcrDonor(AmmoType ammo)
        {
            return ammo != null && ammo.Category == AmmoType.AmmoCategory.Penetrator
                && ammo.TntEquivalentKg == 0f && ammo.Name != null
                && (ammo.Name.IndexOf("APCR", StringComparison.OrdinalIgnoreCase) >= 0
                    || ammo.Name.IndexOf("BR-365P", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        static bool IsHeDonor(AmmoType ammo)
        {
            return ammo != null && ammo.Category == AmmoType.AmmoCategory.Explosive
                && ammo.RhaPenetration > 0f && ammo.RhaPenetration <= 40f
                && ammo.TntEquivalentKg >= 0.4f && ammo.Caliber >= 75f && ammo.Caliber <= 125f;
        }

        static AmmoType.AmmoClip MakeDonorClip(AmmoType source, RoundDefinition definition, T34_54ConversionMarker marker)
        {
            var ammo = Clone(source, definition);
            ammo.Caliber = 100f;
            ammo.SectionalArea = Mathf.PI * 0.05f * 0.05f;
            var codex = ScriptableObject.CreateInstance<AmmoCodexScriptable>();
            codex.name = $"ammo_T3454_{definition.Name}";
            codex.AmmoType = ammo;
            marker.AmmoCodices.Add(codex);
            return new AmmoType.AmmoClip { Name = definition.Name, Capacity = 1, MinimalPattern = new[] { codex } };
        }

        static void Dump(Vehicle vehicle)
        {
            var targets = new List<Component>();
            targets.AddRange(vehicle.GetComponentsInChildren<AmmoFeed>(true));
            targets.AddRange(vehicle.GetComponentsInChildren<AmmoRack>(true));
            targets.AddRange(vehicle.GetComponentsInChildren<WeaponSystem>(true));
            foreach (var target in targets)
            {
                var type = target.GetType();
                var lines = new List<string>();
                foreach (var field in type.GetFields(AllInstance | BindingFlags.DeclaredOnly))
                {
                    if (typeof(Delegate).IsAssignableFrom(field.FieldType)) continue;
                    object value;
                    try { value = field.GetValue(target); } catch { continue; }
                    string text = value == null ? "null"
                        : value is AmmoType ammo ? $"AmmoType({ammo.Name})"
                        : value is AmmoType.AmmoClip clip ? $"Clip({clip.Name}:{clip.MinimalPattern?.FirstOrDefault()?.AmmoType?.Name})"
                        : value is Array array ? $"{field.FieldType.Name}[{array.Length}]"
                        : value is System.Collections.ICollection collection ? $"{field.FieldType.Name}(count {collection.Count})"
                        : value.GetType().IsPrimitive || value is string ? value.ToString()
                        : value.GetType().Name;
                    lines.Add($"{field.Name}={text}");
                }
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: DUMP {type.Name}@{target.gameObject.name}: {string.Join("; ", lines)}");
            }
        }

        internal static bool Apply(Vehicle vehicle, bool final = true)
        {
            try
            {
                var racks = vehicle.GetComponentsInChildren<AmmoRack>(true);
                var clips = new List<AmmoType.AmmoClip>();
                void Collect(AmmoType.AmmoClip clip)
                {
                    if (clip != null && !clips.Any(known => ReferenceEquals(known, clip))) clips.Add(clip);
                }

                foreach (var rack in racks)
                {
                    foreach (var clip in Get<AmmoType.AmmoClip[]>(rack, "_clipTypes") ?? new AmmoType.AmmoClip[0])
                        Collect(clip);
                    foreach (var clip in Get<List<AmmoType.AmmoClip>>(rack, "StoredClips")
                        ?? Get<List<AmmoType.AmmoClip>>(rack, "<StoredClips>k__BackingField")
                        ?? new List<AmmoType.AmmoClip>())
                        Collect(clip);
                }
                foreach (var feed in vehicle.GetComponentsInChildren<AmmoFeed>(true))
                {
                    Collect(feed.LoadedClipType);
                    Collect(feed.QueuedClipType);
                }

                if (clips.Count == 0)
                {
                    if (final) Dump(vehicle);
                    return false;
                }

                var main = clips.Where(clip => clip.MinimalPattern != null && clip.MinimalPattern.Length > 0
                    && clip.MinimalPattern[0]?.AmmoType != null
                    && clip.MinimalPattern[0].AmmoType.RhaPenetration > 40f).ToList();
                var clipLog = new List<string>();
                foreach (var clip in clips)
                {
                    var source = clip.MinimalPattern?.FirstOrDefault()?.AmmoType;
                    clipLog.Add($"{T34_54Mod.FriendlyName}: clip '{clip.Name}' cap={clip.Capacity} round='{source?.Name}' cat={source?.Category} pen={source?.RhaPenetration} tnt={source?.TntEquivalentKg} v={source?.MuzzleVelocity}");
                }

                var sourceToNew = new Dictionary<AmmoType, AmmoType>();
                int swapped = 0;
                foreach (var clip in clips)
                {
                    var pattern = clip.MinimalPattern;
                    if (pattern == null) continue;
                    var replacement = new AmmoCodexScriptable[pattern.Length];
                    bool changed = false;
                    for (int i = 0; i < pattern.Length; i++)
                    {
                        replacement[i] = pattern[i];
                        var source = pattern[i]?.AmmoType;
                        var definition = source == null ? null : Classify(source);
                        if (definition == null) continue;
                        if (!sourceToNew.TryGetValue(source, out var converted))
                        {
                            converted = Clone(source, definition);
                            sourceToNew[source] = converted;
                        }
                        var codex = ScriptableObject.CreateInstance<AmmoCodexScriptable>();
                        codex.name = $"ammo_T3454_{definition.Name}";
                        codex.hideFlags = HideFlags.DontUnloadUnusedAsset;
                        codex.AmmoType = converted;
                        UnityEngine.Object.DontDestroyOnLoad(codex);
                        replacement[i] = codex;
                        changed = true;
                    }
                    if (!changed) continue;
                    clip.MinimalPattern = replacement;
                    clip.Name = replacement[0].AmmoType.Name;
                    swapped++;
                }

                foreach (var rack in racks) Invoke(rack, "RegenerateSlotIndices");

                foreach (var feed in vehicle.GetComponentsInChildren<AmmoFeed>(true))
                    ReplaceCurrent(feed, "<AmmoTypeInBreech>k__BackingField", sourceToNew);
                foreach (var weapon in vehicle.GetComponentsInChildren<WeaponSystem>(true))
                    ReplaceCurrent(weapon, "<CurrentAmmoType>k__BackingField", sourceToNew);
                foreach (var fireControl in vehicle.GetComponentsInChildren<FireControlSystem>(true))
                    if (fireControl.CurrentAmmoType != null
                        && sourceToNew.TryGetValue(fireControl.CurrentAmmoType, out var currentAmmo))
                        fireControl.CurrentAmmoType = currentAmmo;

                if (swapped == 0 && !final) return false;
                foreach (var line in clipLog) MelonLogger.Msg(line);
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: D-10T rounds applied to {swapped} clip(s) from {sourceToNew.Count} base round(s) ({main.Count} main-gun clip(s) found).");
                return swapped > 0;
            }
            catch (Exception exception)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: D-10T ammunition setup failed: {exception}");
                return false;
            }
        }

        static RoundDefinition Classify(AmmoType ammo)
        {
            if (ammo.MuzzleVelocity < 300f) return null;
            if (ammo.RhaPenetration > 40f)
            {
                return ammo.Name.IndexOf("APCR", StringComparison.OrdinalIgnoreCase) >= 0
                    || ammo.Name.IndexOf("BR-365P", StringComparison.OrdinalIgnoreCase) >= 0
                    ? Apcr
                    : Apcbc;
            }
            if (ammo.Category != AmmoType.AmmoCategory.ShapedCharge && ammo.TntEquivalentKg > 0f)
                return He;
            return null;
        }

        static AmmoType Clone(AmmoType source, RoundDefinition definition)
        {
            var ammo = new AmmoType();
            foreach (var field in typeof(AmmoType).GetFields(AllInstance))
                if (!field.IsLiteral && !field.IsInitOnly)
                    field.SetValue(ammo, field.GetValue(source));
            ammo.Name = definition.Name;
            ammo.RhaPenetration = definition.Penetration;
            ammo.Mass = definition.Mass;
            ammo.MuzzleVelocity = definition.MuzzleVelocity;
            if (definition.TntEquivalent.HasValue) ammo.TntEquivalentKg = definition.TntEquivalent.Value;
            ammo.ArmorOptimizations = new AmmoType.ArmorOptimization[0];
            return ammo;
        }

        static void ReplaceCurrent(object target, string field, Dictionary<AmmoType, AmmoType> map)
        {
            var info = target.GetType().GetField(field, AllInstance);
            if (info == null || !typeof(AmmoType).IsAssignableFrom(info.FieldType)) return;
            if (info.GetValue(target) is AmmoType current && map.TryGetValue(current, out var replacement))
                info.SetValue(target, replacement);
        }

        static T Get<T>(object target, string name) where T : class
        {
            var type = target.GetType();
            while (type != null)
            {
                var field = type.GetField(name, AllInstance | BindingFlags.DeclaredOnly);
                if (field != null) return field.GetValue(target) as T;
                var property = type.GetProperty(name, AllInstance | BindingFlags.DeclaredOnly);
                if (property != null) return property.GetValue(target, null) as T;
                type = type.BaseType;
            }
            return null;
        }

        static void Invoke(object target, string name)
        {
            target.GetType().GetMethod(name, AllInstance)?.Invoke(target, null);
        }
    }
}
