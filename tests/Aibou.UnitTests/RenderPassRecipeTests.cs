using Aibou.Rendering.RenderGraph;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RenderPassRecipeTests
{
    [Fact]
    public void TryAdd_IsSingleUseForTheSamePassInstance()
    {
        using var recipe = new RenderPassRecipe();
        using var pass = new TestPass("pass");

        Assert.True(recipe.TryAdd(pass));
        Assert.False(recipe.TryAdd(pass));
        Assert.Equal(1, recipe.Count);
    }

    [Fact]
    public void ReplaceAndRemove_DisposeOwnedPasses()
    {
        using var recipe = new RenderPassRecipe();
        using var original = new TestPass("pass");
        using var replacement = new TestPass("replacement");
        recipe.Add(original);

        Assert.True(recipe.Replace("pass", replacement));
        Assert.True(original.Disposed);
        Assert.True(recipe.Remove("replacement"));
        Assert.True(replacement.Disposed);
    }

    [Fact]
    public void Phases_SupportAliasesAndRejectInvalidOptions()
    {
        using var recipe = new RenderPassRecipe();
        recipe.AddPhase("Geometry", options => options.Aliases.Add("Opaque"));
        recipe.AddPhase("Overlay", options => options.After.Add("Opaque"));

        Assert.False(recipe.TryAddPhase("opaque"));
        Assert.Throws<InvalidOperationException>(() => recipe.AddPhase("Other", options => options.Aliases.Add("Opaque")));
        Assert.False(recipe.TryAddPhase("opaque"));
        using var opaque = new TestPass("opaque");
        using var overlay = new TestPass("overlay");
        recipe.Add("Opaque", opaque);
        recipe.Add("Overlay", overlay);
        Assert.Throws<ArgumentException>(() => recipe.AddPhase(" ", null));
        Assert.Throws<InvalidOperationException>(() => recipe.AddPhaseAlias("Late", "Missing"));
    }

    [Fact]
    public void RenderGraph_PreservesRegistrationOrderForEqualStageAndOrder()
    {
        using var graph = new RenderGraph(null!);
        using var first = new TestPass("first");
        using var second = new TestPass("second");
        graph.AddPass(first);
        graph.AddPass(second);

        graph.BeginFrame();

        Assert.Equal([first, second], graph.Passes);
    }

    private sealed class TestPass(string name) : IRenderPass, IDisposable
    {
        public string Name { get; } = name;
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public bool Disposed { get; private set; }
        public void Setup(RenderGraphBuilder builder) { }
        public void Execute(RenderGraphContext context) { }
        public void Dispose() => Disposed = true;
    }
}
