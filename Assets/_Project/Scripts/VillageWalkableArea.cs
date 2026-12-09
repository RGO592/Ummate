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
        foreach (Transform model in terrain.transform.parent)
        {
            string n = model.name;
            if (n.StartsWith("SM_Bridge_01"))
            {
                foreach (MeshFilter mesh in model.GetComponentsInChildren<MeshFilter>())
                    if (mesh.sharedMesh && !mesh.GetComponent<Collider>())
                        mesh.gameObject.AddComponent<MeshCollider>().sharedMesh = mesh.sharedMesh;
                continue;
            }
            bool house = n.Contains("House") || n == "SM_Association" || n == "SM_Windmill";
            bool fence = n.StartsWith("SM_Fence_");
            bool round = n == "SM_Fountain" || n == "SM_Well" || n == "SM_Streetlight" || n == "SM_Sign_Post";
            if ((!house && !fence && !round && n != "SM_Bench" && n != "SM_Board" && n != "SM_Stop")
                || model.GetComponentInChildren<Collider>()) continue;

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
                size.x *= house ? .78f : .95f;
                size.z *= house ? .78f : .95f;
                Box(n, center, yaw, size);
                if (n == "SM_Common_House_01")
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
