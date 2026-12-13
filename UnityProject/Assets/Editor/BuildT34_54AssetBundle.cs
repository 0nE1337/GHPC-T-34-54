#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

internal static class BuildT34_54AssetBundle
{
    const string ModelPath = "Assets/SourceModel/T-34-54-import.obj";
    const string PrefabPath = "Assets/Generated/T34_54_visual.prefab";
    const string BundleName = "t34_54";
    static readonly Quaternion ModelToGhpc = Quaternion.identity;
    static readonly Vector3 TurretPivot = new Vector3(0f, 1.64f, 0.70f);
    static readonly Vector3 GunPivot = new Vector3(0f, 2.18f, 1.77f);

    [MenuItem("GHPC/T-34-54/Build Windows asset bundle")]
    static void Build()
    {
        ImportSourceModel();
        Directory.CreateDirectory("Assets/Generated/Meshes");
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (source == null) throw new InvalidOperationException("The OBJ importer did not produce a model prefab.");

        var meshes = source.GetComponentsInChildren<MeshFilter>(true);
        var groups = meshes.Select(ObjGroupName).Distinct().ToArray();
        if (!groups.Any(x => x.IndexOf("bone_turret_", StringComparison.OrdinalIgnoreCase) >= 0)
            || !groups.Any(x => x.IndexOf("bone_gun_", StringComparison.OrdinalIgnoreCase) >= 0))
            throw new InvalidOperationException(
                "Expected separate bone_turret and bone_gun OBJ objects; imported groups were: "
                + string.Join(", ", groups));
        if (!groups.Any(IsRoadWheelPart))
            throw new InvalidOperationException("The imported OBJ contains no separate roadwheel objects.");
        if (meshes.Length == 0) throw new InvalidOperationException("The imported OBJ contains no MeshFilters.");

        var outputRoot = new GameObject("T34_54_visual");
        try
        {
            var hull = Group(outputRoot.transform, "HULL");
            var turret = Group(outputRoot.transform, "TURRET");
            var gun = Group(outputRoot.transform, "GUN");
            var wheels = Group(outputRoot.transform, "WHEELS");
            Group(outputRoot.transform, "MANTLET_COVER");

            var turretPivotGhpc = ModelToGhpc * TurretPivot;
            var gunPivotGhpc = ModelToGhpc * GunPivot;

            for (int meshIndex = 0; meshIndex < meshes.Length; meshIndex++)
            {
                var filter = meshes[meshIndex];
                var renderer = filter.GetComponent<MeshRenderer>();
                if (renderer == null) continue;

                string objName = ObjGroupName(filter);
                var sourceMesh = filter.sharedMesh;
                Transform parent;
                Vector3 pivot;
                if (objName.IndexOf("bone_gun_", StringComparison.OrdinalIgnoreCase) >= 0
                    || objName.IndexOf("gun_barrel_", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    parent = gun;
                    pivot = gunPivotGhpc;
                }
                else if (IsTurretPart(objName))
                {
                    parent = turret;
                    pivot = turretPivotGhpc;
                }
                else if (IsRoadWheelPart(objName))
                {
                    parent = wheels;
                    pivot = ModelToGhpc * filter.transform.TransformPoint(sourceMesh.bounds.center);
                }
                else
                {
                    parent = hull;
                    pivot = Vector3.zero;
                }

                var part = new GameObject(objName);
                part.transform.SetParent(parent, false);
                if (parent == wheels) part.transform.localPosition = pivot;
                var mesh = UnityEngine.Object.Instantiate(sourceMesh);
                mesh.name = sourceMesh.name;
                BakeToGhpcSpace(mesh, filter.transform, pivot);
                mesh = PersistMesh(mesh, $"visual_{meshIndex}_{sourceMesh.name}");
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                part.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;

            }

            Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
            PrefabUtility.SaveAsPrefabAsset(outputRoot, PrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(outputRoot);
        }

        AssetDatabase.ImportAsset(PrefabPath, ImportAssetOptions.ForceUpdate);
        var prefabImporter = AssetImporter.GetAtPath(PrefabPath);
        prefabImporter.assetBundleName = BundleName;
        prefabImporter.assetBundleVariant = string.Empty;
        AssetDatabase.SaveAssets();

        string outputPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "BuildOutput"));
        Directory.CreateDirectory(outputPath);
        var manifest = BuildPipeline.BuildAssetBundles(
            outputPath,
            BuildAssetBundleOptions.ChunkBasedCompression,
            BuildTarget.StandaloneWindows64);
        if (manifest == null || !manifest.GetAllAssetBundles().Contains(BundleName))
            throw new InvalidOperationException("Unity did not create the expected t34_54 asset bundle.");

        ValidateBundle(Path.Combine(outputPath, BundleName));
        Debug.Log($"Built {Path.Combine(outputPath, BundleName)} for Windows x64 from {groups.Length} OBJ groups and {meshes.Length} mesh filters.");
    }

