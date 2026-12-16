# Prepared world-level commits

`LevelLoader.PrepareAsync` and `PrepareDocumentAsync` read, validate, and resolve
streaming-feature dependencies without touching an `EntityWorld`.
`CommitQueuedAsync` publishes that preparation through the world's next command
boundary, so prefab, editor, procedural-generation, import, and replacement-level
work can prepare off-thread and mutate the world on its owning phase:

```csharp
LevelLoadPreparation prepared =
    await loader.PrepareDocumentAsync(document, cancellationToken);
Task<LevelInstance> pending =
    loader.CommitQueuedAsync(world, prepared, cancellationToken);

// The normal host frame pumps queued world commands.
LevelInstance instance = await pending;
```

For a URI source, use `PrepareAsync(uri, cancellationToken)` in the same pattern.
`PrefabResolver.SpawnPrefabQueuedAsync` uses this queued path after flattening
and transforming the prefab document. Before the frame loop starts, use
`SpawnPrefabAsync` with exclusive access instead: it needs no command pump.
Editing, procedural, and import tools can use
`PrepareDocumentAsync` directly. For live reloads, prepare and queue the
replacement first; after the commit succeeds, retire the old instance at a later
owning-world command boundary:

```csharp
LevelInstance replacement = await pending;
world.EnqueueCommand(target => LevelLoader.Retire(target, previousInstance));
```

`ReloadAsync` remains a reset-first convenience for replacing the entire world;
use the prepared queued path when the old instance must remain live until its
replacement commits.

Cancellation before the command starts cancels the returned task without
mutating the world. Once commit starts, it completes atomically; cancellation
does not interrupt a partially published level. If `EntityWorld.Reset` discards
the queued command, the task is canceled. An enqueue failure faults the task
before mutation. Synchronous `CommitPrepared` is for callers already executing
at the owning world mutation boundary.

Features that pin external resources should implement
`IStreamingLevelResourceFeature`: prepare immutable handles without retaining
them, acquire one pin inside `LevelFeatureMutation.Apply`, and return one release
action. The committed `LevelInstance` owns those actions; rollback and
`LevelLoader.Retire` release them exactly once. A canceled or discarded queued
commit never acquires the pins.
