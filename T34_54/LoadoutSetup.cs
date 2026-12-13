using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using GHPC.Crew;
using GHPC.Player;
using GHPC.Vehicle;
using GHPC.Weaponry;
using GHPC.Weapons;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using UnityEngine.AddressableAssets;
using WeaponAmmoRack = GHPC.Weapons.AmmoRack;

namespace T34_54
{
    internal static class LoadoutSetup
    {
        static readonly FieldInfo AmmoList = AccessTools.Field(typeof(LoadoutManager), "_loadedAmmoList");
        static readonly FieldInfo AmmoReference = AccessTools.Field(typeof(LoadoutManager), "_loadedAmmoTypes");
        static readonly FieldInfo Weapons = AccessTools.Field(typeof(LoadoutManager), "_weaponsManager");
        static readonly FieldInfo FeedManager = AccessTools.Field(typeof(AmmoFeed), "_loadoutManager");
        static readonly FieldInfo CrewManagerField = AccessTools.Field(typeof(CrewManager), "_loadoutManager");
        static readonly FieldInfo PlayerManager = AccessTools.Field(typeof(PlayerInput), "_loadoutManager");
        static PendingLoadout _pending;

        sealed class PendingLoadout
        {
            internal Vehicle Vehicle;
            internal WeaponsManager Weapons;
            internal WeaponAmmoRack Rack;
            internal VehicleAmmoListScriptable AmmoList;
            internal AmmoClipCodexScriptable[] Clips;
            internal int WeaponIndex;
            internal int[] Counts;
            internal bool AwakeCompleted;
        }

        [HarmonyPatch(typeof(LoadoutManager), "Awake")]
        static class InitializeBeforeAwake
        {
            static void Prefix(LoadoutManager __instance)
            {
                var pending = _pending;
                if (pending == null || __instance.gameObject != pending.Vehicle.gameObject) return;

                __instance.WeaponIndex = pending.WeaponIndex;
                __instance.FillAmmoOnStart = false;
                __instance.NoAmmoLogiReplacements = true;
                __instance.NoRestocking = true;
                __instance.LoadedAmmoTypes = pending.Clips;
                __instance.TotalAmmoCounts = (int[])pending.Counts.Clone();
                __instance.RackLoadouts = new[]
                {
                    new LoadoutManager.RackLoadout
                    {
                        Name = "T-34-54 ready rack",
                        Rack = pending.Rack,
                        AmmoCounts = (int[])pending.Counts.Clone(),
                        FixedChoices = new LoadoutManager.RackLoadoutFixedChoice[0],
                        ForbiddenAmmoIndices = new int[0]
                    }
                };
                AmmoList.SetValue(__instance, pending.AmmoList);
                AmmoReference.SetValue(__instance, new AssetReference(string.Empty));
                Weapons.SetValue(__instance, pending.Weapons);
            }

            static void Postfix(LoadoutManager __instance)
            {
                if (_pending != null && __instance.gameObject == _pending.Vehicle.gameObject)
                    _pending.AwakeCompleted = true;
            }
        }

        internal static bool Install(Vehicle vehicle, WeaponSystem weapon, WeaponAmmoRack rack, int[] counts)
        {
            if (AmmoList == null || AmmoReference == null || Weapons == null || FeedManager == null
                || CrewManagerField == null || PlayerManager == null)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: game loadout fields are unavailable; ammunition remains usable without a loadout manager.");
                return false;
            }
            var weapons = vehicle.GetComponent<WeaponsManager>();
            var crew = vehicle.GetComponent<CrewManager>();
            var marker = vehicle.GetComponent<T34_54ConversionMarker>();
            int weaponIndex = weapons?.Weapons == null ? -1 : Array.FindIndex(weapons.Weapons, entry => entry?.Weapon == weapon);
            if (vehicle.GetComponent<LoadoutManager>() != null || weaponIndex < 0 || crew == null || marker == null
                || rack?.ClipTypes == null || rack.ClipTypes.Length != counts.Length
                || weapon.Feed == null || rack.StoredClips == null
                || BallisticComputerRepository.Instance == null || _pending != null)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: cannot safely create the loadout manager (existing={vehicle.GetComponent<LoadoutManager>() != null}, weapon index={weaponIndex}, crew={crew != null}, marker={marker != null}, rack={rack != null}, clip types={rack?.ClipTypes?.Length}, counts={counts.Length}, ballistics={BallisticComputerRepository.Instance != null}, pending={_pending != null}).");
                return false;
            }