    static void ImportSourceModel()
    {
        AssetDatabase.ImportAsset(ModelPath, ImportAssetOptions.ForceUpdate);
        var importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
        if (importer == null) throw new InvalidOperationException($"{ModelPath} is not handled by Unity's model importer.");
        importer.isReadable = true;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        importer.importNormals = ModelImporterNormals.Calculate;
        importer.normalSmoothingAngle = 60f;
        importer.SaveAndReimport();
    }

    static Transform Group(Transform root, string name)
    {
        var group = new GameObject(name).transform;
        group.SetParent(root, false);
        return group;
    }

    static string ObjGroupName(MeshFilter filter)
    {
        var current = filter.transform;
        while (current.parent != null && current.parent.parent != null)
            current = current.parent;
        return current.name;
    }

    static bool IsTurretPart(string name)
    {
        return name.IndexOf("bone_turret_", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("bone_commander_sight_", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("bone_mg_aa_", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("bone_mg_gun_twin_", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("hatch_01_", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("antenna_", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("ex_decor_02_", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static bool IsRoadWheelPart(string name)
    {
        return name.IndexOf("wheel_l_", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("wheel_r_", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static void ValidateBundle(string bundlePath)
    {
        var bundle = AssetBundle.LoadFromFile(bundlePath);
        if (bundle == null) throw new InvalidOperationException($"Could not load built bundle {bundlePath}.");
        try
        {
            var prefab = bundle.LoadAsset<GameObject>("T34_54_visual");
            if (prefab == null) throw new InvalidOperationException("The built bundle does not contain T34_54_visual.");
            foreach (string groupName in new[] { "HULL", "TURRET", "GUN", "WHEELS" })
            {
                var group = prefab.transform.Find(groupName);
                var filters = group != null ? group.GetComponentsInChildren<MeshFilter>(true) : new MeshFilter[0];
                if (filters.Length == 0 || filters.Any(f => f.sharedMesh == null || f.sharedMesh.vertexCount == 0))
                    throw new InvalidOperationException($"Built visual group {groupName} is missing usable meshes.");
                var renderers = group.GetComponentsInChildren<MeshRenderer>(true);
                if (renderers.Length == 0 || renderers.Any(r => r.sharedMaterials.Length == 0 || r.sharedMaterials.Any(m => m == null)))
                    throw new InvalidOperationException($"Built visual group {groupName} is missing materials.");
            }
        }
        finally
        {
            bundle.Unload(false);
        }
    }

    static Mesh PersistMesh(Mesh mesh, string assetName)
    {
        var safeName = new string(assetName.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_').ToArray());
        var path = $"Assets/Generated/Meshes/{safeName}.asset";
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing != null)
        {
            EditorUtility.CopySerialized(mesh, existing);
            UnityEngine.Object.DestroyImmediate(mesh);
            return existing;
        }

        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    static void BakeToGhpcSpace(Mesh mesh, Transform sourceTransform, Vector3 pivot)
    {
        var vertices = mesh.vertices;
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = ModelToGhpc * sourceTransform.TransformPoint(vertices[i]) - pivot;
        mesh.vertices = vertices;

        var normals = mesh.normals;
        for (int i = 0; i < normals.Length; i++)
            normals[i] = (ModelToGhpc * sourceTransform.TransformDirection(normals[i])).normalized;
        mesh.normals = normals;

        var tangents = mesh.tangents;
        for (int i = 0; i < tangents.Length; i++)
        {
            var direction = ModelToGhpc * sourceTransform.TransformDirection(
                new Vector3(tangents[i].x, tangents[i].y, tangents[i].z));
            tangents[i] = new Vector4(direction.x, direction.y, direction.z, tangents[i].w);
        }
        mesh.tangents = tangents;
        mesh.RecalculateBounds();
    }
}
#endif
