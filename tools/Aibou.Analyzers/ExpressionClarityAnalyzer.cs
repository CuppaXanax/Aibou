using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Aibou.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ExpressionClarityAnalyzer : DiagnosticAnalyzer
{
    public const string NestedConditionalId = "AIBOU050";
    public const string ConditionalSideEffectId = "AIBOU051";
    public const string AssignmentConditionId = "AIBOU052";
    public const string ComplexExpressionBodyId = "AIBOU053";
    public const string InvocationBooleanSoupId = "AIBOU054";
    public const string CreationBooleanSoupId = "AIBOU055";
    public const string DelegateBooleanSoupId = "AIBOU056";
    public const string ConstructorInitializerBooleanSoupId = "AIBOU057";
    public const string AttributeBooleanSoupId = "AIBOU058";
    public const string ManyBooleanArgumentsId = "AIBOU059";

    private static readonly DiagnosticDescriptor NestedConditional = Rule(
        NestedConditionalId, "Nested conditional expression", "Nested conditional expressions are hard to read; extract a named condition or use a switch expression");
    private static readonly DiagnosticDescriptor ConditionalSideEffect = Rule(
        ConditionalSideEffectId, "Side effect in conditional expression", "Avoid mutation inside a short-circuit or conditional expression");
    private static readonly DiagnosticDescriptor AssignmentCondition = Rule(
        AssignmentConditionId, "Assignment in condition", "Assignment in a condition may be accidental; use an explicit comparison or move the assignment out of the condition");
    private static readonly DiagnosticDescriptor ComplexExpressionBody = Rule(
        ComplexExpressionBodyId, "Complex effectful expression body", "Use a block body for an effectful expression containing conditional control flow");
    private static readonly DiagnosticDescriptor InvocationBooleanSoup = BooleanCallRule(
        InvocationBooleanSoupId, "Method call passes multiple positional Boolean literals");
    private static readonly DiagnosticDescriptor CreationBooleanSoup = BooleanCallRule(
        CreationBooleanSoupId, "Constructor call passes multiple positional Boolean literals");
    private static readonly DiagnosticDescriptor DelegateBooleanSoup = BooleanCallRule(
        DelegateBooleanSoupId, "Delegate call passes multiple positional Boolean literals");
    private static readonly DiagnosticDescriptor ConstructorInitializerBooleanSoup = BooleanCallRule(
        ConstructorInitializerBooleanSoupId, "Constructor initializer passes multiple positional Boolean literals");
    private static readonly DiagnosticDescriptor AttributeBooleanSoup = BooleanCallRule(
        AttributeBooleanSoupId, "Attribute passes multiple positional Boolean literals");
    private static readonly DiagnosticDescriptor ManyBooleanArguments = BooleanCallRule(
        ManyBooleanArgumentsId, "Method call passes three or more positional Boolean literals");

    private static readonly ImmutableArray<DiagnosticDescriptor> Rules = ImmutableArray.Create(
        NestedConditional, ConditionalSideEffect, AssignmentCondition, ComplexExpressionBody,
        InvocationBooleanSoup, CreationBooleanSoup, DelegateBooleanSoup,
        ConstructorInitializerBooleanSoup, AttributeBooleanSoup, ManyBooleanArguments);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => Rules;

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeConditional, SyntaxKind.ConditionalExpression);
        context.RegisterSyntaxNodeAction(AnalyzeShortCircuit, SyntaxKind.LogicalAndExpression, SyntaxKind.LogicalOrExpression, SyntaxKind.CoalesceExpression);
        context.RegisterSyntaxNodeAction(AnalyzeCondition, SyntaxKind.IfStatement, SyntaxKind.WhileStatement, SyntaxKind.DoStatement, SyntaxKind.ForStatement);
        context.RegisterSyntaxNodeAction(AnalyzeExpressionBody,
            SyntaxKind.MethodDeclaration, SyntaxKind.LocalFunctionStatement, SyntaxKind.PropertyDeclaration,
            SyntaxKind.IndexerDeclaration, SyntaxKind.OperatorDeclaration, SyntaxKind.ConversionOperatorDeclaration,
            SyntaxKind.ConstructorDeclaration, SyntaxKind.GetAccessorDeclaration, SyntaxKind.SetAccessorDeclaration);
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
        context.RegisterSyntaxNodeAction(AnalyzeCreation, SyntaxKind.ObjectCreationExpression, SyntaxKind.ImplicitObjectCreationExpression);
        context.RegisterSyntaxNodeAction(AnalyzeConstructorInitializer, SyntaxKind.ThisConstructorInitializer, SyntaxKind.BaseConstructorInitializer);
        context.RegisterSyntaxNodeAction(AnalyzeAttribute, SyntaxKind.Attribute);
    }

    private static void AnalyzeConditional(SyntaxNodeAnalysisContext context)
    {
        var expression = (ConditionalExpressionSyntax)context.Node;
        if (HasNestedConditional(expression, 2))
        {
            context.ReportDiagnostic(Diagnostic.Create(NestedConditional, expression.QuestionToken.GetLocation()));
        }

        if (ContainsDirectSideEffect(expression.Condition)
            || ContainsDirectSideEffect(expression.WhenTrue)
            || ContainsDirectSideEffect(expression.WhenFalse))
        {
            context.ReportDiagnostic(Diagnostic.Create(ConditionalSideEffect, expression.QuestionToken.GetLocation()));
        }
    }

    private static void AnalyzeShortCircuit(SyntaxNodeAnalysisContext context)
    {
        var expression = (ExpressionSyntax)context.Node;
        ExpressionSyntax evaluatedConditionally = expression switch
        {
            BinaryExpressionSyntax binary => binary.Right,
            _ => expression
        };
        SyntaxNode? loop = expression.Ancestors().FirstOrDefault(node =>
            node is WhileStatementSyntax || node is ForStatementSyntax || node is DoStatementSyntax);
        if (ContainsShortCircuitSideEffect(evaluatedConditionally, loop))
        {
            context.ReportDiagnostic(Diagnostic.Create(ConditionalSideEffect, evaluatedConditionally.GetLocation()));
        }
    }

    private static void AnalyzeCondition(SyntaxNodeAnalysisContext context)
    {
        ExpressionSyntax? condition = context.Node switch
        {
            IfStatementSyntax node => node.Condition,
            WhileStatementSyntax node => node.Condition,
            DoStatementSyntax node => node.Condition,
            ForStatementSyntax node => node.Condition,
            _ => null
        };
        if (condition is null)
        {
            return;
        }

        foreach (AssignmentExpressionSyntax assignment in condition.DescendantNodesAndSelf(n => !IsCallableBoundary(n)).OfType<AssignmentExpressionSyntax>())
        {
            if (IsInitializerMutation(assignment) || IsWhileReadIdiom(context.Node, assignment))
            {
                continue;
            }

            context.ReportDiagnostic(Diagnostic.Create(AssignmentCondition, assignment.OperatorToken.GetLocation()));
        }
    }

    private static void AnalyzeExpressionBody(SyntaxNodeAnalysisContext context)
    {
        ArrowExpressionClauseSyntax? arrow = context.Node switch
        {
            BaseMethodDeclarationSyntax method => method.ExpressionBody,
            LocalFunctionStatementSyntax local => local.ExpressionBody,
            PropertyDeclarationSyntax property => property.ExpressionBody,
            IndexerDeclarationSyntax indexer => indexer.ExpressionBody,
            AccessorDeclarationSyntax accessor => accessor.ExpressionBody,
            _ => null
        };
        if (arrow is null)
        {
            return;
        }

        ExpressionSyntax body = arrow.Expression;
        bool hasControlFlow = body.DescendantNodesAndSelf().Any(node =>
            node is ConditionalExpressionSyntax conditional
                && (ContainsDirectSideEffect(conditional.WhenTrue) || ContainsDirectSideEffect(conditional.WhenFalse))
                || node is BinaryExpressionSyntax binary && (binary.IsKind(SyntaxKind.LogicalAndExpression) || binary.IsKind(SyntaxKind.LogicalOrExpression))
                    && ContainsDirectSideEffect(binary.Right));
        bool hasEffect = hasControlFlow;
        if (hasControlFlow && hasEffect)
        {
            context.ReportDiagnostic(Diagnostic.Create(ComplexExpressionBody, arrow.ArrowToken.GetLocation()));
        }
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        IMethodSymbol? method = context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol as IMethodSymbol;
        if (method?.MethodKind == MethodKind.DelegateInvoke)
        {
            ReportBooleanArguments(context, invocation.ArgumentList.Arguments, method.Parameters, DelegateBooleanSoup);
        }
        else
        {
            int count = CountBooleanArguments(context, invocation.ArgumentList.Arguments);
            if (count >= 3)
            {
                context.ReportDiagnostic(Diagnostic.Create(ManyBooleanArguments, invocation.ArgumentList.Arguments[0].GetLocation()));
            }
            else if (count == 2)
            {
                ReportBooleanArguments(context, invocation.ArgumentList.Arguments, method?.Parameters, InvocationBooleanSoup);
            }
        }
    }

    private static void AnalyzeCreation(SyntaxNodeAnalysisContext context)
    {
        SeparatedSyntaxList<ArgumentSyntax> arguments = context.Node switch
        {
            ObjectCreationExpressionSyntax creation => creation.ArgumentList?.Arguments ?? default,
            ImplicitObjectCreationExpressionSyntax creation => creation.ArgumentList.Arguments,
            _ => default
        };
        IMethodSymbol? constructor = context.SemanticModel.GetSymbolInfo(context.Node, context.CancellationToken).Symbol as IMethodSymbol;
        ReportBooleanArguments(context, arguments, constructor?.Parameters, CreationBooleanSoup);
    }

    private static void AnalyzeConstructorInitializer(SyntaxNodeAnalysisContext context)
    {
        var initializer = (ConstructorInitializerSyntax)context.Node;
        IMethodSymbol? constructor = context.SemanticModel.GetSymbolInfo(initializer, context.CancellationToken).Symbol as IMethodSymbol;
        ReportBooleanArguments(context, initializer.ArgumentList.Arguments, constructor?.Parameters, ConstructorInitializerBooleanSoup);
    }

    private static void AnalyzeAttribute(SyntaxNodeAnalysisContext context)
    {
        var attribute = (AttributeSyntax)context.Node;
        IMethodSymbol? constructor = context.SemanticModel.GetSymbolInfo(attribute, context.CancellationToken).Symbol as IMethodSymbol;
        if (attribute.ArgumentList is null || constructor is null)
        {
            return;
        }

        int boolLiterals = 0;
        foreach (AttributeArgumentSyntax argument in attribute.ArgumentList.Arguments)
        {
            if (argument.NameEquals is null && argument.NameColon is null
                && argument.Expression is LiteralExpressionSyntax literal
                && (literal.IsKind(SyntaxKind.TrueLiteralExpression) || literal.IsKind(SyntaxKind.FalseLiteralExpression))
                && context.SemanticModel.GetOperation(argument, context.CancellationToken) is IArgumentOperation operation
                && operation.Parameter?.Type.SpecialType == SpecialType.System_Boolean)
            {
                boolLiterals++;
            }
        }

        if (boolLiterals >= 2)
        {
            context.ReportDiagnostic(Diagnostic.Create(AttributeBooleanSoup, attribute.ArgumentList.Arguments[0].GetLocation()));
        }
    }

    private static void ReportBooleanArguments(
        SyntaxNodeAnalysisContext context,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        ImmutableArray<IParameterSymbol>? parameters,
        DiagnosticDescriptor rule)
    {
        if (parameters is null || arguments.Count == 0)
        {
            return;
        }

        int positionalBooleanLiterals = 0;
        foreach (ArgumentSyntax argument in arguments)
        {
            if (argument.NameColon is null
                && argument.Expression is LiteralExpressionSyntax literal
                && (literal.IsKind(SyntaxKind.TrueLiteralExpression) || literal.IsKind(SyntaxKind.FalseLiteralExpression)))
            {
                IArgumentOperation? operation = context.SemanticModel.GetOperation(argument, context.CancellationToken) as IArgumentOperation;
                if (operation?.Parameter?.Type.SpecialType == SpecialType.System_Boolean)
                {
                    positionalBooleanLiterals++;
                }
            }
        }

        if (positionalBooleanLiterals >= 2)
        {
            context.ReportDiagnostic(Diagnostic.Create(rule, arguments[0].GetLocation()));
        }
    }

    private static int CountBooleanArguments(SyntaxNodeAnalysisContext context, SeparatedSyntaxList<ArgumentSyntax> arguments)
    {
        int count = 0;
        foreach (ArgumentSyntax argument in arguments)
        {
            if (argument.NameColon is null
                && argument.Expression is LiteralExpressionSyntax literal
                && (literal.IsKind(SyntaxKind.TrueLiteralExpression) || literal.IsKind(SyntaxKind.FalseLiteralExpression))
                && context.SemanticModel.GetOperation(argument, context.CancellationToken) is IArgumentOperation operation
                && operation.Parameter?.Type.SpecialType == SpecialType.System_Boolean)
            {
                count++;
            }
        }

        return count;
    }

    private static bool ContainsDirectSideEffect(SyntaxNode node) =>
        !IsCallableBoundary(node) && (
            IsMutation(node) && !IsInitializerMutation(node)
            || node.ChildNodes().Where(child => !IsCallableBoundary(child)).Any(ContainsDirectSideEffect));

    private static bool ContainsShortCircuitSideEffect(SyntaxNode node, SyntaxNode? loop) =>
        node.DescendantNodesAndSelf(n => !IsCallableBoundary(n)).Any(candidate =>
            IsMutation(candidate)
            && !IsInitializerMutation(candidate)
            && !(loop is not null && IsCounterMutation(candidate)));

    private static bool IsInitializerMutation(SyntaxNode node) =>
        node is AssignmentExpressionSyntax
        && node.Parent is InitializerExpressionSyntax initializer
        && initializer.Parent is ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax or WithExpressionSyntax;

    private static bool IsCounterMutation(SyntaxNode node)
    {
        if (node is not PrefixUnaryExpressionSyntax and not PostfixUnaryExpressionSyntax)
        {
            return false;
        }

        SyntaxNode? parent = node.Parent;
        while (parent is ParenthesizedExpressionSyntax)
        {
            parent = parent.Parent;
        }

        return parent is BinaryExpressionSyntax binary && IsComparison(binary.Kind());
    }

    private static bool IsMutation(SyntaxNode node) =>
        node is AssignmentExpressionSyntax
            || node is PrefixUnaryExpressionSyntax prefix && (prefix.IsKind(SyntaxKind.PreIncrementExpression) || prefix.IsKind(SyntaxKind.PreDecrementExpression))
            || node is PostfixUnaryExpressionSyntax postfix && (postfix.IsKind(SyntaxKind.PostIncrementExpression) || postfix.IsKind(SyntaxKind.PostDecrementExpression));

    private static bool HasNestedConditional(ConditionalExpressionSyntax expression, int remaining)
        => expression.WhenTrue.DescendantNodesAndSelf(n => !IsCallableBoundary(n))
            .OfType<ConditionalExpressionSyntax>()
            .Any(child => remaining == 1 || HasNestedConditional(child, remaining - 1));

    private static bool IsWhileReadIdiom(SyntaxNode conditionOwner, AssignmentExpressionSyntax assignment)
    {
        if (conditionOwner is not WhileStatementSyntax)
        {
            return false;
        }

        SyntaxNode? parent = assignment.Parent;
        while (parent is ParenthesizedExpressionSyntax)
        {
            parent = parent.Parent;
        }

        if (parent is BinaryExpressionSyntax binary
            && IsComparison(binary.Kind())
            && binary.DescendantNodesAndSelf().OfType<AssignmentExpressionSyntax>().Count() == 1)
        {
            return true;
        }

        return parent is IsPatternExpressionSyntax isPattern
            && isPattern.Pattern is UnaryPatternSyntax unary
            && unary.IsKind(SyntaxKind.NotPattern)
            && unary.Pattern is ConstantPatternSyntax constant
            && constant.Expression.IsKind(SyntaxKind.NullLiteralExpression);
    }

    private static bool IsComparison(SyntaxKind kind) =>
        kind == SyntaxKind.EqualsExpression
            || kind == SyntaxKind.NotEqualsExpression
            || kind == SyntaxKind.GreaterThanExpression
            || kind == SyntaxKind.GreaterThanOrEqualExpression
            || kind == SyntaxKind.LessThanExpression
            || kind == SyntaxKind.LessThanOrEqualExpression;

    private static bool IsCallableBoundary(SyntaxNode node) =>
        node is AnonymousFunctionExpressionSyntax
            || node is LocalFunctionStatementSyntax
            || node is BaseMethodDeclarationSyntax;

    private static DiagnosticDescriptor BooleanCallRule(string id, string title) =>
        new DiagnosticDescriptor(
            id, title, "Pass Boolean options by name instead of position", "Aibou.Maintainability",
            DiagnosticSeverity.Warning, isEnabledByDefault: true,
            description: "Multiple positional Boolean literals are difficult to understand at call sites.");

    private static DiagnosticDescriptor Rule(string id, string title, string message) =>
        new DiagnosticDescriptor(
            id, title, message, "Aibou.Maintainability",
            DiagnosticSeverity.Warning, isEnabledByDefault: true,
            description: "Prefer clear control flow and named Boolean options while retaining idiomatic pure expressions.");
}
