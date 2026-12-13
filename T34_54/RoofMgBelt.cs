using System;
using System.Collections.Generic;
using System.Linq;
using GHPC.Weapons;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

namespace T34_54
{
    internal sealed class RoofMgBelt : MonoBehaviour
    {
        sealed class Part
        {
            internal readonly List<int> Triangles = new List<int>();
            internal Vector3 Center;
            internal Vector3 Size;
        }

        MeshFilter _filter;
        Mesh _original;
        Mesh _animated;
        Vector3[] _vertices;
        Vector3[] _normals;
        Vector3[] _workingVertices;
        Vector3[] _workingNormals;
        int[] _owner;
        Vector3[] _centers;
        Quaternion[] _turns;
        WeaponSystem _weapon;
        float _phase;
        float _target;

        internal static void TryAttach(MeshFilter filter, WeaponSystem weapon)
        {
            RoofMgBelt belt = null;
            try
            {
                belt = filter.gameObject.AddComponent<RoofMgBelt>();
                if (!belt.Initialize(filter, weapon))
                {
                    Object.Destroy(belt);
                    MelonLogger.Error($"{T34_54Mod.FriendlyName}: roof-MG belt geometry could not be identified; the belt remains static.");
                }
            }
            catch (Exception exception)
            {
                if (belt != null) Object.Destroy(belt);
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: roof-MG belt setup failed; the belt remains static: {exception}");
            }
        }

        bool Initialize(MeshFilter filter, WeaponSystem weapon)
        {
            var renderer = filter.GetComponent<MeshRenderer>();
            var source = filter.sharedMesh;
            if (renderer == null || source == null || !source.isReadable || weapon == null) return false;
            int submesh = Array.FindIndex(renderer.sharedMaterials, material => material != null
                && (material.name.StartsWith("89b024c9", StringComparison.OrdinalIgnoreCase)
                    || material.name.IndexOf("mg_dshkm_ammo", StringComparison.OrdinalIgnoreCase) >= 0));
            if (submesh < 0 || submesh >= source.subMeshCount) return false;
            var vertices = source.vertices;
            var triangles = source.GetTriangles(submesh);
            if (triangles.Length < 9) return false;

            var welded = new Dictionary<Vector3Int, int>();
            var cornerIds = new int[triangles.Length];
            for (int i = 0; i < triangles.Length; i++)
            {
                var key = Vector3Int.RoundToInt(vertices[triangles[i]] * 1000f);
                if (!welded.TryGetValue(key, out int id)) welded[key] = id = welded.Count;
                cornerIds[i] = id;
            }
            var parents = Enumerable.Range(0, welded.Count).ToArray();
            int Find(int id)
            {
                while (parents[id] != id) { parents[id] = parents[parents[id]]; id = parents[id]; }
                return id;
            }
            for (int i = 0; i < triangles.Length; i += 3)
            {
                parents[Find(cornerIds[i + 1])] = Find(cornerIds[i]);
                parents[Find(cornerIds[i + 2])] = Find(cornerIds[i]);
            }
            var groups = new Dictionary<int, Part>();
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int root = Find(cornerIds[i]);
                if (!groups.TryGetValue(root, out var group)) groups[root] = group = new Part();
                group.Triangles.Add(i);
            }
            foreach (var group in groups.Values)
            {
                var bounds = new Bounds(vertices[triangles[group.Triangles[0]]], Vector3.zero);
                foreach (int i in group.Triangles)
                    for (int corner = 0; corner < 3; corner++) bounds.Encapsulate(vertices[triangles[i + corner]]);
                group.Center = bounds.center;
                group.Size = bounds.size;
            }
            int largest = groups.Values.Max(group => group.Triangles.Count);
            var rounds = groups.Values.Where(group => group.Triangles.Count >= largest / 2)
                .OrderByDescending(group => Mathf.Abs(group.Center.x - 0.29f)).ToArray();
            if (rounds.Length < 3 || rounds.Length > 20) return false;
            var owner = Enumerable.Repeat(-1, vertices.Length).ToArray();
            void Assign(Part part, int round)
            {
                foreach (int triangle in part.Triangles)
                    for (int corner = 0; corner < 3; corner++) owner[triangles[triangle + corner]] = round;
            }
            for (int i = 0; i < rounds.Length; i++) Assign(rounds[i], i);
            foreach (var part in groups.Values.Except(rounds))
            {
                if (Mathf.Max(part.Size.x, part.Size.y, part.Size.z) > 0.08f) continue;
                int closest = Enumerable.Range(0, rounds.Length)
                    .OrderBy(index => (rounds[index].Center - part.Center).sqrMagnitude).First();
                if ((rounds[closest].Center - part.Center).sqrMagnitude < 0.05f * 0.05f) Assign(part, closest);
            }

            var centers = rounds.Select(round => round.Center).ToArray();
            var turns = new Quaternion[centers.Length];
            for (int i = 0; i < centers.Length - 1; i++)
            {
                var before = i == 0 ? centers[1] - centers[0] : centers[i] - centers[i - 1];
                var after = centers[i + 1] - centers[i];
                turns[i] = Quaternion.FromToRotation(before, after);
            }
            turns[turns.Length - 1] = Quaternion.identity;

            _filter = filter;
            _original = source;
            _animated = Object.Instantiate(source);
            _animated.name = source.name + " animated roof MG belt";
            _animated.MarkDynamic();
            _vertices = vertices;
            _normals = source.normals;
            _workingVertices = (Vector3[])vertices.Clone();
            _workingNormals = _normals.Length == vertices.Length ? (Vector3[])_normals.Clone() : null;
            _owner = owner;
            _centers = centers;
            _turns = turns;
            _weapon = weapon;
            filter.sharedMesh = _animated;
            weapon.Fired += Fired;
            MelonLogger.Msg($"{T34_54Mod.FriendlyName}: animated {rounds.Length} visible roof-MG belt rounds.");
            return true;
        }

        void Fired(AmmoType ammo, LiveRound round) => _target += 1f;

        void LateUpdate()
        {
            if (_animated == null || _phase >= _target) return;
            _phase = Mathf.MoveTowards(_phase, _target, Time.deltaTime * 12f);
            float fraction = Mathf.Repeat(_phase, 1f);
            for (int i = 0; i < _workingVertices.Length; i++)
            {
                int round = _owner[i];
                if (round < 0 || round >= _centers.Length - 1) continue;
                var rotation = Quaternion.Slerp(Quaternion.identity, _turns[round], fraction);
                _workingVertices[i] = Vector3.Lerp(_centers[round], _centers[round + 1], fraction)
                    + rotation * (_vertices[i] - _centers[round]);
                if (_workingNormals != null) _workingNormals[i] = rotation * _normals[i];
            }
            _animated.vertices = _workingVertices;
            if (_workingNormals != null) _animated.normals = _workingNormals;
            if (_phase >= _target) { _phase = 0f; _target = 0f; }
        }

        void OnDestroy()
        {
            if (_weapon != null) _weapon.Fired -= Fired;
            if (_filter != null && _filter.sharedMesh == _animated) _filter.sharedMesh = _original;
            if (_animated != null) Object.Destroy(_animated);
        }
    }
}
