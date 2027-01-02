using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Aibou.Shaders.Generator
{
    /// <summary>
    /// Translates one C# method (or field initializer) into HLSL or WGSL using the <see cref="IOperation"/> tree.
    /// </summary>
    internal sealed partial class FunctionEmitter
    {
        private readonly ShaderEmitter _m;
        private readonly IMethodSymbol? _method;
        private readonly SemanticModel _model;
        private readonly SourceWriter _w = new();
        private readonly List<string> _pre = new();
        private readonly Dictionary<ISymbol, string> _names = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ISymbol, string> _aliases = new(SymbolEqualityComparer.Default);
        private readonly HashSet<string> _localNames = new(StringComparer.Ordinal);
        private readonly HashSet<IParameterSymbol> _pointerParams = new(SymbolEqualityComparer.Default);
        private int _temp;

        public FunctionEmitter(ShaderEmitter module, IMethodSymbol? method, SemanticModel model)
        {
            _m = module;
            _method = method;
            _model = model;
        }

        private bool IsHlsl => _m.IsHlsl;

        private bool IsWgsl => _m.IsWgsl;

        private TranslationContext Ctx => _m.Context;

        private void Unsupported(string message, IOperation op) => _m.Unsupported(message, op.Syntax.GetLocation());

        private void WgslUnsupported(string message, IOperation op) => _m.WgslUnsupported(message, op.Syntax.GetLocation());

        private ShaderType TypeOf(IOperation op) => op.Type is null ? new ShaderType(ShaderTypeKind.Unsupported, Ctx.Compilation.ObjectType) : Ctx.Classify(op.Type);

        private string TypeName(ShaderType type, IOperation op) => _m.TypeName(type, op.Syntax.GetLocation());

        private string Temp() => "_t" + (_temp++).ToString(CultureInfo.InvariantCulture);

        public string TranslateInitializer(IOperation op)
        {
            string text = Translate(op);
            if (_pre.Count > 0)
            {
                Unsupported("Static field initializers must be simple expressions", op);
                _pre.Clear();
            }

            return text;
        }

        // ================================================================ function

        public SourceWriter? EmitFunction(MethodDeclarationSyntax declaration, string name, bool isEntry)
        {
            IMethodSymbol method = _method!;
            if (_model.GetOperation(declaration) is not IMethodBodyOperation body)
            {
                _m.Unsupported("The method '" + method.Name + "' has no body", declaration.GetLocation());
                return null;
            }

            IBlockOperation? block = body.BlockBody ?? body.ExpressionBody;
            if (block is null)
            {
                _m.Unsupported("The method '" + method.Name + "' has no body", declaration.GetLocation());
                return null;
            }

            HashSet<IParameterSymbol> written = FindWrittenParameters(block);
            var parameters = new List<string>();
            var prologue = new List<string>();
            Location? location = declaration.Identifier.GetLocation();
            int stage = -1;
            if (isEntry)
            {
                AttributeData? entry = TranslationContext.GetAttribute(method, "ShaderEntryAttribute");
                stage = entry?.ConstructorArguments.Length > 0 && entry.ConstructorArguments[0].Value is int s ? s : 0;
            }

            foreach (IParameterSymbol parameter in method.Parameters)
            {
                ShaderType type = Ctx.Classify(parameter.Type);
                Location? parameterLocation = parameter.Locations.FirstOrDefault() ?? location;
                string pname = DeclareName(parameter, parameter.Name);
                if (isEntry)
                {
                    parameters.Add(EntryParameter(parameter, type, pname, written.Contains(parameter), prologue, parameterLocation));
                    continue;
                }

                if (parameter.RefKind is RefKind.Out or RefKind.Ref)
                {
                    if (!type.IsValue)
                    {
                        _m.Unsupported("Only value types can be passed by reference in shader code", parameterLocation);
                    }

                    string typeName = _m.TypeName(type, parameterLocation);
                    if (IsHlsl)
                    {
                        parameters.Add((parameter.RefKind == RefKind.Out ? "out " : "inout ") + typeName + " " + pname);
                    }
                    else
                    {
                        _pointerParams.Add(parameter);
                        parameters.Add(pname + " : ptr<function, " + typeName + ">");
                    }

                    continue;
                }

                if (type.IsResource && IsWgsl && type.Kind is ShaderTypeKind.StructuredBuffer or ShaderTypeKind.RwStructuredBuffer or ShaderTypeKind.Bindless)
                {
                    _m.WgslUnsupported("Storage buffers cannot be passed as function parameters in WGSL", parameterLocation);
                }

                if (!type.IsValue && !type.IsResource)
                {
                    _m.Unsupported("The parameter '" + parameter.Name + "' has a type that cannot be used in shader code", parameterLocation);
                }

                string pType = _m.TypeName(type, parameterLocation);
                if (IsHlsl)
                {
                    parameters.Add(pType + " " + pname);
                }
                else if (written.Contains(parameter))
                {
                    parameters.Add(pname + "_in : " + pType);
                    prologue.Add("var " + pname + " : " + pType + " = " + pname + "_in;");
                }
                else
                {
                    parameters.Add(pname + " : " + pType);
                }
            }

            ShaderType returnType = Ctx.Classify(method.ReturnType);
            if (!returnType.IsValue && returnType.Kind != ShaderTypeKind.Void)
            {
                _m.Unsupported("The method '" + method.Name + "' returns a type that cannot be used in shader code", location);
            }

            string returnName = _m.TypeName(returnType, location);
            var header = new List<string>();
            string signature;
            if (IsHlsl)
            {
                string suffix = string.Empty;
                if (isEntry)
                {
                    header.AddRange(HlslEntryAttributes(method, stage, location));
                    suffix = HlslReturnSemantic(method, returnType, stage);
                }

                signature = returnName + " " + name + "(" + string.Join(", ", parameters) + ")" + suffix;
            }
            else
            {
                string returns = string.Empty;
                if (returnType.Kind != ShaderTypeKind.Void)
                {
                    returns = " -> " + (isEntry ? WgslReturnAttribute(method, returnType, stage) : string.Empty) + returnName;
                }

                if (isEntry)
                {
                    header.AddRange(WgslEntryAttributes(method, stage, location));
                }

                signature = "fn " + name + "(" + string.Join(", ", parameters) + ")" + returns;
            }

            foreach (string line in header)
            {
                _w.Line(line);
            }

            _w.Line(signature);
            _w.Line("{");
            _w.Indent++;
            foreach (string line in prologue)
            {
                _w.Line(line);
            }

            EmitStatements(block.Operations);
            _w.Indent--;
            _w.Line("}");
            _w.Line(string.Empty);
            return _w;
        }

        private string EntryParameter(IParameterSymbol parameter, ShaderType type, string pname, bool written, List<string> prologue, Location? location)
        {
            if (MeshParameter(parameter, type, pname, location) is { } meshParameter)
            {
                return meshParameter;
            }

            string? builtin = null;
            string? semantic = null;
            int components = 1;
            if (TranslationContext.HasAttribute(parameter, "SvVertexIdAttribute"))
            {
                builtin = "vertex_index";
                semantic = "SV_VertexID";
            }
            else if (TranslationContext.HasAttribute(parameter, "SvInstanceIdAttribute"))
            {
                builtin = "instance_index";
                semantic = "SV_InstanceID";
            }
            else if (TranslationContext.HasAttribute(parameter, "SvDispatchThreadIdAttribute"))
            {
                builtin = "global_invocation_id";
                semantic = "SV_DispatchThreadID";
                components = 3;
            }
            else if (TranslationContext.HasAttribute(parameter, "SvGroupIdAttribute"))
            {
                builtin = "workgroup_id";
                semantic = "SV_GroupID";
                components = 3;
            }
            else if (TranslationContext.HasAttribute(parameter, "SvGroupThreadIdAttribute"))
            {
                builtin = "local_invocation_id";
                semantic = "SV_GroupThreadID";
                components = 3;
            }
            else if (TranslationContext.HasAttribute(parameter, "SvIsFrontFaceAttribute"))
            {
                builtin = "front_facing";
                semantic = "SV_IsFrontFace";
            }

            string typeName = _m.TypeName(type, location);
            if (builtin is null)
            {
                if (type.Kind != ShaderTypeKind.Struct || parameter.RefKind != RefKind.None)
                {
                    _m.Unsupported("Entry point parameters must be IO structs or carry a system-value attribute such as [SvVertexId]", location);
                }

                if (IsHlsl)
                {
                    return typeName + " " + pname;
                }

                if (written)
                {
                    prologue.Add("var " + pname + " : " + typeName + " = " + pname + "_in;");
                    return pname + "_in : " + typeName;
                }

                return pname + " : " + typeName;
            }

            if (IsHlsl)
            {
                return typeName + " " + pname + " : " + semantic;
            }

            if (components == 3 && !(type.Kind == ShaderTypeKind.Vector && type.Size == 3))
            {
                string swizzle = type.Kind == ShaderTypeKind.Vector ? (type.Size == 2 ? ".xy" : ".xyz") : ".x";
                string conversion = type.Scalar == ShaderTypeKind.UInt ? pname + "_b" + swizzle : typeName + "(" + pname + "_b" + swizzle + ")";
                prologue.Add("var " + pname + " : " + typeName + " = " + conversion + ";");
                return "@builtin(" + builtin + ") " + pname + "_b : vec3<u32>";
            }

            if (written)
            {
                prologue.Add("var " + pname + " : " + typeName + " = " + pname + "_in;");
                return "@builtin(" + builtin + ") " + pname + "_in : " + typeName;
            }

            return "@builtin(" + builtin + ") " + pname + " : " + typeName;
        }

        /// <summary>
        /// Translates the payload and output-array parameters of mesh shader entry points, which only exist in HLSL.
        /// </summary>
        private string? MeshParameter(IParameterSymbol parameter, ShaderType type, string pname, Location? location)
        {
            string? qualifier = null;
            int count = 0;
            if (TranslationContext.HasAttribute(parameter, "MeshPayloadAttribute"))
            {
                qualifier = "in payload";
            }
            else if (TranslationContext.GetAttribute(parameter, "MeshVerticesAttribute") is { } vertices)
            {
                qualifier = "out vertices";
                count = vertices.ConstructorArguments.Length > 0 && vertices.ConstructorArguments[0].Value is int n ? n : 0;
            }
            else if (TranslationContext.GetAttribute(parameter, "MeshIndicesAttribute") is { } indices)
            {
                qualifier = "out indices";
                count = indices.ConstructorArguments.Length > 0 && indices.ConstructorArguments[0].Value is int n ? n : 0;
            }

            if (qualifier is null)
            {
                return null;
            }

            if (IsWgsl)
            {
                _m.WgslUnsupported("Mesh shader payloads and outputs are not supported in WGSL", location);
                return pname;
            }

            if (qualifier == "in payload")
            {
                if (type.Kind != ShaderTypeKind.Struct)
                {
                    _m.Unsupported("A [MeshPayload] parameter must have a struct type", location);
                }

                return qualifier + " " + _m.TypeName(type, location) + " " + pname;
            }

            if (type.Kind != ShaderTypeKind.Span || count <= 0)
            {
                _m.Unsupported("Mesh output parameters must be Span<T> with a positive maximum count", location);
                return pname;
            }

            return qualifier + " " + _m.TypeName(type.Element!, location) + " " + pname + "[" + count.ToString(CultureInfo.InvariantCulture) + "]";
        }

        private static (int X, int Y, int Z) NumThreads(IMethodSymbol method)
        {
            AttributeData? attribute = TranslationContext.GetAttribute(method, "NumThreadsAttribute");
            if (attribute is null)
            {
                return (0, 0, 0);
            }

            int Arg(int index, int fallback) => attribute.ConstructorArguments.Length > index && attribute.ConstructorArguments[index].Value is int v ? v : fallback;
            return (Arg(0, 1), Arg(1, 1), Arg(2, 1));
        }

        private IEnumerable<string> HlslEntryAttributes(IMethodSymbol method, int stage, Location? location)
        {
            if (stage is 2 or 3 or 4)
            {
                (int x, int y, int z) = NumThreads(method);
                if (x == 0)
                {
                    _m.Unsupported("Compute, mesh and amplification entry points require [NumThreads]", location);
                    x = y = z = 1;
                }

                yield return "[numthreads(" + x + ", " + y + ", " + z + ")]";
                if (stage == 3)
                {
                    yield return "[outputtopology(\"triangle\")]";
                }
            }
        }

        private IEnumerable<string> WgslEntryAttributes(IMethodSymbol method, int stage, Location? location)
        {
            switch (stage)
            {
                case 0:
                    yield return "@vertex";
                    break;
                case 1:
                    yield return "@fragment";
                    break;
                case 2:
                    (int x, int y, int z) = NumThreads(method);
                    if (x == 0)
                    {
                        _m.Unsupported("Compute entry points require [NumThreads]", location);
                        x = y = z = 1;
                    }

                    yield return "@compute @workgroup_size(" + x + ", " + y + ", " + z + ")";
                    break;
                default:
                    _m.WgslUnsupported("Mesh and amplification shaders are not supported in WGSL", location);
                    break;
            }
        }

        private static int ReturnTargetIndex(IMethodSymbol method)
        {
            AttributeData? attribute = TranslationContext.GetReturnAttribute(method, "SvTargetAttribute");
            return attribute?.ConstructorArguments.Length > 0 && attribute.ConstructorArguments[0].Value is int i ? i : 0;
        }

        private static string HlslReturnSemantic(IMethodSymbol method, ShaderType returnType, int stage)
        {
            if (returnType.Kind is ShaderTypeKind.Void or ShaderTypeKind.Struct)
            {
                return string.Empty;
            }

            return stage == 0 ? " : SV_POSITION" : " : SV_TARGET" + ReturnTargetIndex(method).ToString(CultureInfo.InvariantCulture);
        }

        private static string WgslReturnAttribute(IMethodSymbol method, ShaderType returnType, int stage)
        {
            if (returnType.Kind == ShaderTypeKind.Struct)
            {
                return string.Empty;
            }

            return stage == 0 ? "@builtin(position) " : "@location(" + ReturnTargetIndex(method).ToString(CultureInfo.InvariantCulture) + ") ";
        }

        private HashSet<IParameterSymbol> FindWrittenParameters(IOperation root)
        {
            var result = new HashSet<IParameterSymbol>(SymbolEqualityComparer.Default);
            foreach (IOperation op in root.Descendants())
            {
                IOperation? target = op switch
                {
                    ISimpleAssignmentOperation a => a.Target,
                    ICompoundAssignmentOperation c => c.Target,
                    IIncrementOrDecrementOperation i => i.Target,
                    IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } arg => arg.Value,
                    _ => null,
                };
                if (target is not null && RootParameter(target) is { } parameter)
                {
                    result.Add(parameter);
                }
            }

            return result;
        }

        private static IParameterSymbol? RootParameter(IOperation op)
        {
            while (true)
            {
                switch (op)
                {
                    case IParameterReferenceOperation p:
                        return p.Parameter;
                    case IFieldReferenceOperation { Instance: { } instance }:
                        op = instance;
                        break;
                    case IPropertyReferenceOperation { Instance: { } instance }:
                        op = instance;
                        break;
                    default:
                        return null;
                }
            }
        }

        private string DeclareName(ISymbol symbol, string baseName)
        {
            string name = ReservedNames.Mangle(baseName, _m.Language);
            string candidate = name;
            int suffix = 1;
            while (_localNames.Contains(candidate) || _m.UniqueModuleNameTaken(candidate))
            {
                candidate = name + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }

            _localNames.Add(candidate);
            _names[symbol] = candidate;
            return candidate;
        }

        // ================================================================ statements

        private void FlushPre()
        {
            foreach (string line in _pre)
            {
                _w.Line(line);
            }

            _pre.Clear();
        }

        /// <summary>Emits statements, skipping unreachable code. Returns whether the sequence definitely terminates.</summary>
        private bool EmitStatements(IEnumerable<IOperation> statements)
        {
            foreach (IOperation statement in statements)
            {
                if (EmitStatement(statement))
                {
                    return true;
                }
            }

            return false;
        }

        private bool EmitBody(IOperation statement) => statement is IBlockOperation block ? EmitStatements(block.Operations) : EmitStatement(statement);

        private bool EmitInline(IOperation statement)
        {
            if (statement is IBlockOperation block)
            {
                if (block.Locals.Length == 0)
                {
                    return EmitStatements(block.Operations);
                }

                _w.Line("{");
                _w.Indent++;
                bool terminates = EmitStatements(block.Operations);
                _w.Indent--;
                _w.Line("}");
                return terminates;
            }

            return EmitStatement(statement);
        }

        private bool EmitStatement(IOperation op)
        {
            switch (op)
            {
                case IBlockOperation block:
                    _w.Line("{");
                    _w.Indent++;
                    bool terminates = EmitStatements(block.Operations);
                    _w.Indent--;
                    _w.Line("}");
                    return terminates;
                case IVariableDeclarationGroupOperation group:
                    foreach (IVariableDeclarationOperation declaration in group.Declarations)
                    {
                        foreach (IVariableDeclaratorOperation declarator in declaration.Declarators)
                        {
                            EmitLocal(declarator);
                        }
                    }

                    return false;
                case IExpressionStatementOperation expression:
                    EmitExpressionStatement(expression.Operation);
                    return false;
                case IReturnOperation ret when ret.Kind == OperationKind.Return:
                    if (ret.ReturnedValue is null)
                    {
                        _w.Line("return;");
                    }
                    else
                    {
                        string value = Translate(ret.ReturnedValue);
                        FlushPre();
                        _w.Line("return " + value + ";");
                    }

                    return true;
                case IConditionalOperation conditional:
                    return EmitIf(conditional);
                case IWhileLoopOperation loop:
                    EmitWhile(loop);
                    return false;
                case IForLoopOperation loop:
                    EmitFor(loop);
                    return false;
                case ISwitchOperation switchOperation:
                    EmitSwitch(switchOperation);
                    return false;
                case IBranchOperation branch when branch.BranchKind == BranchKind.Break:
                    _w.Line("break;");
                    return true;
                case IBranchOperation branch when branch.BranchKind == BranchKind.Continue:
                    _w.Line("continue;");
                    return true;
                case IEmptyOperation:
                    return false;
                case IForEachLoopOperation:
                    Unsupported("foreach loops are not supported in shader code; use a for loop", op);
                    return false;
                case ITryOperation:
                case IThrowOperation:
                    Unsupported("Exceptions are not supported in shader code", op);
                    return false;
                case ILocalFunctionOperation:
                    Unsupported("Local functions are not supported in shader code; use a static method", op);
                    return false;
                default:
                    Unsupported("The statement '" + Short(op) + "' is not supported in shader code", op);
                    return false;
            }
        }

        private static string Short(IOperation op)
        {
            string text = op.Syntax.ToString();
            int newline = text.IndexOfAny(new[] { '\r', '\n' });
            return newline >= 0 ? text.Substring(0, newline) : text;
        }

        private void EmitLocal(IVariableDeclaratorOperation declarator)
        {
            ILocalSymbol local = declarator.Symbol;
            ShaderType type = Ctx.Classify(local.Type);
            if (local.IsRef)
            {
                Unsupported("ref locals are not supported in shader code", declarator);
                return;
            }

            IOperation? initializer = declarator.GetVariableInitializer()?.Value;
            if (local.Type is IArrayTypeSymbol array)
            {
                if (array.Rank != 1 || initializer is not IArrayCreationOperation arrayCreation ||
                    arrayCreation.DimensionSizes.Length != 1 ||
                    arrayCreation.DimensionSizes[0].ConstantValue is not { HasValue: true, Value: int length } ||
                    length is < 1 or > 4096 || !Ctx.Classify(array.ElementType).IsValue)
                {
                    Unsupported("Local arrays require one constant dimension (1–4096) and a shader value element type", declarator);
                    return;
                }
                var values = new List<string>();
                if (arrayCreation.Initializer is { } elements)
                {
                    foreach (var element in elements.ElementValues)
                    {
                        values.Add(Translate(element));
                    }
                }
                WriteLocalArray(declarator, Ctx.Classify(array.ElementType), length, values);
                return;
            }
            if (declarator.Syntax is VariableDeclaratorSyntax { Initializer.Value: var initSyntax }
                && (initSyntax is StackAllocArrayCreationExpressionSyntax || initSyntax is ImplicitStackAllocArrayCreationExpressionSyntax))
            {
                EmitLocalArray(declarator, type, initSyntax);
                return;
            }

            if (type.Kind == ShaderTypeKind.Span)
            {
                Unsupported("Span locals must be initialized with stackalloc", declarator);
                return;
            }

            if (type.IsResource)
            {
                if (initializer is null)
                {
                    Unsupported("Resource locals must be initialized", declarator);
                    return;
                }

                string resource = Translate(initializer);
                if (IsWgsl)
                {
                    FlushPre();
                    _aliases[local] = resource;
                    return;
                }

                string resourceName = DeclareName(local, local.Name);
                FlushPre();
                _w.Line(TypeName(type, declarator) + " " + resourceName + " = " + resource + ";");
                return;
            }

            if (!type.IsValue)
            {
                TypeName(type, declarator);
                return;
            }

            string typeName = TypeName(type, declarator);
            if (local.IsConst && local.HasConstantValue)
            {
                string constName = DeclareName(local, local.Name);
                string value = FormatConstant(_m, local.ConstantValue, type, declarator.Syntax.GetLocation());
                _w.Line(IsHlsl ? "const " + typeName + " " + constName + " = " + value + ";" : "const " + constName + " : " + typeName + " = " + value + ";");
                return;
            }

            if (initializer is IObjectCreationOperation { Initializer: { } objectInitializer } creation && type.Kind == ShaderTypeKind.Struct
                && creation.Arguments.Length == 0)
            {
                string structName = DeclareName(local, local.Name);
                _w.Line(IsHlsl ? typeName + " " + structName + " = " + Zero(type, declarator) + ";" : "var " + structName + " : " + typeName + " = " + Zero(type, declarator) + ";");
                EmitMemberInitializers(structName, objectInitializer);
                return;
            }

            string? init = initializer is null ? null : Translate(initializer);
            string name = DeclareName(local, local.Name);
            FlushPre();
            if (IsHlsl)
            {
                _w.Line(typeName + " " + name + (init is null ? string.Empty : " = " + init) + ";");
            }
            else
            {
                _w.Line("var " + name + " : " + typeName + (init is null ? string.Empty : " = " + init) + ";");
            }
        }

        private void EmitMemberInitializers(string target, IObjectOrCollectionInitializerOperation initializer)
        {
            foreach (IOperation member in initializer.Initializers)
            {
                if (member is ISimpleAssignmentOperation { Target: IFieldReferenceOperation field } assignment)
                {
                    string value = Translate(assignment.Value);
                    FlushPre();
                    _w.Line(target + "." + _m.FieldName(field.Field) + " = " + value + ";");
                }
                else
                {
                    Unsupported("Only field assignments are supported in shader object initializers", member);
                }
            }
        }

        private void EmitLocalArray(IVariableDeclaratorOperation declarator, ShaderType type, ExpressionSyntax initSyntax)
        {
            if (type.Kind != ShaderTypeKind.Span || type.Element is null || !type.Element.IsValue)
            {
                Unsupported("stackalloc must be assigned to a Span<T> of a shader value type", declarator);
                return;
            }

            InitializerExpressionSyntax? elements = null;
            int length = -1;
            if (initSyntax is StackAllocArrayCreationExpressionSyntax explicitStackalloc)
            {
                elements = explicitStackalloc.Initializer;
                if (explicitStackalloc.Type is ArrayTypeSyntax arrayType && arrayType.RankSpecifiers.Count == 1 && arrayType.RankSpecifiers[0].Sizes.Count == 1)
                {
                    ExpressionSyntax size = arrayType.RankSpecifiers[0].Sizes[0];
                    Optional<object?> constant = _model.GetConstantValue(size);
                    if (constant.HasValue && constant.Value is int n)
                    {
                        length = n;
                    }
                    else if (size is not OmittedArraySizeExpressionSyntax)
                    {
                        Unsupported("stackalloc sizes must be compile-time constants", declarator);
                        return;
                    }
                }
            }
            else if (initSyntax is ImplicitStackAllocArrayCreationExpressionSyntax implicitStackalloc)
            {
                elements = implicitStackalloc.Initializer;
            }

            if (length < 0)
            {
                length = elements?.Expressions.Count ?? 0;
            }

            if (length <= 0)
            {
                Unsupported("Local arrays must have a positive constant length", declarator);
                return;
            }

            ShaderType element = type.Element;
            var values = new List<string>();
            if (elements is not null)
            {
                foreach (ExpressionSyntax expression in elements.Expressions)
                {
                    IOperation? op = _model.GetOperation(expression);
                    if (op is null)
                    {
                        continue;
                    }

                    string value = Translate(op);
                    ShaderType valueType = TypeOf(op);
                    if (!op.ConstantValue.HasValue && valueType.Kind != element.Kind)
                    {
                        value = ConvertText(value, valueType, element, op);
                    }
                    else if (op.ConstantValue.HasValue)
                    {
                        value = FormatConstant(_m, op.ConstantValue.Value, element, expression.GetLocation());
                    }

                    values.Add(value);
                }
            }

            WriteLocalArray(declarator, element, length, values);
        }

        private void WriteLocalArray(IVariableDeclaratorOperation declarator, ShaderType element, int length, List<string> values)
        {
            string elementName = TypeName(element, declarator);
            string name = DeclareName(declarator.Symbol, declarator.Symbol.Name);
            FlushPre();
            string count = length.ToString(CultureInfo.InvariantCulture);
            if (IsHlsl)
            {
                if (values.Count == 0)
                {
                    string zero = Zero(element, declarator);
                    values.AddRange(Enumerable.Repeat(zero, length));
                }

                _w.Line(elementName + " " + name + "[" + count + "] = { " + string.Join(", ", values) + " };");
            }
            else if (values.Count == 0)
            {
                _w.Line("var " + name + " : array<" + elementName + "," + count + ">;");
            }
            else
            {
                _w.Line("var " + name + " : array<" + elementName + "," + count + "> = array<" + elementName + "," + count + ">(" + string.Join(", ", values) + ");");
            }
        }

        private bool EmitIf(IConditionalOperation conditional)
        {
            if (TryFoldCondition(conditional.Condition, out bool value))
            {
                IOperation? taken = value ? conditional.WhenTrue : conditional.WhenFalse;
                return taken is not null && EmitInline(taken);
            }

            if (IsDefinedCondition(conditional.Condition, out string symbol, out bool negated))
            {
                _w.Raw((negated ? "#ifndef " : "#ifdef ") + symbol);
                EmitInline(conditional.WhenTrue);
                if (conditional.WhenFalse is not null)
                {
                    _w.Raw("#else");
                    EmitInline(conditional.WhenFalse);
                }

                _w.Raw("#endif");
                return false;
            }

            string condition = Translate(conditional.Condition);
            FlushPre();
            _w.Line("if (" + condition + ")");
            _w.Line("{");
            _w.Indent++;
            bool whenTrue = EmitBody(conditional.WhenTrue);
            _w.Indent--;
            _w.Line("}");
            if (conditional.WhenFalse is null)
            {
                return false;
            }

            _w.Line("else");
            _w.Line("{");
            _w.Indent++;
            bool whenFalse = EmitBody(conditional.WhenFalse);
            _w.Indent--;
            _w.Line("}");
            return whenTrue && whenFalse;
        }

        private string LoopCondition(IOperation? condition)
        {
            if (condition is null)
            {
                return "true";
            }

            string text = Translate(condition);
            if (_pre.Count > 0)
            {
                Unsupported("Loop conditions cannot contain out variables or object initializers", condition);
                _pre.Clear();
            }

            return text;
        }

        private void EmitWhile(IWhileLoopOperation loop)
        {
            string condition = LoopCondition(loop.Condition);
            if (loop.ConditionIsUntil)
            {
                condition = "!" + Paren(condition);
            }

            if (loop.ConditionIsTop)
            {
                _w.Line("while (" + condition + ")");
                _w.Line("{");
                _w.Indent++;
                EmitBody(loop.Body);
                _w.Indent--;
                _w.Line("}");
                return;
            }

            if (IsHlsl)
            {
                _w.Line("do");
                _w.Line("{");
                _w.Indent++;
                EmitBody(loop.Body);
                _w.Indent--;
                _w.Line("}");
                _w.Line("while (" + condition + ");");
                return;
            }

            _w.Line("loop");
            _w.Line("{");
            _w.Indent++;
            EmitBody(loop.Body);
            _w.Line("continuing");
            _w.Line("{");
            _w.Indent++;
            _w.Line("break if !" + Paren(condition) + ";");
            _w.Indent--;
            _w.Line("}");
            _w.Indent--;
            _w.Line("}");
        }

        private void EmitFor(IForLoopOperation loop)
        {
            string? init = loop.Before.Length == 0 ? string.Empty : loop.Before.Length == 1 ? SimpleStatementText(loop.Before[0]) : null;
            string? increment = loop.AtLoopBottom.Length == 0 ? string.Empty : loop.AtLoopBottom.Length == 1 ? SimpleStatementText(loop.AtLoopBottom[0]) : null;
            if (init is not null && increment is not null)
            {
                string condition = loop.Condition is null ? string.Empty : LoopCondition(loop.Condition);
                _w.Line("for (" + init + "; " + condition + "; " + increment + ")");
                _w.Line("{");
                _w.Indent++;
                EmitBody(loop.Body);
                _w.Indent--;
                _w.Line("}");
                return;
            }

            _w.Line("{");
            _w.Indent++;
            EmitStatements(loop.Before);
            string loweredCondition = LoopCondition(loop.Condition);
            if (IsHlsl)
            {
                var increments = new List<string>();
                foreach (IOperation statement in loop.AtLoopBottom)
                {
                    string? text = SimpleStatementText(statement);
                    if (text is null)
                    {
                        Unsupported("This for-loop incrementor is too complex for shader code", statement);
                    }
                    else
                    {
                        increments.Add(text);
                    }
                }

                _w.Line("for (; " + loweredCondition + "; " + string.Join(", ", increments) + ")");
                _w.Line("{");
                _w.Indent++;
                EmitBody(loop.Body);
                _w.Indent--;
                _w.Line("}");
            }
            else
            {
                _w.Line("loop");
                _w.Line("{");
                _w.Indent++;
                if (loop.Condition is not null)
                {
                    _w.Line("if !" + Paren(loweredCondition));
                    _w.Line("{");
                    _w.Indent++;
                    _w.Line("break;");
                    _w.Indent--;
                    _w.Line("}");
                }

                EmitBody(loop.Body);
                _w.Line("continuing");
                _w.Line("{");
                _w.Indent++;
                EmitStatements(loop.AtLoopBottom);
                _w.Indent--;
                _w.Line("}");
                _w.Indent--;
                _w.Line("}");
            }

            _w.Indent--;
            _w.Line("}");
        }

        /// <summary>Returns the single-line text of a simple for-loop header statement, or null when it needs lowering.</summary>
        private string? SimpleStatementText(IOperation statement)
        {
            var saved = new SourceWriter();
            if (statement is IVariableDeclarationGroupOperation group)
            {
                IVariableDeclaratorOperation[] declarators = group.Declarations.SelectMany(d => d.Declarators).ToArray();
                if (declarators.Length != 1)
                {
                    return null;
                }

                IVariableDeclaratorOperation declarator = declarators[0];
                ShaderType type = Ctx.Classify(declarator.Symbol.Type);
                if (!type.IsValue)
                {
                    return null;
                }

                IOperation? initializer = declarator.GetVariableInitializer()?.Value;
                string? init = initializer is null ? null : Translate(initializer);
                if (_pre.Count > 0)
                {
                    Unsupported("for-loop initializers cannot contain out variables or object initializers", statement);
                    _pre.Clear();
                }

                string name = DeclareName(declarator.Symbol, declarator.Symbol.Name);
                string typeName = TypeName(type, declarator);
                string suffix = init is null ? string.Empty : " = " + init;
                return IsHlsl ? typeName + " " + name + suffix : "var " + name + " : " + typeName + suffix;
            }

            IOperation expression = statement is IExpressionStatementOperation e ? e.Operation : statement;
            string? text = ExpressionStatementText(expression);
            if (_pre.Count > 0)
            {
                Unsupported("for-loop headers cannot contain out variables or object initializers", statement);
                _pre.Clear();
            }

            return text;
        }

        private void EmitSwitch(ISwitchOperation switchOperation)
        {
            string value = Translate(switchOperation.Value);
            FlushPre();
            ShaderType valueType = TypeOf(switchOperation.Value);
            if (valueType.Kind is not (ShaderTypeKind.Int or ShaderTypeKind.UInt))
            {
                Unsupported("switch statements require an int or uint value", switchOperation.Value);
            }

            _w.Line("switch (" + value + ")");
            _w.Line("{");
            _w.Indent++;
            bool hasDefault = false;
            foreach (ISwitchCaseOperation section in switchOperation.Cases)
            {
                var labels = new List<string>();
                foreach (ICaseClauseOperation clause in section.Clauses)
                {
                    switch (clause)
                    {
                        case ISingleValueCaseClauseOperation single when single.Value.ConstantValue.HasValue:
                            labels.Add(FormatConstant(_m, single.Value.ConstantValue.Value, valueType, single.Syntax.GetLocation()));
                            break;
                        case IDefaultCaseClauseOperation:
                            labels.Add("default");
                            hasDefault = true;
                            break;
                        default:
                            Unsupported("Only constant case labels are supported in shader code", clause);
                            break;
                    }
                }

                ImmutableArray<IOperation> body = section.Body;
                if (IsHlsl)
                {
                    foreach (string label in labels)
                    {
                        _w.Line(label == "default" ? "default:" : "case " + label + ":");
                    }

                    _w.Line("{");
                    _w.Indent++;
                    EmitStatements(body);
                    _w.Indent--;
                    _w.Line("}");
                }
                else
                {
                    IEnumerable<string> ordered = labels.Where(l => l != "default").Concat(labels.Where(l => l == "default"));
                    string selector = labels.Count == 1 && labels[0] == "default" ? "default" : "case " + string.Join(", ", ordered);
                    _w.Line(selector + ":");
                    _w.Line("{");
                    _w.Indent++;
                    if (body.Length > 0 && body[body.Length - 1] is IBranchOperation { BranchKind: BranchKind.Break })
                    {
                        body = body.RemoveAt(body.Length - 1);
                    }

                    EmitStatements(body);
                    _w.Indent--;
                    _w.Line("}");
                }
            }

            if (IsWgsl && !hasDefault)
            {
                _w.Line("default:");
                _w.Line("{");
                _w.Line("}");
            }

            _w.Indent--;
            _w.Line("}");
        }

        // ================================================================ expression statements

        private void EmitExpressionStatement(IOperation op)
        {
            string? text = ExpressionStatementText(op);
            FlushPre();
            if (text is not null)
            {
                _w.Line(text + ";");
            }
        }

        /// <summary>Translates an expression used as a statement. Returns the text without a trailing semicolon, or null when the lowering was written directly.</summary>
        private string? ExpressionStatementText(IOperation op)
        {
            switch (op)
            {
                case ISimpleAssignmentOperation assignment:
                    return AssignmentText(assignment);
                case ICompoundAssignmentOperation compound:
                    return CompoundText(compound);
                case IIncrementOrDecrementOperation increment:
                    return IncrementText(increment);
                case IInvocationOperation invocation when IsType(invocation.TargetMethod.ContainingType, Ctx.GpuInterlocked):
                    return InterlockedText(invocation);
                case IInvocationOperation invocation when IsType(invocation.TargetMethod.ContainingType, Ctx.ShaderMath) && invocation.TargetMethod.Name == "Discard":
                    return "discard";
                case IInvocationOperation invocation:
                    string call = Translate(invocation);
                    if (IsWgsl && !invocation.TargetMethod.ReturnsVoid)
                    {
                        return "_ = " + call;
                    }

                    return call;
                default:
                    Unsupported("The expression statement '" + Short(op) + "' is not supported in shader code", op);
                    return null;
            }
        }

        private static bool IsType(ITypeSymbol? type, ITypeSymbol? expected) =>
            type is not null && expected is not null && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, expected);

        private static string Components(string swizzle)
        {
            var sb = new StringBuilder(swizzle.Length);
            foreach (char c in swizzle)
            {
                sb.Append(c switch { 'r' => 'x', 'g' => 'y', 'b' => 'z', 'a' => 'w', _ => c });
            }

            return sb.ToString();
        }

        private bool IsMultiSwizzle(IOperation target, out IPropertyReferenceOperation swizzle)
        {
            if (target is IPropertyReferenceOperation { Property.IsIndexer: false, Instance: not null } property
                && TypeOf(property.Instance).Kind == ShaderTypeKind.Vector && property.Property.Name.Length > 1)
            {
                swizzle = property;
                return true;
            }

            swizzle = null!;
            return false;
        }

        private bool IsAtomicElement(IOperation target, out IFieldSymbol? field)
        {
            field = null;
            if (target is IPropertyReferenceOperation { Property.IsIndexer: true, Instance: IFieldReferenceOperation buffer }
                && TypeOf(buffer).Kind == ShaderTypeKind.RwStructuredBuffer)
            {
                field = buffer.Field.OriginalDefinition;
                return IsWgsl && _m.AtomicFields.Contains(field);
            }

            return false;
        }

        private string Lvalue(IOperation target)
        {
            if (target is IPropertyReferenceOperation { Property.IsIndexer: true } indexer)
            {
                return IndexerText(indexer, forWrite: true);
            }

            return Translate(target);
        }

        private string? AssignmentText(ISimpleAssignmentOperation assignment)
        {
            if (assignment.IsRef)
            {
                Unsupported("ref assignments are not supported in shader code", assignment);
                return null;
            }

            IOperation target = assignment.Target;
            if (target is IPropertyReferenceOperation { Property.IsIndexer: true, Instance: { } matrixInstance } && TypeOf(matrixInstance).Kind == ShaderTypeKind.Matrix && IsWgsl)
            {
                WgslUnsupported("Assigning a matrix row is not supported in WGSL; construct a new matrix instead", assignment);
            }

            string value = Translate(assignment.Value);
            if (IsAtomicElement(target, out _))
            {
                return "atomicStore(&" + IndexerText((IPropertyReferenceOperation)target, forWrite: true) + ", " + value + ")";
            }

            if (IsWgsl && IsMultiSwizzle(target, out IPropertyReferenceOperation swizzle))
            {
                WriteSwizzle(swizzle, value);
                return null;
            }

            return Lvalue(target) + " = " + value;
        }

        private void WriteSwizzle(IPropertyReferenceOperation swizzle, string value)
        {
            string baseText = Paren(Translate(swizzle.Instance!));
            string components = Components(swizzle.Property.Name);
            string temp = Temp();
            FlushPre();
            _w.Line("{");
            _w.Indent++;
            _w.Line("let " + temp + " = " + value + ";");
            for (int i = 0; i < components.Length; i++)
            {
                _w.Line(baseText + "." + components[i] + " = " + temp + "." + "xyzw"[i] + ";");
            }

            _w.Indent--;
            _w.Line("}");
        }

        private static string? BinaryOperatorText(BinaryOperatorKind kind) => kind switch
        {
            BinaryOperatorKind.Add => "+",
            BinaryOperatorKind.Subtract => "-",
            BinaryOperatorKind.Multiply => "*",
            BinaryOperatorKind.Divide => "/",
            BinaryOperatorKind.Remainder => "%",
            BinaryOperatorKind.LeftShift => "<<",
            BinaryOperatorKind.RightShift => ">>",
            BinaryOperatorKind.And => "&",
            BinaryOperatorKind.Or => "|",
            BinaryOperatorKind.ExclusiveOr => "^",
            BinaryOperatorKind.ConditionalAnd => "&&",
            BinaryOperatorKind.ConditionalOr => "||",
            BinaryOperatorKind.Equals => "==",
            BinaryOperatorKind.NotEquals => "!=",
            BinaryOperatorKind.LessThan => "<",
            BinaryOperatorKind.LessThanOrEqual => "<=",
            BinaryOperatorKind.GreaterThan => ">",
            BinaryOperatorKind.GreaterThanOrEqual => ">=",
            _ => null,
        };

        private string? CompoundText(ICompoundAssignmentOperation compound)
        {
            string? op = BinaryOperatorText(compound.OperatorKind);
            ShaderType targetType = TypeOf(compound.Target);
            ShaderType valueType = TypeOf(compound.Value);
            if (op is null || op is "&&" or "||" or "==" or "!=" or "<" or "<=" or ">" or ">=")
            {
                Unsupported("The compound assignment '" + Short(compound) + "' is not supported in shader code", compound);
                return null;
            }

            if (op == "*" && targetType.Kind == ShaderTypeKind.Matrix && !valueType.IsScalar)
            {
                _m.Report("AIBOU030", "The * operator on matrices is component-wise in HLSL but a matrix product in WGSL; use ShaderMath.Mul(a, b) for matrix products", compound.Syntax.GetLocation());
            }

            if (IsAtomicElement(compound.Target, out _))
            {
                WgslUnsupported("Compound assignment to an atomic buffer element is not supported; use GpuInterlocked", compound);
                return null;
            }

            string value = Translate(compound.Value);
            if (op is "<<" or ">>")
            {
                value = ShiftAmount(value, compound.Value, targetType);
            }
            else if (valueType.IsScalar && targetType.IsScalar && valueType.Kind != targetType.Kind)
            {
                value = ConvertText(value, valueType, targetType, compound.Value);
            }
            else if (IsWgsl && op is "&" or "|" or "^" && targetType.Kind == ShaderTypeKind.Vector && valueType.IsScalar)
            {
                value = TypeName(targetType, compound) + "(" + value + ")";
            }

            if (IsWgsl && IsMultiSwizzle(compound.Target, out IPropertyReferenceOperation swizzle))
            {
                string current = Translate(swizzle);
                WriteSwizzle(swizzle, Paren(current) + " " + op + " " + Paren(value));
                return null;
            }

            return Lvalue(compound.Target) + " " + op + "= " + value;
        }

        private string? IncrementText(IIncrementOrDecrementOperation increment)
        {
            string op = increment.Kind == OperationKind.Increment ? "++" : "--";
            if (IsAtomicElement(increment.Target, out _))
            {
                WgslUnsupported("Incrementing an atomic buffer element is not supported; use GpuInterlocked.Add", increment);
                return null;
            }

            if (IsWgsl && IsMultiSwizzle(increment.Target, out _))
            {
                Unsupported("Incrementing a multi-component swizzle is not supported", increment);
                return null;
            }

            return Lvalue(increment.Target) + op;
        }

        private string? InterlockedText(IInvocationOperation invocation)
        {
            string name = invocation.TargetMethod.Name;
            IArgumentOperation[] args = SortedArguments(invocation);
            IOperation destination = args[0].Value;
            IPropertyReferenceOperation? element;
            IFieldReferenceOperation? buffer;
            bool isStructMember = false;
            if (destination is IPropertyReferenceOperation { Property.IsIndexer: true, Instance: IFieldReferenceOperation directBuffer } directElement
                && TypeOf(directBuffer).Kind == ShaderTypeKind.RwStructuredBuffer)
            {
                element = directElement;
                buffer = directBuffer;
            }
            else if (destination is IFieldReferenceOperation
                {
                    Instance: IPropertyReferenceOperation { Property.IsIndexer: true, Instance: IFieldReferenceOperation structBuffer } structElement
                }
                && TypeOf(structBuffer).Kind == ShaderTypeKind.RwStructuredBuffer)
            {
                element = structElement;
                buffer = structBuffer;
                isStructMember = true;
            }
            else
            {
                Unsupported("GpuInterlocked destinations must be elements of a GpuRwStructuredBuffer<T> field", invocation);
                return null;
            }

            if (isStructMember && IsWgsl)
            {
                WgslUnsupported("Atomic operations on structured-buffer members are not supported in WGSL", invocation);
                return null;
            }

            ShaderType elementType = TypeOf(destination);
            if (elementType.Kind == ShaderTypeKind.ULong)
            {
                _m.UsesInt64 = true;
                if (IsWgsl)
                {
                    WgslUnsupported("64-bit atomics (GpuInterlocked on ulong) are not supported in WGSL", invocation);
                    return null;
                }
            }

            if (IsWgsl && !_m.AtomicFields.Contains(buffer.Field.OriginalDefinition))
            {
                _m.DiscoveredAtomicFields.Add(buffer.Field.OriginalDefinition);
            }

            string destinationText = isStructMember ? Translate(destination) : IndexerText(element, forWrite: true);
            var values = new List<string>();
            IOperation? original = null;
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i].Parameter?.RefKind == RefKind.Out)
                {
                    original = args[i].Value;
                }
                else
                {
                    values.Add(Translate(args[i].Value));
                }
            }

            string? originalText = null;
            if (original is not null and not IDiscardOperation)
            {
                originalText = OutTarget(original);
            }
            else if (name is "Exchange" or "CompareExchange")
            {
                string temp = Temp();
                _pre.Add(IsHlsl ? TypeName(elementType, invocation) + " " + temp + ";" : "var " + temp + " : " + TypeName(elementType, invocation) + ";");
                originalText = temp;
            }

            if (IsHlsl)
            {
                var hlslArgs = new List<string> { destinationText };
                hlslArgs.AddRange(values);
                if (originalText is not null)
                {
                    hlslArgs.Add(originalText);
                }

                return "Interlocked" + name + "(" + string.Join(", ", hlslArgs) + ")";
            }

            string call = name == "CompareExchange"
                ? "atomicCompareExchangeWeak(&" + destinationText + ", " + string.Join(", ", values) + ").old_value"
                : "atomic" + name + "(&" + destinationText + ", " + string.Join(", ", values) + ")";
            return originalText is null ? call : originalText + " = " + call;
        }

        /// <summary>Returns the lvalue text for an out/ref argument, declaring out variables as needed.</summary>
        private string OutTarget(IOperation value)
        {
            if (value is IDeclarationExpressionOperation { Expression: ILocalReferenceOperation local })
            {
                ShaderType type = Ctx.Classify(local.Local.Type);
                string name = DeclareName(local.Local, local.Local.Name);
                string typeName = TypeName(type, value);
                _pre.Add(IsHlsl ? typeName + " " + name + ";" : "var " + name + " : " + typeName + ";");
                return name;
            }

            if (value is IDiscardOperation discard)
            {
                ShaderType type = TypeOf(discard);
                string temp = Temp();
                string typeName = TypeName(type, value);
                _pre.Add(IsHlsl ? typeName + " " + temp + ";" : "var " + temp + " : " + typeName + ";");
                return temp;
            }

            return Lvalue(value);
        }

        private static IArgumentOperation[] SortedArguments(IInvocationOperation invocation) =>
            invocation.Arguments.OrderBy(a => a.Parameter?.Ordinal ?? 0).ToArray();
    }
}
