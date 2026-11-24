using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

[DisallowMultipleComponent]
public class TerrainGrassRendering : MonoBehaviour
{
    public Terrain terrain;
    public GameObject grassPrototype;
    public Camera viewCamera;
    public Transform[] distantSceneryRoots = new Transform[0];
    [Min(4f)] public float cellSize = 12f;
    // Simple terrain trees (one mesh, no per-object shader data) drawn the same way in larger cells.
    public GameObject[] combinedTrees = new GameObject[0];
    [Min(4f)] public float treeCellSize = 48f;
    // Detailed trees: still copies of their last LOD in combined cells, swapped for the real trees near the camera.
    public GameObject[] distantTrees = new GameObject[0];
    [Min(4f)] public float detailCellSize = 24f;
    [Min(0f)] public float detailRadius = 50f;
    public bool hideBehindTerrain = true;
    public Bounds groundViewingArea = new Bounds(new Vector3(10f, 8f, -5f), new Vector3(60f, 9f, 60f));
    public float fullViewHeight = 12.5f;
    [Min(.1f)] public float visibilityInterval = .25f;

    struct GrassMesh
    {
        public Mesh mesh;
        public Material[] materials;
        public Matrix4x4 transform;
    }

    class Source
    {
        public GameObject prefab;
        public List<GrassMesh> meshes;
        public Renderer shadowSource;
        public float cellSize;
        public bool distant;
    }

    class DetailCell
    {
        public Bounds bounds;
        public readonly List<MeshRenderer> renderers = new List<MeshRenderer>();
        public GameObject trees;
        public bool near;
    }

    TerrainData originalData;
    TerrainData renderingData;
    readonly List<MeshRenderer> cells = new List<MeshRenderer>();
    readonly List<Mesh> meshes = new List<Mesh>();
    readonly Dictionary<Material, Material> stillMaterials = new Dictionary<Material, Material>();
    readonly List<GameObject> cellObjects = new List<GameObject>();
    readonly List<DetailCell> detailCells = new List<DetailCell>();
    readonly Dictionary<MeshRenderer, DetailCell> detailOwner = new Dictionary<MeshRenderer, DetailCell>();
    readonly List<Renderer[]> scenery = new List<Renderer[]>();
    readonly List<Bounds> sceneryBounds = new List<Bounds>();
    int maximumLod;
    TerrainCollider[] occluders;
    int checkIndex;
    bool wasRestricted;

