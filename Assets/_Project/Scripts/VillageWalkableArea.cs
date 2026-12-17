using UnityEngine;

// Scene-only collision for the placed art. The environment prefab is shared with the artists' work scenes.
public sealed class VillageWalkableArea : MonoBehaviour
{
    [SerializeField] private Transform safetyWall, storeDoor, storeReturn;
    private TerrainData terrainCopy;
    private Terrain terrain;
    private TerrainData original;

    private void Awake()
    {
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
        {
            terrain = root.GetComponentInChildren<Terrain>();
            if (terrain != null) break;
        }
        if (!terrain) return;
        PlaceOuterBoundaries();
        RepairPlaza();
        AddTreeTrunks();
        // Some fence runs are nested inside SM_Fence. The numbered lamps and benches are
        // individual models too. Scene-authored footprints take priority over this fallback.
        foreach (Transform model in terrain.transform.parent.GetComponentsInChildren<Transform>())
        {
            string n = model.name;
            int suffix = n.LastIndexOf(" (", System.StringComparison.Ordinal);
            if (suffix > 0 && n.EndsWith(")")) n = n.Substring(0, suffix);
            if (n.StartsWith("SM_Bridge_01"))
            {
                foreach (MeshFilter mesh in model.GetComponentsInChildren<MeshFilter>())
                    if (mesh.sharedMesh && !mesh.GetComponent<Collider>())
                        mesh.gameObject.AddComponent<MeshCollider>().sharedMesh = mesh.sharedMesh;
                continue;
            }
            bool house = n.StartsWith("SM_") && (n.Contains("House") || n == "SM_Association" || n == "SM_Windmill" || n == "SM_Shop");
            bool fence = n.StartsWith("SM_Fence_");
            bool round = n == "SM_Fountain" || n == "SM_Well" || n == "SM_Streetlight" || n == "SM_Sign_Post";
            if ((!house && !fence && !round && n != "SM_Bench" && n != "SM_Board" && n != "SM_Stop")
                || model.GetComponentInChildren<Collider>()) continue;

            if (n == "SM_Stop")
            {
                AddStopWalls(model);
                continue;
            }

            Vector3 axis = Vector3.ProjectOnPlane(model.right, Vector3.up);
            Quaternion yaw = Quaternion.LookRotation(axis.sqrMagnitude > .1f ? axis : Vector3.forward);
            Bounds bounds = ModelBounds(model, yaw);
            if (bounds.size == Vector3.zero) continue;
            Vector3 center = model.position + yaw * bounds.center;
            Vector3 size = bounds.size;
            if (round)
            {
                var blocker = Anchor(n, center, yaw).AddComponent<CapsuleCollider>();
                blocker.radius = Mathf.Min(size.x, size.z) * (n == "SM_Sign_Post" ? .15f : .43f);
                blocker.height = size.y;
            }
            else
            {
                if (fence)
                {
                    // Keep the full rail length. Low posts must not behave like walkable steps.
                    size.x = Mathf.Max(.16f, size.x);
                    size.z = Mathf.Max(.16f, size.z);
                    size.y = Mathf.Max(1.6f, size.y);
                }
                else
                {
                    size.x *= house ? .9f : .95f;
                    size.z *= house ? .9f : .95f;
                }
                Box(n, center, yaw, size);
                if (model.name == "SM_Common_House_01")
                {
                    // The entrance on the plaza side is on the face toward the fountain.
                    Vector3 toPlaza = Quaternion.Inverse(yaw) * (terrain.transform.parent.Find("SM_Fountain").position - center);
                    Vector3 outward = Mathf.Abs(toPlaza.x) > Mathf.Abs(toPlaza.z)
                        ? Vector3.right * Mathf.Sign(toPlaza.x) : Vector3.forward * Mathf.Sign(toPlaza.z);
                    float depth = Mathf.Abs(Vector3.Dot(outward, size)) * .5f;
                    Vector3 edge = center + yaw * outward * (depth + .3f);
                    edge.y = model.position.y + 1f;
                    storeDoor.position = edge;
                    storeReturn.SetPositionAndRotation(edge + yaw * outward * 1.3f, Quaternion.LookRotation(yaw * outward));
                }
            }
        }
    }

    private void AddStopWalls(Transform model)
    {
        // SM_Stop is Z-up in the source mesh. Its stairs project well beyond
        // the side walls, so the full mesh bounds would block the west road.
        var rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(model.up, Vector3.up));
        var scale = model.lossyScale;
        void Wall(string name, float left, float right, float front, float back)
        {
            var offset = new Vector3((left + right) * .5f * scale.x, 1.5f,
                                     (front + back) * .5f * scale.y);
            Box(name, model.position + rotation * offset, rotation,
                new Vector3((right - left) * scale.x, 3.6f, (back - front) * scale.y));
        }

