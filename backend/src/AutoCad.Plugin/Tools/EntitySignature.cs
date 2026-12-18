using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;
using Shared.Geometry;

namespace AutoCad.Plugin.Tools;

/// <summary>
/// A short fingerprint of an entity's geometry (type, bounding box, length), rounded so it ignores noise. Two fingerprints
/// differ exactly when something visible about the entity changed, which is how a trimmed line that kept its handle is told
/// apart from one that was only opened for writing.
/// </summary>
public static class EntitySignature
{
    public static string Of(Entity entity)
    {
        var dxf = Safe(() => entity.GetRXClass().DxfName, "?");

        var box = EntityDescriber.TryGetBox(entity);
        var bounds = box is { } b && Num.R(b.ToArray()) is { } rounded
            ? string.Join(",", rounded.Select(Format))
            : "?";

        var length = "";
        if (entity is Curve curve)
        {
            length = Safe(() => Num.R(curve.GetDistanceAtParameter(curve.EndParam)) is { } l ? Format(l) : "?", "?");
        }

        return $"{dxf}|{bounds}|{length}";
    }

    private static string Format(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static T Safe<T>(Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch
        {
            return fallback;
        }
    }
}
