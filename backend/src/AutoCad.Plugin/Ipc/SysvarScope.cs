using System.Globalization;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Shared.Commands;

namespace AutoCad.Plugin.Ipc;

/// <summary>
/// Temporarily changes AutoCAD system variables for one command, and puts every one back on every exit path. Each change is
/// confirmed by reading it back: a command that runs in a mode we did not intend can do real damage (quick TRIM mode, for
/// instance, deletes an object that crosses nothing, and would treat our cutting edges as things to trim), so a value AutoCAD
/// does not keep means the command is not started at all.
/// </summary>
public sealed class SysvarScope : IDisposable
{
    private readonly List<(string Name, object Original)> _saved = [];

    /// <summary>
    /// Sets <paramref name="name"/> and confirms it. Throws <see cref="InvalidOperationException"/> if AutoCAD does not have the
    /// variable, rejects the value, or does not keep it. Whatever was changed is still restored by <see cref="Dispose"/>.
    /// Whole numbers (modes) and decimals (a fillet radius) both work.
    /// </summary>
    public void Set(string name, double value)
    {
        var original = Read(name);

        // Registered BEFORE the write, so even a half-applied change is put back by Dispose.
        _saved.Add((name, original));

        Write(name, original, value);

        if (Math.Abs(Convert.ToDouble(Read(name), CultureInfo.InvariantCulture) - value) > 1e-9)
        {
            throw new InvalidOperationException(
                $"AutoCAD did not keep {name} = {value.ToString(CultureInfo.InvariantCulture)} when it was read back.");
        }
    }

    /// <summary>Like <see cref="Set"/> but for a variable that is only a nicety: returns false instead of throwing.</summary>
    public bool TrySet(string name, double value)
    {
        try
        {
            Set(name, value);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        for (var i = _saved.Count - 1; i >= 0; i--)
        {
            var (name, original) = _saved[i];
            try
            {
                // Same type-tolerant write as Set: writing the original object back as it came out of GetSystemVariable is NOT
                // safe, because the type GetSystemVariable reports is not always the type SetSystemVariable accepts.
                Write(name, original, Convert.ToDouble(original, CultureInfo.InvariantCulture));
            }
            catch (Exception)
            {
                // Nothing sensible to do if AutoCAD refuses to take the user's own value back.
            }
        }

        _saved.Clear();
    }

    private static object Read(string name)
    {
        try
        {
            return Application.GetSystemVariable(name);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"AutoCAD has no readable system variable {name} ({ex.Message}).");
        }
    }

    /// <summary>
    /// Writes a number, trying the types AutoCAD may expect in the order <see cref="SysvarValues.Candidates"/> gives (the type
    /// the current value came back as first). The first one AutoCAD accepts wins.
    /// </summary>
    private static void Write(string name, object current, double value)
    {
        var attempts = SysvarValues.Candidates(current.GetType(), value);

        Exception? last = null;
        foreach (var candidate in attempts)
        {
            try
            {
                Application.SetSystemVariable(name, candidate);
                return;
            }
            catch (Exception ex)
            {
                last = ex;
            }
        }

        throw new InvalidOperationException(
            $"AutoCAD would not accept {name} = {value.ToString(CultureInfo.InvariantCulture)} ({last?.Message}; " +
            $"tried {string.Join(", ", attempts.Select(a => a.GetType().Name))}; the current value is reported as {current.GetType().Name}).");
    }
}
