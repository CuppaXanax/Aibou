using System.Numerics;
using Aibou.Content.Assets;

namespace Aibou.Content.Serialization;

public static partial class AibouBinaryCodec
{
    private static void WriteAvatar(BinaryWriter writer, AvatarDefinition avatar)
    {
        void Array<T>(T[] values, Action<T> write)
        {
            writer.Write(values.Length);
            foreach (var item in values)
            {
                write(item);
            }
        }
        void Range(AvatarRangeMap value)
        {
            writer.Write(value.InputMaxDegrees);
            writer.Write(value.OutputScale);
        }
        var metadata = avatar.Metadata;
        writer.Write(metadata.Format);
        writer.Write(metadata.Name);
        writer.Write(metadata.Version);
        Array(metadata.Authors, writer.Write);
        writer.Write(metadata.CopyrightInformation);
        writer.Write(metadata.ContactInformation);
        Array(metadata.References, writer.Write);
        writer.Write(metadata.ThirdPartyLicenses);
        writer.Write(metadata.LicenseUrl);
        writer.Write(metadata.Permissions.Count);
        foreach (var (key, value) in metadata.Permissions.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            writer.Write(key);
            writer.Write(value);
        }
        Array(avatar.Expressions, e =>
        {
            writer.Write(e.Name);
            writer.Write(e.IsPreset);
            writer.Write(e.IsBinary);
            writer.Write((byte)e.OverrideBlink);
            writer.Write((byte)e.OverrideLookAt);
            writer.Write((byte)e.OverrideMouth);
            Array(e.MorphBinds, b =>
            {
                writer.Write(b.PrimitiveIndex);
                writer.Write(b.MorphIndex);
                writer.Write(b.Weight);
            });
            Array(e.MaterialBinds, b =>
            {
                writer.Write(b.MaterialIndex);
                writer.Write(b.Parameter);
                writer.Write(b.Target.X);
                writer.Write(b.Target.Y);
                writer.Write(b.Target.Z);
                writer.Write(b.Target.W);
            });
            Array(e.TextureBinds, b =>
            {
                writer.Write(b.MaterialIndex);
                writer.Write(b.Scale.X);
                writer.Write(b.Scale.Y);
                writer.Write(b.Offset.X);
                writer.Write(b.Offset.Y);
            });
            Array(e.BoneBinds, b =>
            {
                writer.Write(b.JointIndex);
                WriteVector3(writer, b.Translation);
                WriteQuaternion(writer, b.Rotation);
            });
        });
        Array(avatar.Springs, spring =>
        {
            writer.Write(spring.Name);
            writer.Write(spring.CenterJointIndex);
            Array(spring.Joints, j =>
            {
                writer.Write(j.JointIndex);
                writer.Write(j.HitRadius);
                writer.Write(j.Stiffness);
                writer.Write(j.GravityPower);
                WriteVector3(writer, j.GravityDirection);
                writer.Write(j.DragForce);
            });
            Array(spring.ColliderIndices, writer.Write);
        });
        Array(avatar.Colliders, c =>
        {
            writer.Write(c.JointIndex);
            WriteVector3(writer, c.Offset);
            WriteVector3(writer, c.Tail);
            writer.Write(c.Radius);
        });
        Array(avatar.Constraints, c =>
        {
            writer.Write(c.JointIndex);
            writer.Write(c.SourceJointIndex);
            writer.Write((byte)c.Kind);
            WriteVector3(writer, c.Axis);
            writer.Write(c.Weight);
        });
        writer.Write(avatar.LookAt != null);
        if (avatar.LookAt is { } gaze)
        {
            writer.Write(gaze.UseExpressions);
            WriteVector3(writer, gaze.OffsetFromHead);
            Range(gaze.HorizontalInner);
            Range(gaze.HorizontalOuter);
            Range(gaze.VerticalUp);
            Range(gaze.VerticalDown);
        }
        writer.Write(avatar.FirstPerson != null);
        if (avatar.FirstPerson is { } first)
        {
            writer.Write(first.JointIndex);
            WriteVector3(writer, first.Offset);
            Array(first.Annotations, a =>
            {
                writer.Write(a.PrimitiveIndex);
                writer.Write((byte)a.Visibility);
            });
        }
    }

