using System.Runtime.InteropServices;
using System.Text;

namespace Aibou.RHI.Vulkan;

internal static class VulkanSpirvReflection
{
    private const uint SpirvMagic = 0x07230203;
    private const ushort OpTypeBool = 20;
    private const ushort OpTypeInt = 21;
    private const ushort OpTypeFloat = 22;
    private const ushort OpTypeVector = 23;
    private const ushort OpTypeMatrix = 24;
    private const ushort OpTypeArray = 28;
    private const ushort OpTypeRuntimeArray = 29;
    private const ushort OpTypeStruct = 30;
    private const ushort OpTypePointer = 32;
    private const ushort OpTypeAccelerationStructureKHR = 5341;
    private const ushort OpConstant = 43;
    private const ushort OpVariable = 59;
    private const ushort OpDecorate = 71;
    private const ushort OpMemberDecorate = 72;
    private const uint DecorationArrayStride = 6;
    private const uint DecorationMatrixStride = 7;
    private const uint DecorationBlock = 2;
    private const uint DecorationBinding = 33;
    private const uint DecorationDescriptorSet = 34;
    private const uint DecorationOffset = 35;
    private const uint DecorationRowMajor = 4;
    private const uint StorageClassPushConstant = 9;

    internal static SpirvModuleReflection Inspect(ReadOnlySpan<byte> bytecode, uint stageFlags)
    {
        if (bytecode.IsEmpty)
        {
            return new SpirvModuleReflection(stageFlags, [], [], []);
        }
        if (bytecode.Length % sizeof(uint) != 0)
        {
            throw new ArgumentException("SPIR-V bytecode length must be a multiple of four.", nameof(bytecode));
        }

        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(bytecode);
        if (words.Length < 5 || words[0] != SpirvMagic)
        {
            throw new ArgumentException("Generated Vulkan layouts require a valid SPIR-V module.", nameof(bytecode));
        }

        Dictionary<uint, SpirvType> types = [];
        Dictionary<uint, uint> constants = [];
        Dictionary<uint, Dictionary<uint, uint>> decorations = [];
        Dictionary<(uint Structure, uint Member), Dictionary<uint, uint>> memberDecorations = [];
        List<SpirvVariable> variables = [];
        List<uint> pushBlockSizes = [];
        List<string> pushBlockSignatures = [];

        int offset = 5;
        while (offset < words.Length)
        {
            uint instruction = words[offset];
            int wordCount = checked((int)(instruction >> 16));
            ushort opcode = (ushort)instruction;
            if (wordCount == 0 || offset > words.Length - wordCount)
            {
                throw new ArgumentException("SPIR-V instruction is truncated or malformed.", nameof(bytecode));
            }

            ReadOnlySpan<uint> operands = words.Slice(offset + 1, wordCount - 1);
            switch (opcode)
            {
                case OpTypeBool when operands.Length >= 1:
                    types[operands[0]] = new SpirvType(SpirvTypeKind.Scalar, Width: 32, ScalarKind: "bool");
                    break;
                case OpTypeInt when operands.Length >= 3:
                    types[operands[0]] = new SpirvType(
                        SpirvTypeKind.Scalar,
                        Width: operands[1],
                        ScalarKind: operands[2] == 0 ? "uint" : "int");
                    break;
                case OpTypeFloat when operands.Length >= 2:
                    types[operands[0]] = new SpirvType(SpirvTypeKind.Scalar, Width: operands[1], ScalarKind: "float");
                    break;
                case OpTypeVector when operands.Length >= 3:
                    types[operands[0]] = new SpirvType(SpirvTypeKind.Vector, ElementType: operands[1], Count: operands[2]);
                    break;
                case OpTypeMatrix when operands.Length >= 3:
                    types[operands[0]] = new SpirvType(SpirvTypeKind.Matrix, ElementType: operands[1], Count: operands[2]);
                    break;
                case OpTypeArray when operands.Length >= 3:
                    types[operands[0]] = new SpirvType(SpirvTypeKind.Array, ElementType: operands[1], LengthId: operands[2]);
                    break;
                case OpTypeRuntimeArray when operands.Length >= 2:
                    types[operands[0]] = new SpirvType(SpirvTypeKind.RuntimeArray, ElementType: operands[1]);
                    break;
                case OpTypeStruct when operands.Length >= 1:
                    types[operands[0]] = new SpirvType(SpirvTypeKind.Struct, StructureMembers: operands[1..].ToArray());
                    break;
                case OpTypePointer when operands.Length >= 3:
                    types[operands[0]] = new SpirvType(
                        SpirvTypeKind.Pointer,
                        ElementType: operands[2],
                        StorageClass: operands[1]);
                    break;
                case OpTypeAccelerationStructureKHR when operands.Length >= 1:
                    types[operands[0]] = new SpirvType(SpirvTypeKind.AccelerationStructure);
                    break;
                case OpConstant when operands.Length >= 3:
                    constants[operands[1]] = operands[2];
                    break;
                case OpVariable when operands.Length >= 3:
                    variables.Add(new SpirvVariable(operands[1], operands[0], operands[2]));
                    break;
                case OpDecorate when operands.Length >= 2:
                    AddDecoration(decorations, operands[0], operands[1], operands.Length >= 3 ? operands[2] : 0);
                    break;
                case OpMemberDecorate when operands.Length >= 3:
                    AddMemberDecoration(
                        memberDecorations,
                        (operands[0], operands[1]),
                        operands[2],
                        operands.Length >= 4 ? operands[3] : 0);
                    break;
            }
            offset += wordCount;
        }

        List<(uint Set, uint Binding, uint StorageClass, bool IsAccelerationStructure)> descriptors = [];
        foreach (SpirvVariable variable in variables)
        {
            if (!types.TryGetValue(variable.PointerType, out SpirvType? pointer)
                || pointer.Kind != SpirvTypeKind.Pointer)
            {
                continue;
            }

            if (variable.StorageClass == StorageClassPushConstant)
            {
                if (pointer.StorageClass != StorageClassPushConstant)
                {
                    throw new ArgumentException("SPIR-V push-constant variable has an inconsistent pointer storage class.", nameof(bytecode));
                }
                uint blockType = pointer.ElementType;
                if (!types.TryGetValue(blockType, out SpirvType? block) ||
                    block.Kind != SpirvTypeKind.Struct ||
                    !decorations.TryGetValue(blockType, out Dictionary<uint, uint>? blockDecorations) ||
                    !blockDecorations.ContainsKey(DecorationBlock))
                {
                    throw new ArgumentException("SPIR-V push-constant variable must point to a Block-decorated structure.", nameof(bytecode));
                }
                pushBlockSizes.Add(checked((uint)GetTypeSize(
                    blockType,
                    types,
                    constants,
                    decorations,
                    memberDecorations,
                    [])));
                pushBlockSignatures.Add(GetTypeSignature(
                    blockType,
                    types,
                    constants,
                    decorations,
                    memberDecorations,
                    []));
            }

            if (decorations.TryGetValue(variable.Id, out Dictionary<uint, uint>? variableDecorations)
                && variableDecorations.TryGetValue(DecorationDescriptorSet, out uint set)
                && variableDecorations.TryGetValue(DecorationBinding, out uint binding))
            {
                descriptors.Add((
                    set,
                    binding,
                    variable.StorageClass,
                    IsAccelerationStructureType(pointer.ElementType, types)));
            }
        }

        return new SpirvModuleReflection(stageFlags, pushBlockSizes.ToArray(), pushBlockSignatures.ToArray(), descriptors.ToArray());
    }

