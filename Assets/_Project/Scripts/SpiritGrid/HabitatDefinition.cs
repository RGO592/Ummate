using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

// One ecosystem on the eco grid as a fixed shape: each pattern cell is an environment at an axial offset from the
// anchor (0,0). It stands only where the grid holds exactly that shape: every pattern cell present with its tile.
// The same kinds in another arrangement do not count. Other Hexes around the shape do not matter, and one Hex can
// belong to several habitats at once. The shape may be turned in 60° steps (Allow Rotation) and flipped left-right
// (Allow Mirror), like a habitat card laid in any of its orientations; it may never be reshaped.
// Exception: Any Connected Shape judges only the kinds and counts, in one touching group of any shape.
[CreateAssetMenu(fileName = "Habitat", menuName = "Susupjung/Habitat")]
public sealed class HabitatDefinition : ScriptableObject
{
    [Serializable]
    public struct PatternCell
    {
        public EnvironmentTileType tile;
        [Tooltip("Axial position relative to the anchor (0,0).")]
        public HexCoord offset;
    }

    [SerializeField, Tooltip("Stable save and event key. Never reuse or change after release.")]
    private string id;
    [SerializeField] private string displayName;
    [SerializeField, Tooltip("The shape: one entry per Hex. The first cell is a convenient anchor (0,0).")]
    private PatternCell[] pattern = new PatternCell[0];
    [SerializeField, Tooltip("Also match the shape turned in 60 degree steps.")]
    private bool allowRotation = true;
    [SerializeField, Tooltip("Also match the shape flipped left-right (and that flip turned, with Allow Rotation).")]
    private bool allowMirror = true;
    [SerializeField, Tooltip("켜면 모양을 보지 않습니다: Pattern의 종류·개수가 서로 붙은 한 덩어리(각 Hex가 다른 하나와 맞닿음)로 있으면 성립. Offset은 무시됩니다.")]
    private bool anyConnectedShape;
    [SerializeField, Tooltip("When one action completes several new habitats, only one is discovered: quest-related first, then the higher priority, then the id.")]
    private int priority;
    [SerializeField, Tooltip("Optional. While this quest is running, the first discovery is not revealed until it reaches the objective below. The pattern itself is still judged in any order.")]
    private string revealQuestId;
    [SerializeField] private string revealObjectiveId;

    public string Id => id;
    public string DisplayName => displayName;
    public int Priority => priority;
    public bool AllowRotation => allowRotation;
    public bool AnyConnectedShape => anyConnectedShape;
    public bool AllowMirror => allowMirror;
    public IReadOnlyList<PatternCell> Pattern => pattern ?? new PatternCell[0];
    public string RevealQuestId => revealQuestId;
    public string RevealObjectiveId => revealObjectiveId;

    // Orientations: 0–5 the shape turned in 60° steps, 6–11 the left-right flipped shape turned the same way.
    private int Orientations => (allowRotation ? 6 : 1) * (allowMirror ? 2 : 1);

    // Axial (q, r) → (r, q) swaps two cube axes: a reflection. The flipped orientations use it before turning.
    private int Turns => allowRotation ? 6 : 1;
    private HexCoord Orient(HexCoord offset, int orientation)
    {
        if (orientation >= Turns) offset = new HexCoord(offset.r, offset.q);
        return offset.Rotate60(orientation % Turns);
    }

    public bool Matches(EcoGridManager grid) => TryFindGroup(grid, null);

    // Any placement of the shape on the grid. `found` (cleared first, may be null) receives its Hexes.
    public bool TryFindGroup(EcoGridManager grid, List<HexCoord> found)
    {
        found?.Clear();
        if (grid == null || pattern == null || pattern.Length == 0) return false;
        if (anyConnectedShape)
        {
            foreach (HexCoord start in grid.CellCoordinates)
                if (TryGrowConnected(grid, start, found)) return true;
            return false;
        }
        foreach (HexCoord anchor in grid.CellCoordinates)
            for (int orientation = 0; orientation < Orientations; orientation++)
                if (MatchesAt(grid, anchor, orientation, found)) return true;
        return false;
    }

