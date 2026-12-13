using System;
using System.Collections.Generic;
using System.Linq;
using GHPC.Vehicle;
using MelonLoader;
using NWH.VehiclePhysics;
using UnityEngine;

namespace T34_54
{
    [DefaultExecutionOrder(2000)]
    internal sealed class T34_54TrackFollowers : MonoBehaviour
    {
        internal sealed class Bone
        {
            internal Transform Source;
            internal Transform Proxy;
            internal Vector3 Offset;
        }

        internal Transform VehicleRoot;
        internal readonly List<Bone> Bones = new List<Bone>();

        internal void Place()
        {
            foreach (var bone in Bones)
                if (bone.Source != null && bone.Proxy != null && VehicleRoot != null)
                    bone.Proxy.localPosition = bone.Source.InverseTransformVector(VehicleRoot.TransformVector(bone.Offset));
        }

        void LateUpdate() => Place();

        void OnDestroy()
        {
            foreach (var bone in Bones)
                if (bone.Proxy != null)
                    UnityEngine.Object.Destroy(bone.Proxy.gameObject);
        }
    }

    internal static class TrackSetup
    {
        internal static Vector3 FitOffset(bool left) => new Vector3(left ? -0.03f : 0.03f, -0.015f, -0.322f);

        internal static Renderer[] TryApply(Vehicle vehicle, Transform hullVisual, Renderer[] baseRenderers)
        {
            var tracks = vehicle.GetComponent<VehicleController>()?.tracks;
            var left = tracks?.leftTrackRenderer as SkinnedMeshRenderer;
            var right = tracks?.rightTrackRenderer as SkinnedMeshRenderer;
            var custom = hullVisual != null ? hullVisual.GetComponentsInChildren<MeshRenderer>(true) : new MeshRenderer[0];
            var leftCustom = custom.Where(renderer => renderer.name.StartsWith("track_l_", StringComparison.OrdinalIgnoreCase)).ToArray();
            var rightCustom = custom.Where(renderer => renderer.name.StartsWith("track_r_", StringComparison.OrdinalIgnoreCase)).ToArray();
            bool valid(SkinnedMeshRenderer skin) => skin != null && skin.sharedMesh != null
                && skin.gameObject.activeInHierarchy && baseRenderers.Contains(skin)
                && skin.bones != null && skin.bones.Length > 0 && skin.bones.All(bone => bone != null);
            if (tracks == null || !tracks.trackedVehicle || left == right || !valid(left) || !valid(right)
                || leftCustom.Length != 1 || rightCustom.Length != 1)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: cannot safely identify both native skinned tracks and custom belts; keeping the custom track visuals.");
                return null;
            }

            var native = new[] { left, right };
            var oldBones = native.Select(skin => skin.bones).ToArray();
            var oldBounds = native.Select(skin => skin.localBounds).ToArray();
            var oldNativeEnabled = native.Select(skin => skin.enabled).ToArray();
            var customTracks = new[] { leftCustom[0], rightCustom[0] };
            var oldCustomEnabled = customTracks.Select(renderer => renderer.enabled).ToArray();
            var follower = vehicle.gameObject.AddComponent<T34_54TrackFollowers>();
            follower.VehicleRoot = vehicle.transform;
            try
            {
                for (int side = 0; side < native.Length; side++)
                {
                    var offset = FitOffset(side == 0);
                    var fitted = new Transform[oldBones[side].Length];
                    for (int i = 0; i < fitted.Length; i++)
                    {
                        var source = oldBones[side][i];
                        var proxy = new GameObject($"{T34_54Mod.FriendlyName} track bone").transform;
                        proxy.SetParent(source, false);
                        follower.Bones.Add(new T34_54TrackFollowers.Bone { Source = source, Proxy = proxy, Offset = offset });
                        fitted[i] = proxy;
                    }
                    native[side].bones = fitted;
                    var bounds = native[side].localBounds;
                    bounds.Expand(0.7f);
                    native[side].localBounds = bounds;
                }
                follower.Place();
                foreach (var renderer in native) renderer.enabled = true;
                foreach (var renderer in customTracks) renderer.enabled = false;
                MelonLogger.Msg($"{T34_54Mod.FriendlyName}: fitted the native T-34 skinned tracks, retaining their game-driven UV animation and suspension bones.");
                return native;
            }
            catch (Exception exception)
            {
                for (int side = 0; side < native.Length; side++)
                {
                    native[side].bones = oldBones[side];
                    native[side].localBounds = oldBounds[side];
                    native[side].enabled = oldNativeEnabled[side];
                    customTracks[side].enabled = oldCustomEnabled[side];
                }
                UnityEngine.Object.Destroy(follower);
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: native track fitting failed; restored the custom belts: {exception}");
                return null;
            }
        }
    }
}
