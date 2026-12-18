# Extensions

Optional integrations with `Microsoft.Extensions.*` (generic host, logging,
dependency injection, configuration). Games opt in by referencing them.

Dependencies point one way: these assemblies depend on the engine, and nothing
under `src\core` depends on them or on `Microsoft.Extensions.*`.

| Assembly | Purpose |
|---|---|
| `Aibou.Extensions.Hosting` | Runs a game application as a hosted service in the generic host |