    // A placement of the shape that uses this Hex (the one a player action just changed).
    public bool TryFindGroupContaining(EcoGridManager grid, HexCoord coord, List<HexCoord> found)
    {
        found?.Clear();
        if (grid == null || pattern == null || pattern.Length == 0) return false;
        if (anyConnectedShape) return TryGrowConnected(grid, coord, found);
        for (int orientation = 0; orientation < Orientations; orientation++)
            foreach (PatternCell cell in pattern)
            {
                HexCoord placed = Orient(cell.offset, orientation);
                HexCoord anchor = new HexCoord(coord.q - placed.q, coord.r - placed.r);
                if (MatchesAt(grid, anchor, orientation, found)) return true;
            }
        return false;
    }

    private bool MatchesAt(EcoGridManager grid, HexCoord anchor, int orientation, List<HexCoord> found)
    {
        foreach (PatternCell required in pattern)
        {
            EcoGridCell cell = grid.GetCell(anchor + Orient(required.offset, orientation));
            if (cell == null || cell.IsEmpty || cell.TileType != required.tile) return false;
        }
        if (found != null)
        {
            found.Clear();
            foreach (PatternCell required in pattern) found.Add(anchor + Orient(required.offset, orientation));
        }
        return true;
    }

    // Any Connected Shape: a set of Hexes, one per pattern entry with its tile, each touching another of the set,
    // grown from `start`. Patterns are a handful of cells, so a plain backtracking search is enough.
    private bool TryGrowConnected(EcoGridManager grid, HexCoord start, List<HexCoord> found)
    {
        var remaining = new Dictionary<EnvironmentTileType, int>();
        foreach (PatternCell cell in pattern)
            remaining[cell.tile] = remaining.TryGetValue(cell.tile, out int n) ? n + 1 : 1;
        if (!Take(grid, start, remaining)) return false;
        var chosen = new List<HexCoord> { start };
        if (!Grow(grid, chosen, remaining)) return false;
        if (found != null) { found.Clear(); found.AddRange(chosen); }
        return true;
    }

    private static bool Take(EcoGridManager grid, HexCoord coord, Dictionary<EnvironmentTileType, int> remaining)
    {
        EcoGridCell cell = grid.GetCell(coord);
        if (cell == null || cell.IsEmpty || !remaining.TryGetValue(cell.TileType, out int n) || n <= 0) return false;
        remaining[cell.TileType] = n - 1;
        return true;
    }

    private static bool Grow(EcoGridManager grid, List<HexCoord> chosen, Dictionary<EnvironmentTileType, int> remaining)
    {
        bool done = true;
        foreach (int n in remaining.Values) if (n > 0) { done = false; break; }
        if (done) return true;
        for (int i = 0; i < chosen.Count; i++)
            for (int d = 0; d < 6; d++)
            {
                HexCoord next = chosen[i].Neighbor(d);
                if (chosen.Contains(next) || !Take(grid, next, remaining)) continue;
                chosen.Add(next);
                if (Grow(grid, chosen, remaining)) return true;
                chosen.RemoveAt(chosen.Count - 1);
                remaining[grid.GetCell(next).TileType]++;
            }
        return false;
    }

    // "꽃 1 + 버섯 1": the kinds in pattern order with their counts, for the journal.
    public string RequirementText
    {
        get
        {
            var order = new List<EnvironmentTileType>();
            var counts = new Dictionary<EnvironmentTileType, int>();
            foreach (PatternCell cell in Pattern)
            {
                if (cell.tile == EnvironmentTileType.None) continue;
                if (!counts.ContainsKey(cell.tile)) { order.Add(cell.tile); counts[cell.tile] = 0; }
                counts[cell.tile]++;
            }
            var text = new StringBuilder();
            foreach (EnvironmentTileType tile in order)
            {
                if (text.Length > 0) text.Append(" + ");
                text.Append(EnvironmentTileTypes.DisplayName(tile)).Append(' ').Append(counts[tile]);
            }
            return text.ToString();
        }
    }
}