    private static AvatarDefinition ReadAvatar(BinaryReader reader)
    {
        T[] Array<T>(Func<T> read)
        {
            var result = new T[ReadParameterCount(reader)];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = read();
            }
            return result;
        }
        AvatarRangeMap Range() => new(reader.ReadSingle(), reader.ReadSingle());
        var metadata = new AvatarMetadata
        {
            Format = reader.ReadString(),
            Name = reader.ReadString(),
            Version = reader.ReadString(),
            Authors = Array(reader.ReadString),
            CopyrightInformation = reader.ReadString(),
            ContactInformation = reader.ReadString(),
            References = Array(reader.ReadString),
            ThirdPartyLicenses = reader.ReadString(),
            LicenseUrl = reader.ReadString()
        };
        int permissionCount = ReadParameterCount(reader);
        for (int i = 0; i < permissionCount; i++)
        {
            metadata.Permissions.Add(reader.ReadString(), reader.ReadString());
        }
        return new AvatarDefinition
        {
            Metadata = metadata,
            Expressions = Array(() => new AvatarExpression
            {
                Name = reader.ReadString(),
                IsPreset = reader.ReadBoolean(),
                IsBinary = reader.ReadBoolean(),
                OverrideBlink = (AvatarOverride)reader.ReadByte(),
                OverrideLookAt = (AvatarOverride)reader.ReadByte(),
                OverrideMouth = (AvatarOverride)reader.ReadByte(),
                MorphBinds = Array(() => new AvatarMorphBind(reader.ReadInt32(), reader.ReadInt32(), reader.ReadSingle())),
                MaterialBinds = Array(() => new AvatarMaterialBind(reader.ReadInt32(), reader.ReadString(),
                    new Vector4(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()))),
                TextureBinds = Array(() => new AvatarTextureBind(reader.ReadInt32(),
                    new(reader.ReadSingle(), reader.ReadSingle()), new(reader.ReadSingle(), reader.ReadSingle()))),
                BoneBinds = Array(() => new AvatarBoneBind(reader.ReadInt32(), ReadVector3(reader), ReadQuaternion(reader)))
            }),
            Springs = Array(() => new AvatarSpring
            {
                Name = reader.ReadString(),
                CenterJointIndex = reader.ReadInt32(),
                Joints = Array(() => new AvatarSpringJoint(reader.ReadInt32(), reader.ReadSingle(), reader.ReadSingle(),
                    reader.ReadSingle(), ReadVector3(reader), reader.ReadSingle())),
                ColliderIndices = Array(reader.ReadInt32)
            }),
            Colliders = Array(() => new AvatarCollider(reader.ReadInt32(), ReadVector3(reader), ReadVector3(reader), reader.ReadSingle())),
            Constraints = Array(() => new AvatarConstraint(reader.ReadInt32(), reader.ReadInt32(),
                (AvatarConstraintKind)reader.ReadByte(), ReadVector3(reader), reader.ReadSingle())),
            LookAt = !reader.ReadBoolean() ? null : new AvatarLookAt
            {
                UseExpressions = reader.ReadBoolean(),
                OffsetFromHead = ReadVector3(reader),
                HorizontalInner = Range(),
                HorizontalOuter = Range(),
                VerticalUp = Range(),
                VerticalDown = Range()
            },
            FirstPerson = !reader.ReadBoolean() ? null : new AvatarFirstPerson
            {
                JointIndex = reader.ReadInt32(),
                Offset = ReadVector3(reader),
                Annotations = Array(() => new AvatarMeshAnnotation(reader.ReadInt32(), (AvatarVisibility)reader.ReadByte()))
            }
        };
    }
}
