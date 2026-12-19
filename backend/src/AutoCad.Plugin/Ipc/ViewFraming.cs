using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Shared.Geometry;

namespace AutoCad.Plugin.Ipc;

/// <summary>
/// Frames a region of the drawing in the current view, and puts the user's view back on <see cref="Dispose"/>.
/// A command that is given a pick POINT selects whatever is under the pick box on screen, so the point must be visible and
/// the picture not so zoomed out that unrelated objects share the same few pixels. Framing the target itself guarantees both.
/// </summary>
public sealed class ViewFraming : IDisposable
{
    private readonly Editor _editor;
    private readonly ViewTableRecord _original;
    private bool _framed;

    private ViewFraming(Editor editor)
    {
        _editor = editor;
        _original = editor.GetCurrentView();
    }

    /// <summary>Centres the view on <paramref name="world"/> (a world-coordinate box) with some margin, keeping the window's shape.</summary>
    public static ViewFraming Frame(Editor editor, Box world)
    {
        var framing = new ViewFraming(editor);
        framing.Apply(world);
        return framing;
    }

    private void Apply(Box world)
    {
        using var view = _editor.GetCurrentView();

        var width = world.MaxX - world.MinX;
        var height = world.MaxY - world.MinY;
        var diagonal = Math.Sqrt(width * width + height * height);

        // A point-sized target: keep the user's scale and just centre on it.
        var frameHeight = diagonal > 1e-9 ? diagonal * 1.3 : view.Height;

        var aspect = view.Height > 0 ? view.Width / view.Height : 1.0;
        var centerWorld = new Point3d((world.MinX + world.MaxX) / 2, (world.MinY + world.MaxY) / 2, 0);
        var centerDisplay = centerWorld.TransformBy(WorldToDisplay(view));

        view.CenterPoint = new Point2d(centerDisplay.X, centerDisplay.Y);
        view.Height = frameHeight;
        view.Width = frameHeight * aspect;

        _editor.SetCurrentView(view);
        _framed = true;
    }

    /// <summary>The matrix from world coordinates to the display coordinate system of <paramref name="view"/> (the screen plane).</summary>
    private static Matrix3d WorldToDisplay(ViewTableRecord view)
    {
        var displayToWorld = Matrix3d.PlaneToWorld(view.ViewDirection);
        displayToWorld = Matrix3d.Displacement(view.Target - Point3d.Origin) * displayToWorld;
        displayToWorld = Matrix3d.Rotation(-view.ViewTwist, view.ViewDirection, view.Target) * displayToWorld;
        return displayToWorld.Inverse();
    }

    public void Dispose()
    {
        try
        {
            if (_framed)
            {
                _editor.SetCurrentView(_original);
                _framed = false;
            }
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            // The view is a convenience; failing to restore it must not hide the result of the command.
        }
        finally
        {
            _original.Dispose();
        }
    }
}
