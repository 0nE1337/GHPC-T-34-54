using System.Linq;
using System.Reflection;
using GHPC.Crew;
using GHPC.Effects.Voices;
using GHPC.Mission;
using GHPC.Vehicle;
using GHPC.Weapons;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace T34_54
{
    internal static class VoiceSetup
    {
        static readonly FieldInfo Protocol = AccessTools.Field(typeof(CrewVoiceHandler), "_voiceProtocolLineData");
        static readonly FieldInfo AssignedPrefs = AccessTools.Field(typeof(CrewVoiceHandler), "_assignedAmmoPrefs");
        static readonly FieldInfo AmmoPrefs = AccessTools.Field(typeof(CrewVoiceHandler), "_ammoPrefs");
        static readonly FieldInfo Routine = AccessTools.Field(typeof(CrewVoiceHandler), "_voiceRoutine");
        static readonly FieldInfo Gunner = AccessTools.Field(typeof(CrewVoiceHandler), "_gunnerBrain");
        static readonly FieldInfo Loadout = AccessTools.Field(typeof(CrewVoiceHandler), "_loadoutManager");
        static readonly MethodInfo SetupPrefs = AccessTools.Method(typeof(CrewVoiceHandler), "SetupAmmoPrefs");
        static readonly MethodInfo SetupRoutine = AccessTools.Method(typeof(CrewVoiceHandler), "SetupComponentsForProtocol");
        static readonly MethodInfo SelectActors = AccessTools.Method(typeof(CrewVoiceHandler), "SelectVoiceActors");
        static AsyncOperationHandle<GameObject> _donor;
        static bool _loading;
        static bool _failed;
        static VoiceProtocolDataScriptable _sovietProtocol;

        internal static bool EnsureDonor(UnitPrefabLookupScriptable.UnitPrefabMetadata metadata)
        {
            if (_sovietProtocol != null) return true;
            if (_failed) return false;
            if (metadata?.PrefabReference == null || !metadata.PrefabReference.RuntimeKeyIsValid()) return false;
            if (!_loading)
            {
                _donor = Addressables.LoadAssetAsync<GameObject>(metadata.PrefabReference.RuntimeKey);
                _loading = true;
            }
            if (!_donor.IsDone) return false;
            if (_donor.Status == AsyncOperationStatus.Succeeded && _donor.Result != null)
            {
                var donor = _donor.Result.GetComponentInChildren<CrewVoiceHandler>(true);
                var protocol = donor != null ? donor.VoiceProtocolLineData : null;
                if (protocol != null && (protocol.VoiceProtocol == VoiceProtocol.ussr84
                    || protocol.VoiceProtocol == VoiceProtocol.ussrGeneric))
                {
                    _sovietProtocol = protocol;
                    MelonLogger.Msg($"{T34_54Mod.FriendlyName}: loaded Soviet crew voice protocol {protocol.VoiceProtocol} from T-80B.");
                    return true;
                }
            }
            MelonLogger.Error($"{T34_54Mod.FriendlyName}: could not load the Soviet crew voice protocol from T-80B: {_donor.OperationException}");
            _failed = true;
            return false;
        }

        internal static void Apply(Vehicle vehicle)
        {
            var handlers = vehicle.GetComponentsInChildren<CrewVoiceHandler>(true);
            if (_sovietProtocol == null || handlers.Length == 0 || Protocol == null || AssignedPrefs == null
                || AmmoPrefs == null || Routine == null || SetupPrefs == null || SetupRoutine == null || SelectActors == null)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: cannot configure Soviet crew voices (protocol={_sovietProtocol != null}, handlers={handlers.Length}).");
                return;
            }

            foreach (var handler in handlers)
            {
                bool alreadyStarted = Routine.GetValue(handler) != null;
                Protocol.SetValue(handler, _sovietProtocol);
                AssignedPrefs.SetValue(handler, null);
                AmmoPrefs.SetValue(handler, null);
                if (alreadyStarted)
                {
                    SetupPrefs.Invoke(handler, null);
                    SetupRoutine.Invoke(handler, null);
                    SelectActors.Invoke(handler, null);
                }
            }
            MelonLogger.Msg($"{T34_54Mod.FriendlyName}: configured Soviet crew voices on {handlers.Length} handler(s).");
        }

        internal static void WireReferences(Vehicle vehicle, CrewManager crew, LoadoutManager manager)
        {
            if (Gunner == null || Loadout == null)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: crew voice references are unavailable.");
                return;
            }
            var brain = crew.GetCrewBrain(CrewPosition.Gunner);
            foreach (var handler in vehicle.GetComponentsInChildren<CrewVoiceHandler>(true))
            {
                Loadout.SetValue(handler, manager);
                if (brain != null) Gunner.SetValue(handler, brain);
                else MelonLogger.Warning($"{T34_54Mod.FriendlyName}: gunner brain is not ready for crew voices.");
            }
        }
    }
}