            for (int i = 0; i < counts.Length; i++)
            {
                var clip = rack.ClipTypes[i];
                int loaded = clip != null && clip.Equals(weapon.Feed.LoadedClipType)
                    ? weapon.Feed.CurrentClipRemainingCount : 0;
                if (clip == null || rack.GetCurrentStoredAmmoCount(clip) + loaded != counts[i])
                {
                    MelonLogger.Error($"{T34_54Mod.FriendlyName}: rack count for ammunition {i} does not match the requested loadout; the manager was not installed.");
                    return false;
                }
            }

            var clips = rack.ClipTypes.Select((clip, index) =>
            {
                var codex = ScriptableObject.CreateInstance<AmmoClipCodexScriptable>();
                codex.name = $"T3454_loadout_{index}";
                codex.ClipType = clip;
                marker.LoadoutClips.Add(codex);
                return codex;
            }).ToArray();
            var list = ScriptableObject.CreateInstance<VehicleAmmoListScriptable>();
            list.name = "T3454_ammo_list";
            list.AmmoClips = clips;
            var pending = new PendingLoadout
            {
                Vehicle = vehicle,
                Weapons = weapons,
                Rack = rack,
                AmmoList = list,
                Clips = clips,
                WeaponIndex = weaponIndex,
                Counts = counts
            };

            LoadoutManager manager = null;
            try
            {
                _pending = pending;
                manager = vehicle.gameObject.AddComponent<LoadoutManager>();
            }
            catch (Exception exception)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: failed to create the loadout manager: {exception}");
            }
            finally
            {
                _pending = null;
            }
            if (manager == null || !pending.AwakeCompleted)
            {
                if (manager != null) UnityEngine.Object.Destroy(manager);
                else UnityEngine.Object.Destroy(list);
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: loadout manager initialization did not complete; ammunition remains usable without it.");
                return false;
            }

            foreach (var feed in vehicle.GetComponentsInChildren<AmmoFeed>(true))
                FeedManager.SetValue(feed, manager);
            CrewManagerField.SetValue(crew, manager);
            if (crew.CrewMembers != null)
                foreach (var member in crew.CrewMembers)
                    if (member?.Brain?.WeaponsModule != null)
                        member.Brain.WeaponsModule.LoadoutManager = manager;
            VoiceSetup.WireReferences(vehicle, crew, manager);
            foreach (var player in UnityEngine.Object.FindObjectsOfType<PlayerInput>())
                if (player.CurrentPlayerUnit == vehicle)
                    PlayerManager.SetValue(player, manager);

            MelonLogger.Msg($"{T34_54Mod.FriendlyName}: installed the game loadout manager for weapon {weaponIndex} with {string.Join("/", counts)} rounds.");
            MelonCoroutines.Start(VerifyStarted(vehicle, manager, weapon));
            return true;
        }

        static IEnumerator VerifyStarted(Vehicle vehicle, LoadoutManager manager, WeaponSystem weapon)
        {
            yield return null;
            yield return null;
            if (vehicle == null || manager == null) yield break;
            var weapons = vehicle.GetComponent<WeaponsManager>();
            if (manager.CachedSnapshot.AllVisibleRounds == null
                || weapons == null || weapons.Weapons == null || manager.WeaponIndex < 0
                || manager.WeaponIndex >= weapons.Weapons.Length
                || !ReferenceEquals(Weapons.GetValue(manager), weapons)
                || manager.Weapon != weapon || manager.LoadedAmmoList?.AmmoClips == null)
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: loadout manager did not finish starting correctly.");
            else
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: loadout manager started and ammunition list is available.");
        }
    }
}