    private static bool IsAccelerationStructureType(uint typeId, Dictionary<uint, SpirvType> types)
    {
        while (types.TryGetValue(typeId, out SpirvType? type))
        {
            if (type.Kind == SpirvTypeKind.AccelerationStructure)
            {
                return true;
            }
            if (type.Kind is not (SpirvTypeKind.Array or SpirvTypeKind.RuntimeArray or SpirvTypeKind.Pointer))
            {
                return false;
            }
            typeId = type.ElementType;
        }

        return false;
    }

    private static ulong GetTypeSize(
        uint typeId,
        Dictionary<uint, SpirvType> types,
        Dictionary<uint, uint> constants,
        Dictionary<uint, Dictionary<uint, uint>> decorations,
        Dictionary<(uint Structure, uint Member), Dictionary<uint, uint>> memberDecorations,
        HashSet<uint> activeTypes,
        uint matrixStride = 0,
        bool rowMajor = false)
    {
        if (!activeTypes.Add(typeId) || !types.TryGetValue(typeId, out SpirvType? type))
        {
            throw new ArgumentException("SPIR-V push-constant block has an unsupported or recursive type.");
        }

        try
        {
            return type.Kind switch
            {
                SpirvTypeKind.Scalar when type.Width > 0 && type.Width % 8 == 0 => type.Width / 8,
                SpirvTypeKind.Vector => checked(GetTypeSize(type.ElementType, types, constants, decorations, memberDecorations, activeTypes) * type.Count),
                SpirvTypeKind.Matrix => GetMatrixSize(type, types, matrixStride, rowMajor),
                SpirvTypeKind.Array => GetArraySize(typeId, type, types, constants, decorations, memberDecorations, activeTypes, matrixStride, rowMajor),
                SpirvTypeKind.Struct => GetStructureSize(typeId, type, types, constants, decorations, memberDecorations, activeTypes),
                _ => throw new ArgumentException("SPIR-V push-constant block contains a runtime-sized or unsupported type.")
            };
        }
        finally
        {
            activeTypes.Remove(typeId);
        }
    }