        // Footprints in model units, facing the building from the stairs.
        Wall("SM_Stop_LeftWing", -.45f, -.14f, -.095f, .27f);
        Wall("SM_Stop_Main", -.14f, .33f, -.145f, .34f);
        Wall("SM_Stop_RightWing", .33f, .46f, -.06f, .24f);
    }

    private void AddTreeTrunks()
    {
        // Terrain instances don't have child Transforms. Keep any native tree colliders
        // and use only a trunk-sized capsule for the uncollided oak models in this village.
        var data = terrain.terrainData;
        var prototypes = data.treePrototypes;
        var needsTrunk = new bool[prototypes.Length];
        for (int i = 0; i < prototypes.Length; i++)
        {
            GameObject tree = prototypes[i].prefab;
            needsTrunk[i] = tree && tree.name.StartsWith("SM_Oak") && !tree.GetComponentInChildren<Collider>();
        }
        Transform trunks = Anchor("OakTrunks", Vector3.zero, Quaternion.identity).transform;
        foreach (TreeInstance tree in data.treeInstances)
        {
            if ((uint)tree.prototypeIndex >= needsTrunk.Length || !needsTrunk[tree.prototypeIndex]) continue;
            Vector3 p = terrain.transform.position + Vector3.Scale(tree.position, data.size);
            if (p.x > safetyWall.position.x || p.z < -22f || p.y < -.25f) continue;
            var trunk = trunks.gameObject.AddComponent<CapsuleCollider>();
            trunk.center = p + Vector3.up;
            trunk.height = 2.2f;
            trunk.radius = Mathf.Clamp(.22f * tree.widthScale, .16f, .36f);
        }
    }

    private GameObject Anchor(string label, Vector3 center, Quaternion rotation)
    {
        Transform anchor = new GameObject(label).transform;
        anchor.SetParent(transform, false);
        anchor.SetPositionAndRotation(center, rotation);
        return anchor.gameObject;
    }

    private void Box(string label, Vector3 center, Quaternion rotation, Vector3 size) =>
        Anchor(label, center, rotation).AddComponent<BoxCollider>().size = size;

    private static Bounds ModelBounds(Transform model, Quaternion yaw)
    {
        Bounds bounds = default;
        bool first = true;
        foreach (MeshFilter mesh in model.GetComponentsInChildren<MeshFilter>())
        {
            if (!mesh.sharedMesh) continue;
            // A separate rail can be parented to another rail in the art prefab.
            if (mesh.transform != model && mesh.name.StartsWith("SM_Fence_")) continue;
            Bounds local = mesh.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = local.center + Vector3.Scale(local.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 point = Quaternion.Inverse(yaw) * (mesh.transform.TransformPoint(corner) - model.position);
                if (first) { bounds = new Bounds(point, Vector3.zero); first = false; }
                else bounds.Encapsulate(point);
            }
        }
        return bounds;
    }

    private void PlaceOuterBoundaries()
    {
        float east = safetyWall.position.x;
        Vector3 southwest = terrain.transform.position;
        Vector3 limit = southwest + terrain.terrainData.size;
        float middle = (east + southwest.x) * .5f;
        Box("West boundary", new Vector3(southwest.x, 1f, 0f), Quaternion.identity, new Vector3(1f, 12f, 82f));
        foreach (float edge in new[] { southwest.z, limit.z })
            Box("Village boundary", new Vector3(middle, 1f, edge), Quaternion.identity, new Vector3(east - southwest.x + 2f, 12f, 1f));
    }

    private void RepairPlaza()
    {
        original = terrain.terrainData;
        // The disconnected 425-cell hole touches the south kerb. The next hole further south is outside the plaza.
        Vector3 origin = terrain.transform.position;
        float cells = original.holesResolution / original.size.x;
        int x = Mathf.RoundToInt((-2.8125f - origin.x) * cells);
        int z = Mathf.RoundToInt((-10.9375f - origin.z) * cells);
        if (x < 0 || z < 0 || x + 44 > original.holesResolution || z + 11 > original.holesResolution) return;
        bool[,] surface = original.GetHoles(x, z, 44, 11);
        for (int row = 0; row < 11; row++)
            for (int col = 0; col < 44; col++) surface[row,col] = true;
        terrainCopy = Instantiate(original);
        terrainCopy.SetHoles(x, z, surface);
        terrain.terrainData = terrainCopy;
        terrain.GetComponent<TerrainCollider>().terrainData = terrainCopy;
    }

    private void OnDestroy()
    {
        if (terrainCopy) Destroy(terrainCopy);
    }
}
