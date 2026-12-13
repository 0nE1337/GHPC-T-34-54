using System.Linq;
using GHPC.Crew;
using GHPC.Utility;
using GHPC.Vehicle;
using MelonLoader;
using UnityEngine;

namespace T34_54
{
    internal static class CrewSetup
    {
        internal static void Apply(Vehicle vehicle, Transform turret)
        {
            MoveFigure(vehicle.transform, "Driver", new Vector3(0f, 0f, -0.3f));
            MoveFigure(turret, "Commander", new Vector3(0f, -0.35f, 0f));
        }

        static void MoveFigure(Transform bone, string name, Vector3 offset)
        {
            var followers = bone.GetComponent<LateFollowTarget>()?.LateFollowers;
            var matches = followers?.Where(follower => follower != null && follower.FollowTarget == bone)
                .Select(follower => (follower, figure: follower.transform.Find(name)))
                .Where(entry => entry.figure != null
                    && entry.figure.GetComponent<BodyPartComponentRegistry>() != null)
                .ToArray();
            if (matches == null || matches.Length != 1)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: cannot uniquely identify the {name} figure on {bone.name}; crew position unchanged.");
                return;
            }

            try
            {
                ArmorSetup.ShiftFollowingPiece(matches[0].figure, matches[0].follower, offset);
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: adjusted {name} figure and hit zones by {offset} in {bone.name} coordinates.");
            }
            catch (System.Exception exception)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: could not adjust the {name} figure: {exception}");
            }
        }
    }
}
