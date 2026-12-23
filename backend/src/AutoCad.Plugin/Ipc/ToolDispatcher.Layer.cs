using System.Text.Json;
using AutoCad.Plugin.Tools;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

public static partial class ToolDispatcher
{
    private static SetLayerResult DispatchSetLayer(JsonElement args)
    {
        const string tool = "set_layer";
        var parsed = ParseArgs<SetLayerArgs>(args, tool);

        var (names, settings) = Guard(tool, () =>
        {
            var normalized = LayerRules.NormalizeNames(parsed.Names);
            var newName = parsed.NewName is null ? null : LayerRules.NormalizeNewName(parsed.NewName, "'newName'");
            var s = new LayerSettings(parsed.Color, parsed.On, parsed.Frozen, parsed.Locked, parsed.Current, newName, parsed.Create ?? false);
            LayerRules.CheckSettings(normalized, s);
            return (normalized, s);
        });

        return LayerTools.SetLayer(new SetLayerRequest(names, settings));
    }

    private static MoveToLayerResult DispatchMoveToLayer(JsonElement args)
    {
        const string tool = "move_to_layer";
        var parsed = ParseArgs<MoveToLayerArgs>(args, tool);

        var handles = RequireHandles(parsed.Handles, tool);
        var layer = Guard(tool, () => LayerRules.NormalizeNewName(parsed.Layer, "'layer'"));
        return ModifyTools.MoveToLayer(handles, layer);
    }

    private static DeleteLayerResult DispatchDeleteLayer(JsonElement args)
    {
        const string tool = "delete_layer";
        var parsed = ParseArgs<DeleteLayerArgs>(args, tool);

        var name = Guard(tool, () => LayerRules.NormalizeExistingName(parsed.Name, "'name'"));
        return LayerTools.DeleteLayer(name);
    }
}
