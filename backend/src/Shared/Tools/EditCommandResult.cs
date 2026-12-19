using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <summary>
/// The result of an edit that AutoCAD's own command performed on the plugin's behalf (extend, and later fillet, chamfer, break).
/// The same three lists as trim_entity say exactly what changed, because the command may shorten or lengthen an entity in place
/// (it keeps its handle: 'modified') or replace it ('erased' plus 'created').
/// </summary>
/// <param name="Command">The AutoCAD command that ran, lower case: "extend".</param>
/// <param name="Engine">Always "autocad": these edits are AutoCAD's own commands.</param>
/// <param name="Erased">Handles of entities that no longer exist.</param>
/// <param name="Created">Handles of NEW entities.</param>
/// <param name="Modified">Handles of entities that kept their handle but changed.</param>
/// <param name="Entities">Lean descriptions of created and modified entities, at most 20.</param>
public sealed record EditCommandResult(
    string Command,
    string Engine,
    string[] Erased,
    string[] Created,
    string[] Modified,
    EntityInfo[] Entities,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool EntitiesTruncated);
