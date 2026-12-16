using System.Diagnostics;

namespace Aibou.GameTest;

/// <summary>
/// Typed C# Given / When / Then scenario builder combining BDD player expectations with deterministic TDD execution.
/// </summary>
public sealed class GameScenario
{
    private readonly List<GameScenarioStep> _steps = [];

    private GameScenario(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>Gets the player-centric scenario name.</summary>
    public string Name { get; }

    /// <summary>Gets the ordered steps registered on this scenario.</summary>
    public IReadOnlyList<GameScenarioStep> Steps => _steps;

    /// <summary>Creates a new named <see cref="GameScenario"/>.</summary>
    public static GameScenario Create(string name) => new(name);

    /// <summary>Registers a <see cref="GameScenarioStepKind.Given"/> setup step.</summary>
    public GameScenario Given(string description, Action<GameTestContext> action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentNullException.ThrowIfNull(action);
        _steps.Add(new GameScenarioStep(GameScenarioStepKind.Given, description, action));
        return this;
    }

    /// <summary>Registers a <see cref="GameScenarioStepKind.When"/> player action or simulation step.</summary>
    public GameScenario When(string description, Action<GameTestContext> action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentNullException.ThrowIfNull(action);
        _steps.Add(new GameScenarioStep(GameScenarioStepKind.When, description, action));
        return this;
    }

    /// <summary>Registers a <see cref="GameScenarioStepKind.Then"/> assertion step.</summary>
    public GameScenario Then(string description, Action<GameTestContext> action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentNullException.ThrowIfNull(action);
        _steps.Add(new GameScenarioStep(GameScenarioStepKind.Then, description, action));
        return this;
    }

    /// <summary>
    /// Executes all registered steps sequentially against <paramref name="context"/>, recording timeline events
    /// and capturing a failure <see cref="GameTestReplayArtifact"/> if any step throws.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Scenario runner captures any assertion or runtime failure into a structured GameTestResult with replay artifact.")]
    public GameTestResult Run(GameTestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var sw = Stopwatch.StartNew();

        for (int i = 0; i < _steps.Count; i++)
        {
            GameScenarioStep step = _steps[i];
            string label = $"{step.Kind} {step.Description}";
            context.RecordEvent(step.Kind.ToString(), step.Description);

            try
            {
                step.Action(context);
            }
            catch (GameTestFailureException ex)
            {
                sw.Stop();
                string message = $"[{label}] {ex.Message}";
                GameTestReplayArtifact artifact = ex.ReplayArtifact ?? context.BuildReplayArtifact(passed: false, failureMessage: message);
                return new GameTestResult(Name, passed: false, context.CurrentTick, sw.Elapsed.TotalMilliseconds, message, artifact);
            }
            catch (Exception ex)
            {
                sw.Stop();
                string message = $"[{label}] {ex.Message}";
                GameTestReplayArtifact artifact = context.BuildReplayArtifact(passed: false, failureMessage: message);
                return new GameTestResult(Name, passed: false, context.CurrentTick, sw.Elapsed.TotalMilliseconds, message, artifact);
            }
        }

        sw.Stop();
        return new GameTestResult(Name, passed: true, context.CurrentTick, sw.Elapsed.TotalMilliseconds);
    }
}