    private static ulong GetMatrixSize(
        SpirvType type,
        Dictionary<uint, SpirvType> types,
        uint matrixStride,
        bool rowMajor)
    {
        if (matrixStride == 0 || !types.TryGetValue(type.ElementType, out SpirvType? columnVector)
            || columnVector.Kind != SpirvTypeKind.Vector)
        {
            throw new ArgumentException("SPIR-V push-constant matrix has no explicit MatrixStride layout.");
        }
        uint vectorCount = rowMajor ? columnVector.Count : type.Count;
        return checked((ulong)matrixStride * vectorCount);
    }

    private static ulong GetArraySize(
        uint typeId,
        SpirvType type,
        Dictionary<uint, SpirvType> types,
        Dictionary<uint, uint> constants,
        Dictionary<uint, Dictionary<uint, uint>> decorations,
        Dictionary<(uint Structure, uint Member), Dictionary<uint, uint>> memberDecorations,
        HashSet<uint> activeTypes,
        uint matrixStride,
        bool rowMajor)
    {
        if (!constants.TryGetValue(type.LengthId, out uint length))
        {
            throw new ArgumentException("SPIR-V push-constant array has a non-constant size.");
        }
        ulong elementSize = GetTypeSize(type.ElementType, types, constants, decorations, memberDecorations, activeTypes, matrixStride, rowMajor);
        uint stride = decorations.TryGetValue(typeId, out Dictionary<uint, uint>? arrayDecorations)
            && arrayDecorations.TryGetValue(DecorationArrayStride, out uint decoratedStride)
            ? decoratedStride
            : checked((uint)elementSize);
        return checked((ulong)stride * length);
    }

    private static ulong GetStructureSize(
        uint typeId,
        SpirvType type,
        Dictionary<uint, SpirvType> types,
        Dictionary<uint, uint> constants,
        Dictionary<uint, Dictionary<uint, uint>> decorations,
        Dictionary<(uint Structure, uint Member), Dictionary<uint, uint>> memberDecorations,
        HashSet<uint> activeTypes)
    {
        ulong size = 0;
        for (uint index = 0; index < type.Members.Length; index++)
        {
            if (!memberDecorations.TryGetValue((typeId, index), out Dictionary<uint, uint>? member)
                || !member.TryGetValue(DecorationOffset, out uint memberOffset))
            {
                throw new ArgumentException("SPIR-V push-constant block member has no explicit Offset decoration.");
            }
            uint matrixStride = member.TryGetValue(DecorationMatrixStride, out uint stride) ? stride : 0;
            bool rowMajor = member.ContainsKey(DecorationRowMajor);
            ulong memberSize = GetTypeSize(
                type.Members[index],
                types,
                constants,
                decorations,
                memberDecorations,
                activeTypes,
                matrixStride,
                rowMajor);
            size = Math.Max(size, checked(memberOffset + memberSize));
        }
        return size;
    }

    private static string GetTypeSignature(
        uint typeId,
        Dictionary<uint, SpirvType> types,
        Dictionary<uint, uint> constants,
        Dictionary<uint, Dictionary<uint, uint>> decorations,
        Dictionary<(uint Structure, uint Member), Dictionary<uint, uint>> memberDecorations,
        HashSet<uint> activeTypes,
        uint matrixStride = 0,
        bool rowMajor = false)
    {
        if (!activeTypes.Add(typeId) || !types.TryGetValue(typeId, out SpirvType? type))
        {
            throw new ArgumentException("SPIR-V push-constant block has an unsupported or recursive type.");
        }

        try
        {
            return type.Kind switch
            {
                SpirvTypeKind.Scalar => $"{type.ScalarKind}{type.Width}",
                SpirvTypeKind.Vector => $"v{type.Count}<{GetTypeSignature(type.ElementType, types, constants, decorations, memberDecorations, activeTypes)}>",
                SpirvTypeKind.Matrix => $"m{type.Count}:{matrixStride}:{(rowMajor ? 1 : 0)}<{GetTypeSignature(type.ElementType, types, constants, decorations, memberDecorations, activeTypes)}>",
                SpirvTypeKind.Array => GetArraySignature(typeId, type, types, constants, decorations, memberDecorations, activeTypes, matrixStride, rowMajor),
                SpirvTypeKind.Struct => GetStructureSignature(typeId, type, types, constants, decorations, memberDecorations, activeTypes),
                _ => throw new ArgumentException("SPIR-V push-constant block contains a runtime-sized or unsupported type.")
            };
        }
        finally
        {
            activeTypes.Remove(typeId);
        }
    }

