using System.Globalization;
using System.Numerics;
using Aibou.Content;
using Aibou.Core.Math;
using Aibou.Input;
using Aibou.Levels;
using Aibou.World;

namespace Aibou.GameTest.World;

/// <summary>
/// Provides an isolated <see cref="EntityWorld"/> paired with a deterministic <see cref="GameTestContext"/>, automatic input and world stepping per tick, level fixture loading, and failure snapshot capture.
/// </summary>
public sealed class WorldGameTestFixture : IDisposable
{
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="WorldGameTestFixture"/> class.
    /// </summary>
    /// <param name="testName">The logical name of the test.</param>
    /// <param name="fixedDeltaTime">The fixed simulation timestep in seconds. Defaults to <c>1f / 60f</c>.</param>
    /// <param name="seed">The deterministic seed for the test run. Defaults to 1337.</param>
    /// <param name="maxEntities">The maximum entity capacity of the isolated world. Defaults to 4096.</param>
    /// <param name="space">The spatial coordinate mode of the isolated world. Defaults to <see cref="WorldSpace.Space3D"/>.</param>
    public WorldGameTestFixture(
        string testName = "WorldGameTest",
        float fixedDeltaTime = 1f / 60f,
        int seed = 1337,
        int maxEntities = 4096,
        WorldSpace space = WorldSpace.Space3D)
    {
        World = new EntityWorld(maxEntities, space)
        {
            FixedTimestep = fixedDeltaTime,
        };
        Context = new GameTestContext(testName, fixedDeltaTime, seed);
        Context.OnTick += StepWorld;
        Context.OnBeforeFailureSnapshot += CaptureFailureSnapshot;
    }

    /// <summary>
    /// Gets the isolated <see cref="EntityWorld"/> owned by this fixture.
    /// </summary>
    public EntityWorld World { get; }

    /// <summary>
    /// Gets the deterministic <see cref="GameTestContext"/> driving this fixture.
    /// </summary>
    public GameTestContext Context { get; }

    /// <summary>
    /// Gets the virtual hardware input state for this fixture.
    /// </summary>
    public SimulatedInputState RawInput => Context.RawInput;

    /// <summary>
    /// Gets the input action manager evaluated on every tick.
    /// </summary>
    public InputManager Input => Context.Input;

    /// <summary>
    /// Gets the current zero-based simulation tick.
    /// </summary>
    public int CurrentTick => Context.CurrentTick;

    /// <summary>
    /// Gets the most recently loaded <see cref="LevelInstance"/>, if any.
    /// </summary>
    public LevelInstance? LoadedLevel { get; private set; }

    /// <summary>
    /// Loads a binary (<c>.aiboulvl</c>) or JSON (<c>.aiboulvl.json</c>) level fixture from <paramref name="contentProvider"/> into <see cref="World"/>.
    /// </summary>
    /// <param name="uri">The content URI of the level document.</param>
    /// <param name="contentProvider">The content provider supplying the level bytes.</param>
    /// <param name="configureLoader">Optional callback to register custom component factories or level entity features.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>The loaded <see cref="LevelInstance"/>.</returns>
    public async Task<LevelInstance> LoadLevelAsync(
        string uri,
        IContentProvider contentProvider,
        Action<LevelLoader>? configureLoader = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        ArgumentNullException.ThrowIfNull(contentProvider);

        var loader = new LevelLoader(contentProvider);
        configureLoader?.Invoke(loader);

        LevelInstance instance = await loader.LoadAsync(World, uri, cancellationToken);
        LoadedLevel = instance;
        Context.RecordEvent("Level", $"Loaded level '{uri}' ({instance.Name}).");
        return instance;
    }

    /// <summary>
    /// Deserializes and loads a JSON (<c>.aiboulvl.json</c>) level fixture directly into <see cref="World"/>.
    /// </summary>
    /// <param name="json">The JSON level document text.</param>
    /// <param name="configureLoader">Optional callback to register custom component factories or level entity features.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>The loaded <see cref="LevelInstance"/>.</returns>
    public async Task<LevelInstance> LoadLevelJsonAsync(
        string json,
        Action<LevelLoader>? configureLoader = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        LevelDocument document = LevelLoader.DeserializeJson(json);
        var loader = new LevelLoader(Array.Empty<IContentProvider>());
        configureLoader?.Invoke(loader);

        LevelInstance instance = await loader.LoadDocumentAsync(World, document, cancellationToken);
        LoadedLevel = instance;
        Context.RecordEvent("Level", $"Loaded JSON level '{instance.Name}'.");
        return instance;
    }

    /// <summary>
    /// Spawns a named entity in <see cref="World"/> with an optional initial 3D transform.
    /// </summary>
    /// <param name="name">The entity display name.</param>
    /// <param name="transform">Optional initial 3D transform.</param>
    /// <returns>The spawned <see cref="Entity"/> handle.</returns>
    [Aibou.Core.Diagnostics.WorldMutation]
    public Entity Spawn(string name, Transform? transform = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return World.Spawn(name, transform);
    }