    void OnEnable()
    {
        if (!Application.isPlaying || !terrain || !grassPrototype) return;
        if (!viewCamera) viewCamera = Camera.main;
        maximumLod = QualitySettings.maximumLODLevel;
        var data = terrain.terrainData;
        var prototypes = data.treePrototypes;
        var sources = new Dictionary<int, Source>();
        for (int p = -1; p < combinedTrees.Length + distantTrees.Length; p++)
        {
            bool distant = p >= combinedTrees.Length;
            var prefab = p < 0 ? grassPrototype : distant ? distantTrees[p - combinedTrees.Length] : combinedTrees[p];
            if (!prefab) continue;
            int index = System.Array.FindIndex(prototypes, t => t.prefab == prefab);
            var source = Load(prefab, p < 0 ? cellSize : distant ? detailCellSize : treeCellSize, distant);
            if (index >= 0 && source != null) sources[index] = source;
        }
        if (sources.Count == 0) return;

        var groups = new Dictionary<Vector3Int, List<TreeInstance>>();
        var remaining = new List<TreeInstance>();
        foreach (var tree in data.treeInstances)
        {
            Source source;
            if (!sources.TryGetValue(tree.prototypeIndex, out source))
            {
                remaining.Add(tree);
                continue;
            }
            Vector3 position = Vector3.Scale(tree.position, data.size);
            // All detailed tree kinds share one cell so their common materials merge.
            var key = new Vector3Int(Mathf.FloorToInt(position.x / source.cellSize), Mathf.FloorToInt(position.z / source.cellSize),
                source.distant ? -1 : tree.prototypeIndex);
            List<TreeInstance> group;
            if (!groups.TryGetValue(key, out group))
            {
                group = new List<TreeInstance>();
                groups.Add(key, group);
            }
            group.Add(tree);
        }
        if (groups.Count == 0) return;

        foreach (var group in groups)
        {
            var entry = sources[group.Value[0].prototypeIndex];
            var shadowSource = entry.shadowSource;
            float size = entry.cellSize;
            Vector3 origin = terrain.transform.position + new Vector3(group.Key.x * size, 0f, group.Key.y * size);
            var byMaterial = new Dictionary<Material, List<CombineInstance>>();
            DetailCell detail = null;
            if (entry.distant)
            {
                detail = new DetailCell { trees = new GameObject("Trees " + group.Key.x + ", " + group.Key.y) };
                detail.trees.SetActive(false);
                detail.trees.transform.SetParent(transform, false);
                cellObjects.Add(detail.trees);
                detailCells.Add(detail);
            }
            foreach (var tree in group.Value)
            {
                var treeSource = sources[tree.prototypeIndex];
                Vector3 position = terrain.transform.position + Vector3.Scale(tree.position, data.size) - origin;
                var rotation = Quaternion.Euler(0f, tree.rotation * Mathf.Rad2Deg, 0f);
                var scale = new Vector3(tree.widthScale, tree.heightScale, tree.widthScale);
                var matrix = Matrix4x4.TRS(position, rotation, scale);
                if (detail != null)
                {
                    // The real tree, shown instead of the cell when the camera comes close; the terrain keeps its collider.
                    var real = Instantiate(treeSource.prefab, origin + position, rotation, detail.trees.transform);
                    real.transform.localScale = Vector3.Scale(treeSource.prefab.transform.localScale, scale);
                    foreach (var collider in real.GetComponentsInChildren<Collider>()) Destroy(collider);
                }
                foreach (var source in treeSource.meshes)
                {
                    var shared = source.materials;
                    for (int sub = 0; sub < source.mesh.subMeshCount; sub++)
                    {
                        var material = shared[sub];
                        if (!material) continue;
                        List<CombineInstance> combines;
                        if (!byMaterial.TryGetValue(material, out combines))
                        {
                            combines = new List<CombineInstance>();
                            byMaterial.Add(material, combines);
                        }
                        combines.Add(new CombineInstance
                        {
                            mesh = source.mesh,
                            subMeshIndex = sub,
                            transform = matrix * source.transform
                        });
                    }
                }
            }
            foreach (var batch in byMaterial)
            {
                int vertices = 0;
                foreach (var part in batch.Value) vertices += part.mesh.vertexCount;
                var mesh = new Mesh
                {
                    name = entry.prefab.name + " cell",
                    indexFormat = vertices > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
                };
                mesh.CombineMeshes(batch.Value.ToArray(), true, true);
                mesh.RecalculateBounds();
                var bounds = mesh.bounds;
                bounds.Expand(3f);
                mesh.bounds = bounds;
                mesh.UploadMeshData(true);
                var go = new GameObject(entry.prefab.name + " " + group.Key.x + ", " + group.Key.y);
                go.transform.SetParent(transform, false);
                go.transform.position = origin;
                go.layer = entry.prefab.layer;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = batch.Key;
                renderer.shadowCastingMode = entry.distant ? ShadowCastingMode.Off : shadowSource.shadowCastingMode;
                renderer.receiveShadows = shadowSource.receiveShadows;
                renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
                meshes.Add(mesh);
                cells.Add(renderer);
                cellObjects.Add(go);
                if (detail == null) continue;
                if (detail.renderers.Count == 0) detail.bounds = renderer.bounds;
                else detail.bounds.Encapsulate(renderer.bounds);
                detail.renderers.Add(renderer);
                detailOwner.Add(renderer, detail);
            }
        }
        originalData = data;
        renderingData = Instantiate(data);
        renderingData.name = data.name + " Grass Rendering";
        renderingData.treeInstances = remaining.ToArray();
        terrain.terrainData = renderingData;
        terrain.Flush();
        occluders = FindObjectsOfType<TerrainCollider>();
        foreach (var root in distantSceneryRoots)
        {
            if (!root) continue;
            var visible = new List<Renderer>();
            foreach (var renderer in root.GetComponentsInChildren<Renderer>())
                if (renderer.enabled && !renderer.forceRenderingOff) visible.Add(renderer);
            if (visible.Count == 0) continue;
            var bounds = visible[0].bounds;
            foreach (var renderer in visible) bounds.Encapsulate(renderer.bounds);
            scenery.Add(visible.ToArray());
            sceneryBounds.Add(bounds);
        }
    }

    Source Load(GameObject prefab, float size, bool distant)
    {
        var lodGroup = prefab.GetComponent<LODGroup>();
        var lods = lodGroup ? lodGroup.GetLODs() : new LOD[0];
        var sourceRenderers = lods.Length > 0
            ? lods[distant ? lods.Length - 1 : Mathf.Clamp(maximumLod, 0, lods.Length - 1)].renderers
            : prefab.GetComponentsInChildren<Renderer>();
        var source = new Source { prefab = prefab, meshes = new List<GrassMesh>(), cellSize = size, distant = distant };
        foreach (var renderer in sourceRenderers)
        {
            if (!renderer) continue;
            var filter = renderer.GetComponent<MeshFilter>();
            if (!filter || !filter.sharedMesh || !filter.sharedMesh.isReadable) return null;
            if (renderer.sharedMaterials.Length < filter.sharedMesh.subMeshCount) return null;
            if (!source.shadowSource) source.shadowSource = renderer;
            source.meshes.Add(new GrassMesh
            {
                mesh = filter.sharedMesh,
                materials = distant ? System.Array.ConvertAll(renderer.sharedMaterials, Still) : renderer.sharedMaterials,
                transform = filter.transform.localToWorldMatrix
            });
        }
        return source.meshes.Count > 0 ? source : null;
    }