    private static string GetArraySignature(
        uint typeId,
        SpirvType type,
        Dictionary<uint, SpirvType> types,
        Dictionary<uint, uint> constants,
        Dictionary<uint, Dictionary<uint, uint>> decorations,
        Dictionary<(uint Structure, uint Member), Dictionary<uint, uint>> memberDecorations,
        HashSet<uint> activeTypes,
        uint matrixStride,
        bool rowMajor)
    {
        if (!constants.TryGetValue(type.LengthId, out uint length))
        {
            throw new ArgumentException("SPIR-V push-constant array has a non-constant size.");
        }
        uint arrayStride = decorations.TryGetValue(typeId, out Dictionary<uint, uint>? arrayDecorations)
            && arrayDecorations.TryGetValue(DecorationArrayStride, out uint stride)
            ? stride
            : 0;
        return $"a{length}:{arrayStride}<{GetTypeSignature(type.ElementType, types, constants, decorations, memberDecorations, activeTypes, matrixStride, rowMajor)}>";
    }

    private static string GetStructureSignature(
        uint typeId,
        SpirvType type,
        Dictionary<uint, SpirvType> types,
        Dictionary<uint, uint> constants,
        Dictionary<uint, Dictionary<uint, uint>> decorations,
        Dictionary<(uint Structure, uint Member), Dictionary<uint, uint>> memberDecorations,
        HashSet<uint> activeTypes)
    {
        StringBuilder signature = new("struct{");
        for (uint index = 0; index < type.Members.Length; index++)
        {
            if (!memberDecorations.TryGetValue((typeId, index), out Dictionary<uint, uint>? member)
                || !member.TryGetValue(DecorationOffset, out uint memberOffset))
            {
                throw new ArgumentException("SPIR-V push-constant block member has no explicit Offset decoration.");
            }
            uint matrixStride = member.TryGetValue(DecorationMatrixStride, out uint stride) ? stride : 0;
            bool rowMajor = member.ContainsKey(DecorationRowMajor);
            signature.Append(memberOffset)
                .Append(':')
                .Append(GetTypeSignature(
                    type.Members[index],
                    types,
                    constants,
                    decorations,
                    memberDecorations,
                    activeTypes,
                    matrixStride,
                    rowMajor))
                .Append(';');
        }
        return signature.Append('}').ToString();
    }

    private static void AddDecoration(
        Dictionary<uint, Dictionary<uint, uint>> decorations,
        uint target,
        uint decoration,
        uint value)
    {
        if (!decorations.TryGetValue(target, out Dictionary<uint, uint>? items))
        {
            items = [];
            decorations.Add(target, items);
        }
        items[decoration] = value;
    }

    private static void AddMemberDecoration(
        Dictionary<(uint Structure, uint Member), Dictionary<uint, uint>> decorations,
        (uint Structure, uint Member) target,
        uint decoration,
        uint value)
    {
        if (!decorations.TryGetValue(target, out Dictionary<uint, uint>? items))
        {
            items = [];
            decorations.Add(target, items);
        }
        items[decoration] = value;
    }

    internal readonly record struct SpirvModuleReflection(
        uint StageFlags,
        uint[] PushConstantBlockSizes,
        string[] PushConstantBlockSignatures,
        (uint Set, uint Binding, uint StorageClass, bool IsAccelerationStructure)[] DescriptorBindings);

    private readonly record struct SpirvVariable(uint Id, uint PointerType, uint StorageClass);

    private enum SpirvTypeKind : byte
    {
        Scalar,
        Vector,
        Matrix,
        Array,
        RuntimeArray,
        Struct,
        Pointer,
        AccelerationStructure
    }

    private sealed record SpirvType(
        SpirvTypeKind Kind,
        uint Width = 0,
        string ScalarKind = "",
        uint ElementType = 0,
        uint Count = 0,
        uint LengthId = 0,
        uint StorageClass = 0,
        uint[]? StructureMembers = null)
    {
        internal uint[] Members { get; } = StructureMembers ?? [];
    }
}
