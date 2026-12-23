using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using WalkingSimulator.Presentation;

// Makes ceramic pickups break like the whisky bottles (BreakableProp).
public static class CeramicBreakSetup
{
    const string ReportPath = "Temp/CeramicBreak/pickups-report.txt";

    [MenuItem("Tools/Ceramic Break/1 Report Pickups")]
    public static void ReportPickups()
    {
        var text = new StringBuilder();
        foreach (Rigidbody body in Object.FindObjectsOfType<Rigidbody>().Where(b => b.CompareTag("Interact")))
        {
            Transform root = body.transform;
            GameObject source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(root.gameObject);
            text.AppendLine("PICKUP " + Path(root) + " | prefab=" + (source ? AssetDatabase.GetAssetPath(source) : "-") +
                " | scale=" + root.lossyScale.ToString("F4") + " | mass=" + body.mass +
                " | breakable=" + (root.GetComponent<BreakableProp>() != null));
            PickupImpactAudio audio = root.GetComponent<PickupImpactAudio>();
            if (audio != null && audio.impacts != null)
                text.AppendLine("  impacts=" + string.Join(",", audio.impacts.Select(c => c ? c.name : "null")));
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                Renderer renderer = filter.GetComponent<Renderer>();
                text.AppendLine("  mesh " + Path(filter.transform) + " | " + (filter.sharedMesh ? filter.sharedMesh.name : "null") +
                    " | " + AssetDatabase.GetAssetPath(filter.sharedMesh) +
                    " | mats=" + (renderer ? string.Join(",", renderer.sharedMaterials.Select(m => m ? m.name : "null")) : "-"));
            }
            foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
                text.AppendLine("  collider " + collider.GetType().Name + " on " + collider.name);
        }
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, text.ToString());
        Debug.Log("CERAMIC REPORT written to " + ReportPath);
    }

    const string WorkDir = "Temp/CeramicBreak/";
    const string ShardModels = "Assets/Models/Ceramic Shards/";
    const string BrokenPrefabs = "Assets/Prefabs/Ceramic Shards/";
    const string PickupPrefabs = "Assets/Prefabs/Pick Up Objects/";

    static readonly string[] Ceramics = { "Ceramic Urn", "FloralGoldJar", "Porcelain Horse Statuette", "Teapot",
        "Teapot Lid", "Tea Cup", "Sugar Bowl", "Sugar Bowl Lid", "Saucer", "Round Plate", "Square Plate" };

    // Writes each ceramic mesh as OBJ in its own local space (x mirrored for OBJ, as Unity's importer expects).
    [MenuItem("Tools/Ceramic Break/2 Export Meshes")]
    public static void ExportMeshes()
    {
        Directory.CreateDirectory(WorkDir + "source");
        foreach (string name in Ceramics)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PickupPrefabs + name + ".prefab");
            MeshFilter filter = prefab.GetComponentInChildren<MeshFilter>();
            Mesh mesh = filter.sharedMesh;
            float s = ExportScale(mesh);
            var obj = new StringBuilder("o " + name + "\n");
            foreach (Vector3 v in mesh.vertices) obj.AppendLine("v " + F(-v.x * s) + " " + F(v.y * s) + " " + F(v.z * s));
            foreach (Vector3 n in mesh.normals) obj.AppendLine("vn " + F(-n.x) + " " + F(n.y) + " " + F(n.z));
            foreach (Vector2 uv in mesh.uv) obj.AppendLine("vt " + F(uv.x) + " " + F(uv.y));
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                obj.AppendLine("usemtl sub" + sub);
                int[] tris = mesh.GetTriangles(sub);
                for (int i = 0; i < tris.Length; i += 3)
                    obj.AppendLine("f " + Corner(tris[i]) + " " + Corner(tris[i + 2]) + " " + Corner(tris[i + 1]));
            }
            File.WriteAllText(WorkDir + "source/" + name + ".obj", obj.ToString());
            Debug.Log("CERAMIC EXPORT " + name + " mesh=" + mesh.name + " verts=" + mesh.vertexCount + " subs=" + mesh.subMeshCount);
        }
    }

    // Builds a broken prefab per ceramic from its shard OBJ and adds BreakableProp with the bottle settings.
    [MenuItem("Tools/Ceramic Break/3 Build Broken Prefabs")]
    public static void BuildBrokenPrefabs()
    {
        bool sceneWasDirty = UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty;
        BreakableProp bottle = AssetDatabase.LoadAssetAtPath<GameObject>(PickupPrefabs + "Whisky Bottle.prefab").GetComponent<BreakableProp>();
        if (!AssetDatabase.IsValidFolder("Assets/Prefabs/Ceramic Shards"))
            AssetDatabase.CreateFolder("Assets/Prefabs", "Ceramic Shards");
        foreach (string name in Ceramics)
        {
            string modelPath = ShardModels + name + " Shards.obj";
            var importer = (ModelImporter)AssetImporter.GetAtPath(modelPath);
            if (importer.materialImportMode != ModelImporterMaterialImportMode.None)
            {
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                importer.SaveAndReimport();
            }
            Mesh[] shards = AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<Mesh>().OrderBy(m => m.name).ToArray();

            string pickupPath = PickupPrefabs + name + ".prefab";
            GameObject pickup = PrefabUtility.LoadPrefabContents(pickupPath);
            MeshFilter filter = pickup.GetComponentInChildren<MeshFilter>();
            Renderer renderer = filter.GetComponent<Renderer>();
            Matrix4x4 local = pickup.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;

            float s = ExportScale(filter.sharedMesh);
            Bounds joined = shards[0].bounds;
            foreach (Mesh shard in shards) joined.Encapsulate(shard.bounds);
            Bounds original = filter.sharedMesh.bounds;
            Debug.Log("CERAMIC BOUNDS " + name + " original=" + (original.center * s).ToString("F3") + " " + (original.extents * s).ToString("F3") +
                " shards=" + joined.center.ToString("F3") + " " + joined.extents.ToString("F3"));

            // FloralGoldJar has its Rigidbody only on the scene instances, so those get BreakableProp there.
            Rigidbody prefabBody = pickup.GetComponent<Rigidbody>();
            BreakableProp[] sceneInstances = prefabBody != null ? new BreakableProp[0] :
                Object.FindObjectsOfType<Rigidbody>()
                    .Where(b => PrefabUtility.GetCorrespondingObjectFromOriginalSource(b.gameObject) ==
                        AssetDatabase.LoadAssetAtPath<GameObject>(pickupPath))
                    .Select(b => b.GetComponent<BreakableProp>() != null ? b.GetComponent<BreakableProp>() : b.gameObject.AddComponent<BreakableProp>()).ToArray();
            float mass = prefabBody != null ? prefabBody.mass : sceneInstances[0].GetComponent<Rigidbody>().mass;
            if (sceneInstances.Length > 0)
            {
                // The scene instance overrides the mesh child's transform, so the shards follow the instance.
                Transform instance = sceneInstances[0].transform;
                local = instance.worldToLocalMatrix * instance.GetComponentInChildren<MeshFilter>().transform.localToWorldMatrix;
            }

            var broken = new GameObject(name + " Broken");
            var holder = new GameObject("Shards").transform;
            holder.SetParent(broken.transform, false);
            holder.localPosition = local.GetColumn(3);
            holder.localRotation = local.rotation;
            holder.localScale = local.lossyScale / s;
            foreach (Mesh shard in shards)
            {
                var piece = new GameObject(shard.name);
                piece.transform.SetParent(holder, false);
                piece.AddComponent<MeshFilter>().sharedMesh = shard;
                piece.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
                var collider = piece.AddComponent<MeshCollider>();
                collider.sharedMesh = shard;
                collider.convex = true;
                piece.AddComponent<Rigidbody>().mass = Mathf.Max(.05f, mass / shards.Length);
            }
            GameObject brokenPrefab = PrefabUtility.SaveAsPrefabAsset(broken, BrokenPrefabs + name + " Broken.prefab");
            Object.DestroyImmediate(broken);

            if (prefabBody != null)
            {
                Configure(pickup.GetComponent<BreakableProp>() != null ? pickup.GetComponent<BreakableProp>() : pickup.AddComponent<BreakableProp>(), bottle, brokenPrefab);
                PrefabUtility.SaveAsPrefabAsset(pickup, pickupPath);
            }
            foreach (BreakableProp instance in sceneInstances)
            {
                Configure(instance, bottle, brokenPrefab);
                EditorUtility.SetDirty(instance);
                EditorSceneManager.MarkSceneDirty(instance.gameObject.scene);
                Debug.Log("CERAMIC SCENE INSTANCE " + Path(instance.transform));
            }
            PrefabUtility.UnloadPrefabContents(pickup);
            Debug.Log("CERAMIC BREAKABLE " + name + " shards=" + shards.Length);
        }
        AssetDatabase.SaveAssets();
        if (!sceneWasDirty) EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        else Debug.Log("CERAMIC scene had unsaved edits before the run, not saved");
    }

    static void Configure(BreakableProp breakable, BreakableProp bottle, GameObject brokenPrefab)
    {
        breakable.brokenVersion = brokenPrefab;
        breakable.breakSpeed = bottle.breakSpeed;
        breakable.modelScale = 1;
        breakable.scatter = bottle.scatter;
        breakable.breakSounds = bottle.breakSounds;
        breakable.breakVolume = bottle.breakVolume;
    }

    // Scales the mesh to about 1 unit for OBJ, whose 6-decimal output would crush the tiny urn mesh.
    static float ExportScale(Mesh mesh)
    {
        return 1f / Mathf.Max(mesh.bounds.size.x, mesh.bounds.size.y, mesh.bounds.size.z);
    }

    // Places each broken prefab the way BreakableProp does and compares its shards with the original mesh in world space.
    [MenuItem("Tools/Ceramic Break/4 Verify Shards")]
    public static void VerifyShards()
    {
        foreach (BreakableProp prop in Object.FindObjectsOfType<BreakableProp>().Where(IsCeramic))
        {
            GameObject pieces = Object.Instantiate(prop.brokenVersion, prop.transform.position, prop.transform.rotation);
            pieces.transform.localScale = prop.transform.lossyScale / prop.modelScale;
            Vector3[] original = WorldVertices(prop.gameObject);
            Vector3[] shards = WorldVertices(pieces);
            Object.DestroyImmediate(pieces);
            // Cuts keep the original vertices, so each one must have a shard vertex on top of it.
            float size = prop.GetComponentInChildren<Renderer>().bounds.size.magnitude;
            float worst = original.Where((v, i) => i % 3 == 0).Max(v => shards.Min(p => (p - v).sqrMagnitude));
            Debug.Log("CERAMIC VERIFY " + Path(prop.transform) + " worst gap " + (Mathf.Sqrt(worst) / size * 100).ToString("F3") + "% of size");
        }
    }

    // Play Mode test: drops every ceramic in a row in front of the player camera at 7 m/s and reports which ones broke.
    [MenuItem("Tools/Ceramic Break/5 Play Drop Test")]
    public static void PlayDropTest()
    {
        EditorApplication.isPlaying = true;
        EditorPrefs.SetBool("CeramicDropTest", true);
    }

    [InitializeOnLoadMethod]
    static void ContinueDropTest()
    {
        if (!EditorPrefs.GetBool("CeramicDropTest")) return;
        double launchAt = 0, checkAt = 0;
        BreakableProp[] props = null;
        EditorApplication.CallbackFunction step = null;
        step = () =>
        {
            if (!EditorApplication.isPlaying) return;
            double now = EditorApplication.timeSinceStartup;
            if (launchAt == 0) { launchAt = now + 3; return; }
            if (props == null && now > launchAt)
            {
                props = Object.FindObjectsOfType<BreakableProp>().Where(IsCeramic).ToArray();
                Transform view = Camera.main.transform;
                Vector3 forward = Vector3.ProjectOnPlane(view.forward, Vector3.up).normalized;
                for (int i = 0; i < props.Length; i++)
                {
                    BreakableProp prop = props[i];
                    RestUntilPicked rest = prop.GetComponent<RestUntilPicked>();
                    if (rest != null) rest.enabled = false;
                    Rigidbody body = prop.GetComponent<Rigidbody>();
                    body.constraints = RigidbodyConstraints.None;
                    body.isKinematic = false;
                    body.position = view.position + forward * 1.5f + Vector3.Cross(Vector3.up, forward) * (i - props.Length / 2) * .6f;
                    body.velocity = Vector3.down * 7;
                }
                checkAt = now + 4;
                return;
            }
            if (props == null || now < checkAt) return;
            EditorApplication.update -= step;
            EditorPrefs.SetBool("CeramicDropTest", false);
            int shards = Object.FindObjectsOfType<Rigidbody>().Count(b => b.transform.parent != null && b.transform.parent.name == "Shards");
            foreach (BreakableProp prop in props)
                Debug.Log("CERAMIC DROP " + Path(prop.transform) + " broke=" + !prop.gameObject.activeSelf);
            Debug.Log("CERAMIC DROP DONE broke " + props.Count(p => !p.gameObject.activeSelf) + "/" + props.Length +
                ", shard bodies in scene " + shards + ", frame " + Time.frameCount);
            EditorApplication.isPlaying = false;
        };
        EditorApplication.update += step;
    }

    static bool IsCeramic(BreakableProp prop)
    {
        return prop.brokenVersion != null && AssetDatabase.GetAssetPath(prop.brokenVersion).StartsWith(BrokenPrefabs);
    }

    static Vector3[] WorldVertices(GameObject root)
    {
        return root.GetComponentsInChildren<MeshFilter>()
            .SelectMany(f => f.sharedMesh.vertices.Select(v => f.transform.TransformPoint(v))).ToArray();
    }

    static string F(float value)
    {
        return value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    }

    static string Corner(int index)
    {
        int i = index + 1;
        return i + "/" + i + "/" + i;
    }

    static string Path(Transform t)
    {
        return t.parent == null ? t.name : Path(t.parent) + "/" + t.name;
    }
}
