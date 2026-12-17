using UnityEngine;

// Land scenery stands directly on Spirit's terrain. Only water needs a tile face.
[DisallowMultipleComponent]
public sealed class EcoPlaceholderTileView : MonoBehaviour, IEcoTileView
{
    private const float SurfaceHeight = 0.025f;
    private EnvironmentTileType type;
    private float cellSize;
    private float groundInset;
    private Material waterMaterial;
    private HexCoord coord;
    private Transform props;
    private GameObject waterSurface;
    private HexDirectionMask mask = (HexDirectionMask)(-1);

    public void Build(EnvironmentTileType tileType, HexCoord cellCoord, float size, float edgeInset, Material material)
    {
        type = tileType;
        coord = cellCoord;
        cellSize = size;
        if (type == EnvironmentTileType.Water)
        {
            groundInset = Mathf.Clamp(edgeInset, 0f, size * 0.1f);
            waterMaterial = material != null ? material : Resources.Load<Material>("SG_WaterSurface");
            SetNeighbors(HexDirectionMask.None);
            return;
        }
        props = new GameObject("Props").transform;
        props.SetParent(transform, false);
        BuildProps();
    }

    public void SetCoord(HexCoord cellCoord)
    {
        if (coord == cellCoord) return;
        coord = cellCoord;
        if (type == EnvironmentTileType.Water) BuildWaterSurface();
    }

    public void SetNeighbors(HexDirectionMask newMask)
    {
        if (type != EnvironmentTileType.Water || mask == newMask) return;
        mask = newMask;
        BuildWaterSurface();
    }

    private void BuildWaterSurface()
    {
        if (waterSurface)
        {
            waterSurface.SetActive(false);
            Destroy(waterSurface);
        }
        Mesh mesh = HexMeshUtil.InsetSurface(cellSize, groundInset, mask);
        Vector3[] vertices = mesh.vertices;
        var uv = new Vector2[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 p = vertices[i] + HexMetrics.LocalCenter(coord, cellSize);
            uv[i] = new Vector2(p.x, p.z) / cellSize;
        }
        mesh.uv = uv;
        mesh.RecalculateTangents();
        waterSurface = HexMeshUtil.Create(transform, "ConnectedWaterSurface", mesh, SurfaceHeight,
            Color.white, waterMaterial, tintMaterial: false);
    }

    // Keep cosmetic variation independent of gameplay RNG and neighbour refreshes.
    private static readonly System.Random sceneryRandom = new System.Random();

    private static float Range(float min, float max) =>
        Mathf.Lerp(min, max, (float)sceneryRandom.NextDouble());