    /// <summary>
    /// Attempts to find a live entity in <see cref="World"/> by its registered name.
    /// </summary>
    /// <param name="name">The entity name to search for.</param>
    /// <param name="id">When this method returns <see langword="true"/>, contains the matching <see cref="EntityId"/>.</param>
    /// <returns><see langword="true"/> if a live entity with <paramref name="name"/> was found; otherwise, <see langword="false"/>.</returns>
    public bool TryFindEntity(string name, out EntityId id)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Entity found = World.FindByName(name);
        if (found.IsAlive)
        {
            id = found.Id;
            return true;
        }

        id = EntityId.Invalid;
        return false;
    }

    /// <summary>
    /// Gets the 3D position of a live entity in <see cref="World"/>.
    /// </summary>
    /// <param name="id">The target entity identifier.</param>
    /// <returns>The entity's current 3D position.</returns>
    public Vector3 GetPosition(EntityId id)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!World.IsAlive(id))
        {
            throw new InvalidOperationException($"Entity {id} is not alive in the test world.");
        }

        return World.HasTransforms3D
            ? World.Transforms.GetPositionRef(id.SlotIndex)
            : Vector3.Zero;
    }

    /// <summary>
    /// Captures position snapshots of all live entities in <see cref="World"/> into <see cref="Context"/>.
    /// </summary>
    /// <param name="hostRole">The host role label recorded on each snapshot. Defaults to <c>Local</c>.</param>
    public void RecordWorldSnapshot(string hostRole = "Local")
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(hostRole);

        int highWater = World.Registry.HighWaterSlot;
        for (int slot = 0; slot < highWater; slot++)
        {
            if (!World.Registry.TryGetLiveId(slot, out EntityId id))
            {
                continue;
            }

            string name = World.GetName(id);
            if (string.IsNullOrEmpty(name))
            {
                name = string.Create(CultureInfo.InvariantCulture, $"Entity#{slot}");
            }

            Vector3 pos = World.HasTransforms3D
                ? World.Transforms.GetPositionRef(slot)
                : Vector3.Zero;

            Context.RecordEntitySnapshot(new GameTestEntitySnapshot(
                Context.CurrentTick,
                hostRole,
                name,
                pos.X,
                pos.Y,
                pos.Z));
        }
    }

    /// <summary>
    /// Advances the deterministic input and world loop by <paramref name="count"/> ticks.
    /// </summary>
    /// <param name="count">The number of ticks to advance.</param>
    public void AdvanceTicks(int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Context.AdvanceTicks(count);
    }

    /// <summary>
    /// Advances the deterministic input and world loop by enough ticks to cover <paramref name="seconds"/>.
    /// </summary>
    /// <param name="seconds">The simulated duration in seconds.</param>
    public void AdvanceSeconds(float seconds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Context.AdvanceSeconds(seconds);
    }

    /// <summary>
    /// Steps the fixture until <paramref name="predicate"/> returns <see langword="true"/> or <paramref name="timeoutTicks"/> elapses.
    /// </summary>
    /// <param name="predicate">The completion condition to evaluate.</param>
    /// <param name="timeoutTicks">The maximum number of ticks to wait. Defaults to 300.</param>
    /// <param name="message">Optional diagnostic failure message.</param>
    public void SucceedWhen(Func<bool> predicate, int timeoutTicks = 300, string? message = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Context.SucceedWhen(predicate, timeoutTicks, message);
    }

    /// <summary>
    /// Asserts that <paramref name="invariant"/> remains <see langword="true"/> across <paramref name="forTicks"/> ticks.
    /// </summary>
    /// <param name="invariant">The invariant predicate.</param>
    /// <param name="forTicks">The number of ticks to check.</param>
    /// <param name="message">Optional diagnostic failure message.</param>
    public void AssertAlways(Func<bool> invariant, int forTicks, string? message = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Context.AssertAlways(invariant, forTicks, message);
    }

    /// <summary>
    /// Asserts that <paramref name="forbidden"/> remains <see langword="false"/> across <paramref name="forTicks"/> ticks.
    /// </summary>
    /// <param name="forbidden">The forbidden condition.</param>
    /// <param name="forTicks">The number of ticks to check.</param>
    /// <param name="message">Optional diagnostic failure message.</param>
    public void AssertNever(Func<bool> forbidden, int forTicks, string? message = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Context.AssertNever(forbidden, forTicks, message);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Context.OnTick -= StepWorld;
        Context.OnBeforeFailureSnapshot -= CaptureFailureSnapshot;
        World.Dispose();
    }

    private void StepWorld(float dt)
    {
        World.BeginFrame(dt);
        World.StepFixed(dt);
        World.EndFrame(dt);
    }

    private void CaptureFailureSnapshot()
    {
        if (!_disposed)
        {
            RecordWorldSnapshot("Local");
        }
    }
}