    // Copy of a tree material with the wind turned off; combined cells have no per-tree pivot to bend around.
    Material Still(Material material)
    {
        if (!material) return null;
        Material still;
        if (stillMaterials.TryGetValue(material, out still)) return still;
        still = new Material(material) { name = material.name + " (still)" };
        foreach (var vector in new[] { "_WindMultipliers", "_BaseWindMultipliers" })
            if (still.HasProperty(vector)) still.SetVector(vector, Vector4.zero);
        foreach (var value in new[] { "_LeafNoise", "_TumbleStrength", "_LeafTurbulence", "_EnableAdvancedEdgeBending", "_EnableNormalRotation" })
            if (still.HasProperty(value)) still.SetFloat(value, 0f);
        stillMaterials.Add(material, still);
        return still;
    }

    // Swaps each detailed cell between its combined mesh and its real trees, with a little hysteresis.
    void UpdateDetail(Vector3 eye)
    {
        foreach (var cell in detailCells)
        {
            float dx = Mathf.Max(Mathf.Max(cell.bounds.min.x - eye.x, 0f), eye.x - cell.bounds.max.x);
            float dz = Mathf.Max(Mathf.Max(cell.bounds.min.z - eye.z, 0f), eye.z - cell.bounds.max.z);
            float distance = Mathf.Sqrt(dx * dx + dz * dz);
            bool near = distance < (cell.near ? detailRadius + 4f : detailRadius);
            if (near == cell.near) continue;
            cell.near = near;
            cell.trees.SetActive(near);
            foreach (var renderer in cell.renderers) renderer.forceRenderingOff = near;
        }
    }

    bool IsNear(MeshRenderer cell)
    {
        DetailCell detail;
        return detailOwner.TryGetValue(cell, out detail) && detail.near;
    }

    void LateUpdate()
    {
        if (terrain && grassPrototype && maximumLod != QualitySettings.maximumLODLevel)
        {
            OnDisable();
            OnEnable();
        }
        if (!viewCamera || cells.Count == 0) return;
        Vector3 eye = viewCamera.transform.position;
        UpdateDetail(eye);
        bool restricted = hideBehindTerrain && eye.y < fullViewHeight && groundViewingArea.Contains(eye);
        if (!restricted)
        {
            if (wasRestricted)
            {
                foreach (var cell in cells) if (cell) cell.forceRenderingOff = IsNear(cell);
                foreach (var group in scenery) foreach (var renderer in group)
                    if (renderer) renderer.forceRenderingOff = false;
            }
            wasRestricted = false;
            return;
        }
        wasRestricted = true;
        // Spread the checks over frames so every cell is refreshed once per interval without a spike.
        int total = cells.Count + scenery.Count;
        int count = Mathf.Clamp(Mathf.CeilToInt(total * Time.unscaledDeltaTime / visibilityInterval), 1, total);
        for (int n = 0; n < count; n++)
        {
            checkIndex = (checkIndex + 1) % total;
            if (checkIndex < cells.Count)
            {
                var cell = cells[checkIndex];
                if (!cell) continue;
                bool hidden = IsNear(cell) || Covered(cell.bounds, eye);
                if (cell.forceRenderingOff != hidden) cell.forceRenderingOff = hidden;
            }
            else
            {
                int i = checkIndex - cells.Count;
                bool hidden = Covered(sceneryBounds[i], eye);
                foreach (var renderer in scenery[i])
                    if (renderer && renderer.forceRenderingOff != hidden) renderer.forceRenderingOff = hidden;
            }
        }
    }

    bool Covered(Bounds bounds, Vector3 eye)
    {
        if (bounds.SqrDistance(eye) < 400f) return false;
        bounds.Expand(2f);
        for (int i = 0; i < 9; i++)
        {
            Vector3 point = i == 8 ? bounds.center : bounds.center + Vector3.Scale(bounds.extents,
                new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            Vector3 delta = point - eye;
            float distance = delta.magnitude;
            bool blocked = false;
            foreach (var collider in occluders)
            {
                RaycastHit hit;
                if (collider && collider.enabled && collider.Raycast(new Ray(eye, delta / distance), out hit, distance - 2f))
                {
                    blocked = true;
                    break;
                }
            }
            if (!blocked) return false;
        }
        return true;
    }

    void OnDisable()
    {
        if (terrain && originalData && terrain.terrainData == renderingData)
        {
            terrain.terrainData = originalData;
            terrain.Flush();
        }
        foreach (var go in cellObjects)
            if (go)
            {
                go.SetActive(false);
                Destroy(go);
            }
        foreach (var mesh in meshes) if (mesh) Destroy(mesh);
        foreach (var still in stillMaterials.Values) if (still) Destroy(still);
        stillMaterials.Clear();
        if (renderingData) Destroy(renderingData);
        foreach (var group in scenery) foreach (var renderer in group)
            if (renderer) renderer.forceRenderingOff = false;
        scenery.Clear();
        sceneryBounds.Clear();
        cellObjects.Clear();
        detailCells.Clear();
        detailOwner.Clear();
        cells.Clear();
        meshes.Clear();
        renderingData = null;
        originalData = null;
        checkIndex = 0;
        wasRestricted = false;
    }
}