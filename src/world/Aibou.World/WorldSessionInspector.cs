using System.Numerics;
using System.Text.Json;
using Aibou.Core.Hosting;

namespace Aibou.World;

/// <summary>Reports every live entity's identity and placement, and its component values on request.</summary>
internal sealed class WorldSessionInspector(EntityWorld world) : ISessionInspector
{
    public string Name => "world";

    public void Write(Utf8JsonWriter writer, SessionInspectRequest request)
    {
        IComponentTable[] tables = request.Components ? world.SnapshotTables() : [];
        writer.WriteStartObject();
        writer.WriteNumber("entityCount", world.EntityCount);
        writer.WriteStartArray("entities");
        for (int slot = 0; slot < world.Registry.HighWaterSlot; slot++)
        {
            if (!world.Registry.TryGetLiveId(slot, out EntityId id))
            {
                continue;
            }
            string name = world.GetName(id);
            if (request.Entity is not null && !string.Equals(name, request.Entity, StringComparison.Ordinal))
            {
                continue;
            }

            writer.WriteStartObject();
            writer.WriteNumber("id", id.RawValue);
            writer.WriteString("name", name);
            if (world.HasTransforms3D)
            {
                Write3D(writer, world.Transforms, slot);
            }
            if (world.HasTransforms2D)
            {
                Write2D(writer, world.Transforms2D, slot);
            }
            if (request.Components)
            {
                WriteComponents(writer, tables, id);
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void Write3D(Utf8JsonWriter writer, TransformStorage transforms, int slot)
    {
        WriteValue(writer, "position", transforms.GetPosition(slot));
        WriteValue(writer, "worldPosition", transforms.GetWorldMatrix(slot).Translation);
        WriteValue(writer, "rotation", transforms.GetRotation(slot));
        WriteValue(writer, "scale", transforms.GetScale(slot));
    }

    // Suffixed because a world can hold both kinds of transform for the same entity.
    private static void Write2D(Utf8JsonWriter writer, Transform2DStorage transforms, int slot)
    {
        WriteValue(writer, "position2D", transforms.GetPosition(slot));
        WriteValue(writer, "worldPosition2D", transforms.GetWorldMatrix(slot).Translation);
        WriteValue(writer, "rotation2D", transforms.GetRotation(slot));
        WriteValue(writer, "scale2D", transforms.GetScale(slot));
        WriteValue(writer, "depth2D", transforms.GetDepth(slot));
    }

    private static void WriteComponents(Utf8JsonWriter writer, IComponentTable[] tables, EntityId id)
    {
        writer.WriteStartObject("components");
        foreach (IComponentTable table in tables)
        {
            if (table.Has(id))
            {
                writer.WritePropertyName(table.ComponentType.FullName ?? table.ComponentType.Name);
                ComponentJsonWriter.Write(writer, table.GetBoxed(id), table.ComponentSize);
            }
        }
        writer.WriteEndObject();
    }

    private static void WriteValue(Utf8JsonWriter writer, string name, object value)
    {
        writer.WritePropertyName(name);
        ComponentJsonWriter.Write(writer, value);
    }
}
