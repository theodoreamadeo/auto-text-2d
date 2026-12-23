using Autodesk.AutoCAD.ApplicationServices;
using AutoCad.Plugin.Tools;

namespace AutoCad.Plugin.Ipc;

/// <summary>
/// Runs create_hatch for a point inside command context. The whole build is synchronous, so it simply runs to the end inside the
/// command-context callback; the interactive host reports its result like any other plan.
/// </summary>
internal static class HatchByPoint
{
    public static object Run(Document doc, HatchByPointPlan plan)
    {
        // Command context normally holds the document lock already; taking it again is harmless, and makes the write safe either way.
        using var documentLock = doc.LockDocument();
        return HatchTools.CreateHatch(plan.Request);
    }
}
