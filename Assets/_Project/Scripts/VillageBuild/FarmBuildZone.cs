using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Where farm facilities (FarmPlot, TreePlot) may be newly placed or moved in village build mode.
// Put one or more of these in the scene and size the BoxCollider over the fenced farm space (top view: only X/Z
// count). The box is only an editable volume: it is switched off in play so it never blocks walking, interaction,
// animals or the build overlap check. Other facilities (flower beds, future buildings) are not limited by it.
// Facilities already in the scene or in a save are never removed or re-checked; only new positions are.
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class FarmBuildZone : MonoBehaviour
{
    public const string OutsideMessage = "이곳에는 설치할 수 없습니다.";

    private static readonly List<FarmBuildZone> zones = new List<FarmBuildZone>();
    private static readonly HashSet<int> warnedScenes = new HashSet<int>();

    private BoxCollider box;

    private void Awake()
    {
        box = GetComponent<BoxCollider>();
        box.enabled = false;
    }

    private void OnEnable() { if (!zones.Contains(this)) zones.Add(this); }
    private void OnDisable() => zones.Remove(this);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession()
    {
        zones.Clear();
        warnedScenes.Clear();
    }

    // FarmPlot and TreePlot facilities only.
    public static bool Restricts(VillageFacilityDefinition facility) =>
        facility != null && facility.Prefab != null &&
        (facility.Prefab.GetComponent<FarmPlot>() != null || facility.Prefab.GetComponent<TreePlot>() != null);

    // True when every cell centre and footprint corner lies inside some zone of the scene.
    // A scene without any zone allows everything (one warning), so Q01 never becomes impossible before placement.
    public static bool Allows(Scene scene, RectInt cells, float groundHeight)
    {
        bool any = false;
        foreach (FarmBuildZone zone in zones)
            if (zone != null && zone.gameObject.scene == scene) { any = true; break; }
        if (!any)
        {
            if (warnedScenes.Add(scene.handle))
                Debug.LogWarning($"FarmBuildZone: {scene.name}에 FarmBuildZone이 없어 밭/나무 설치 구역 제한이 꺼져 있습니다. " +
                                 "농장 울타리 공간에 FarmBuildZone(BoxCollider)을 배치해 주세요.");
            return true;
        }

        const float inset = 0.05f;
        if (!Inside(scene, new Vector3(cells.xMin + inset, groundHeight, cells.yMin + inset)) ||
            !Inside(scene, new Vector3(cells.xMax - inset, groundHeight, cells.yMin + inset)) ||
            !Inside(scene, new Vector3(cells.xMin + inset, groundHeight, cells.yMax - inset)) ||
            !Inside(scene, new Vector3(cells.xMax - inset, groundHeight, cells.yMax - inset)))
            return false;
        for (int x = cells.xMin; x < cells.xMax; x++)
            for (int z = cells.yMin; z < cells.yMax; z++)
                if (!Inside(scene, new Vector3(x + 0.5f, groundHeight, z + 0.5f))) return false;
        return true;
    }

    private static bool Inside(Scene scene, Vector3 point)
    {
        foreach (FarmBuildZone zone in zones)
            if (zone != null && zone.gameObject.scene == scene && zone.Contains(point)) return true;
        return false;
    }

    // Top-view test against the (possibly rotated / scaled) box; height is ignored.
    private bool Contains(Vector3 world)
    {
        if (box == null) box = GetComponent<BoxCollider>();
        Vector3 local = transform.InverseTransformPoint(world) - box.center;
        Vector3 half = box.size * 0.5f;
        return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.z) <= half.z;
    }

    private void OnDrawGizmos()
    {
        BoxCollider shape = box != null ? box : GetComponent<BoxCollider>();
        if (shape == null) return;
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = new Color(0.3f, 0.85f, 0.3f, 0.18f);
        Gizmos.DrawCube(shape.center, shape.size);
        Gizmos.color = new Color(0.3f, 0.85f, 0.3f, 0.9f);
        Gizmos.DrawWireCube(shape.center, shape.size);
    }
}
