using System.Collections.Generic;
using System.Linq;

// Story state outside quest objectives (first visits and today's gathered weeds). Saved as a plain string
// list in GameSaveData.storyFlags; a new game or an older save starts with none.
public static class StoryFlags
{
    private static readonly HashSet<string> flags = new HashSet<string>();
    public static event System.Action Restored;

    public static bool Has(string flag) => flags.Contains(flag);
    public static void Set(string flag) => flags.Add(flag);
    public static void Clear(string flag) => flags.Remove(flag);
    public static string[] Capture() => flags.OrderBy(f => f).ToArray();

    public static void Restore(string[] saved)
    {
        flags.Clear();
        if (saved != null) foreach (string flag in saved) if (!string.IsNullOrEmpty(flag)) flags.Add(flag);
        Restored?.Invoke();
    }
}