    // The authored arrangements are centred on a 10 m hex. Only vary the art.
    private void BuildProps()
    {
        if (type == EnvironmentTileType.Water) return;
        var model = Resources.Load<GameObject>("HexScenery/" + type);
        if (!model)
        {
            Debug.LogError($"Missing HexScenery/{type}", this);
            return;
        }
        var art = Instantiate(model, props, false).transform;
        art.localPosition = Vector3.up * SurfaceHeight;
        art.localScale = Vector3.one * Mathf.Min(cellSize / 10f, 1f);
        art.localRotation = Quaternion.identity;
        int count = type switch
        {
            EnvironmentTileType.Flower => sceneryRandom.Next(18, 33),
            EnvironmentTileType.Mushroom => sceneryRandom.Next(10, 20),
            EnvironmentTileType.Rock => sceneryRandom.Next(3, 6),
            _ => sceneryRandom.Next(4, 9)
        };

        int originals = art.childCount;
        if (originals == 0) return;
        // Copy before varying transforms so scale and rotation never accumulate.
        for (int i = originals; i < count; i++)
            Instantiate(art.GetChild(sceneryRandom.Next(originals)), art, false);

        var centers = new Vector3[count];
        var radii = new float[count];
        var margins = new float[6];
        for (int i = 0; i < count; i++)
        {
            Transform piece = art.GetChild(i);
            piece.localRotation = Quaternion.AngleAxis(Range(0f, 360f), Vector3.up) * piece.localRotation;
            var mesh = piece.GetComponentInChildren<MeshRenderer>();
            if (!mesh) continue;

            // Project the rotated model bounds into the 10 m hex's local plane.
            Bounds b = mesh.localBounds;
            Matrix4x4 matrix = art.worldToLocalMatrix * mesh.localToWorldMatrix;
            Vector3 center = matrix.MultiplyPoint3x4(b.center);
            Vector3 x = matrix.MultiplyVector(Vector3.right * b.extents.x);
            Vector3 y = matrix.MultiplyVector(Vector3.up * b.extents.y);
            Vector3 z = matrix.MultiplyVector(Vector3.forward * b.extents.z);
            float radius = 0f;
            for (int edge = 0; edge < 6; edge++)
            {
                Vector3 n = HexMetrics.EdgeNormal(edge);
                margins[edge] = Mathf.Abs(Vector3.Dot(n, x)) + Mathf.Abs(Vector3.Dot(n, y))
                    + Mathf.Abs(Vector3.Dot(n, z));
                radius = Mathf.Max(radius, margins[edge]);
            }
            if (radius < 0.001f) continue;

            float scale = Range(0.85f, 1.35f);
            if (type == EnvironmentTileType.Mushroom) scale *= 0.6f;
            if (type == EnvironmentTileType.Rock)
                scale = (i == 0 ? Range(3.65f, 4.2f) : Range(1.65f, 2.5f)) / radius;
            else scale = Mathf.Min(scale, 2.6f / radius);
            radii[i] = radius * scale;

            // Prefer open space. Each direction has its own limit so corners stay usable.
            float best = float.NegativeInfinity;
            for (int sample = 0; sample < 24; sample++)
            {
                Vector3 direction = Quaternion.Euler(0f, Range(0f, 360f), 0f) * Vector3.right;
                float limit = 6f;
                for (int edge = 0; edge < 6; edge++)
                {
                    float dot = Vector3.Dot(direction, HexMetrics.EdgeNormal(edge));
                    if (dot > 0f) limit = Mathf.Min(limit, (4.94f - margins[edge] * scale) / dot);
                }
                Vector3 candidate = direction * (limit * Mathf.Sqrt(Range(0f, 1f)));
                float clearance = 10f;
                for (int j = 0; j < i; j++)
                    clearance = Mathf.Min(clearance, Vector3.Distance(candidate, centers[j]) - radii[j]);
                // Satellites meet the main outcrop instead of ringing the outer edge.
                if (type == EnvironmentTileType.Rock && i > 0)
                {
                    float distance = Vector3.Distance(candidate, centers[0]);
                    clearance = Mathf.Min(clearance, 2f) - 2f * Mathf.Abs(distance - radii[0] * 0.77f);
                }
                if (clearance <= best) continue;
                best = clearance;
                centers[i] = candidate;
            }

            // Keep off-centre pivots and authored ground offsets aligned after scaling.
            Vector3 offset = piece.localPosition - center;
            offset.y = piece.localPosition.y;
            piece.localScale *= scale;
            piece.localPosition = centers[i] + offset * scale;
            float height = 2f * (Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y)) * scale;
            if (type == EnvironmentTileType.Rock)
            {
                // The cliff FBXs use local Z as up. Raise the peaks without widening the footprint.
                float rise = i == 0 ? Range(1.35f, 1.6f) : Range(1.05f, 1.25f);
                piece.localScale = Vector3.Scale(piece.localScale, new Vector3(1f, 1f, rise));
                height *= rise;
                // Seat the base below grade regardless of the imported cliff's pivot.
                Vector3 position = piece.localPosition;
                position.y = height * 0.32f - (center.y - offset.y) * scale * rise;
                piece.localPosition = position;
            }
            if (type == EnvironmentTileType.Tree || type == EnvironmentTileType.Rock)
            {
                Vector3 axis = centers[i];
                float footprint = radii[i] * 0.64f;
                if (type == EnvironmentTileType.Tree)
                {
                    axis = piece.localPosition;
                    footprint = Mathf.Clamp(radii[i] * 0.21f, 0.18f, 0.56f);
                }
                // Use a uniformly scaled upright parent, independent of imported mesh axes.
                var body = art.gameObject.AddComponent<CapsuleCollider>();
                body.radius = footprint;
                body.height = Mathf.Max(1.1f, height * 0.85f, 2f * footprint);
                axis.y = body.height * 0.5f - SurfaceHeight;
                if (type == EnvironmentTileType.Rock) axis.y -= footprint * 0.5f;
                body.center = axis;
            }
        }
    }
}
