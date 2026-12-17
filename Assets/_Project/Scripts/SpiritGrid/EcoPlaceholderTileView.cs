using UnityEngine;

// Used when TileSettings has no model prefab. Type-coloured surfaces keep object
// tiles readable; water retains its separately authored surface material.
// A supplied model prefab is instantiated directly by EcoGridManager instead of this view.
[DisallowMultipleComponent]
public sealed class EcoPlaceholderTileView : MonoBehaviour, IEcoTileView
{
    private const float SurfaceHeight = 0.025f;

    private EnvironmentTileType type;
    private float cellSize;
    private float groundInset;
    private Material waterMaterial;
    private Material surfaceMaterial;
    private HexCoord coord;
    private Transform layers;
    private Transform props;
    private Renderer typeSurface;
    private bool overview;
    private static readonly int OverviewMarkId = Shader.PropertyToID("_OverviewMark");
    private MaterialPropertyBlock surfaceProperties;
    private HexDirectionMask mask = (HexDirectionMask)(-1);

    public void Build(EnvironmentTileType tileType, HexCoord cellCoord, float size, float edgeInset, Material material, Material tileSurfaceMaterial = null)
    {
        type = tileType;
        coord = cellCoord;
        cellSize = size;
        groundInset = Mathf.Clamp(edgeInset, 0f, size * 0.1f);
        // An explicit asset reference plus a bundled fallback keeps player builds portable.
        if (type == EnvironmentTileType.Water)
        {
            waterMaterial = material != null ? material : Resources.Load<Material>("SG_WaterSurface");
            if (waterMaterial == null)
                throw new System.InvalidOperationException("SpiritGrid requires Resources/SG_WaterSurface.mat and its .meta file.");
        }
        surfaceMaterial = tileSurfaceMaterial;
        layers = new GameObject("Layers").transform;
        layers.SetParent(transform, false);
        props = new GameObject("Props").transform;
        props.SetParent(transform, false);
        BuildProps();
        SetNeighbors(HexDirectionMask.None);
        // Use the existing distance symbols only when individual plants are too small.
        enabled = type == EnvironmentTileType.Flower || type == EnvironmentTileType.Mushroom;
        if (enabled) LateUpdate();
    }

    // Called by the manager when the cell moves; art is oriented for the new cell.
    public void SetCoord(HexCoord cellCoord)
    {
        if (cellCoord == coord) return;
        coord = cellCoord;
        props.gameObject.SetActive(false);
        Destroy(props.gameObject);
        props = new GameObject("Props").transform;
        props.SetParent(transform, false);
        BuildProps();
        props.gameObject.SetActive(!overview);
    }

    public void SetNeighbors(HexDirectionMask newMask)
    {
        if (newMask == mask || layers == null) return;
        mask = newMask;
        // Replace the whole container: Destroy is deferred, so reusing it would mix old and new pieces.
        layers.gameObject.SetActive(false);
        Destroy(layers.gameObject);
        layers = new GameObject("Layers").transform;
        layers.SetParent(transform, false);
        if (type == EnvironmentTileType.Water) BuildWaterSurface();
        else BuildTypeSurface();
    }

    private void BuildTypeSurface()
    {
        Color color = EnvironmentTileTypes.DefaultColor(type);
        // SG_TileSurface renders after HexGroundTint (2002), before grid lines (3010).
        // The ground fill uses depth bias, so drawing it after this face caused a
        // camera-dependent horizontal cutoff even with different surface heights.
        typeSurface = HexMeshUtil.Create(layers, "ConnectedTypeSurface",
            HexMeshUtil.InsetSurface(cellSize, groundInset, mask), SurfaceHeight,
            color, surfaceMaterial).GetComponent<Renderer>();
        if (overview) ApplyOverview();
    }

    private void LateUpdate()
    {
        Camera camera = Camera.main;
        if (camera == null || typeSurface == null) return;
        float depth = Vector3.Dot(transform.position - camera.transform.position, camera.transform.forward);
        if (depth <= camera.nearClipPlane) return;
        // Use rendered pixels on small screens; at high DPI keep the same map-level detail
        // as 1080p. Different thresholds avoid alternating at the zoom boundary.
        float height = Mathf.Min(camera.scaledPixelHeight, 1080);
        float width = cellSize * transform.lossyScale.x * height * camera.projectionMatrix.m11 * 0.5f;
        if (!camera.orthographic) width /= depth;
        bool wantOverview = width < (overview ? 94f : 78f);
        if (wantOverview == overview || !typeSurface.sharedMaterial.HasProperty(OverviewMarkId)) return;
        overview = wantOverview;
        props.gameObject.SetActive(!overview);
        ApplyOverview();
    }

    private void ApplyOverview()
    {
        // Share the opaque tile face and its depth. A separate coplanar marker would
        // flicker at long range and could cover the outline or spill into another cell.
        surfaceProperties ??= new MaterialPropertyBlock();
        typeSurface.GetPropertyBlock(surfaceProperties);
        float symbol = type == EnvironmentTileType.Flower ? 1f : 2f;
        surfaceProperties.SetVector(OverviewMarkId, new Vector4(overview ? symbol : 0f, 1f / cellSize, 0f, 0f));
        typeSurface.SetPropertyBlock(surfaceProperties);
    }

    // Only exposed water edges retain an inset. Joined faces have no rim or gap.
    private void BuildWaterSurface()
    {
        // Preserve the authored water colours instead of overriding them with DefaultColor(Water).
        HexMeshUtil.Create(layers, "ConnectedWaterSurface",
            HexMeshUtil.InsetSurface(cellSize, groundInset, mask), SurfaceHeight,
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
            EnvironmentTileType.Rock => sceneryRandom.Next(4, 9),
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
            if (type == EnvironmentTileType.Rock)
                scale = (i == 0 ? Range(1.85f, 2.35f) : Range(0.85f, 1.6f)) / radius;
            scale = Mathf.Min(scale, 2.6f / radius);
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
                if (clearance <= best) continue;
                best = clearance;
                centers[i] = candidate;
            }

            // Keep off-centre pivots and authored ground offsets aligned after scaling.
            Vector3 offset = piece.localPosition - center;
            offset.y = piece.localPosition.y;
            piece.localScale *= scale;
            piece.localPosition = centers[i] + offset * scale;
        }
    }
}
