# Capacity and policy contracts

- Write a failing boundary regression before changing a limit. Cover the last valid item, the first excess item, and recovery. For a batch, assert the contents and order of the last batch, not just a count.
- Correctness-critical work must finish or fail explicitly before committing partial state. Never silently clamp, skip or acknowledge it. Prefer reusable growth during setup or bounded batches during execution. Keep warmed frame and simulation paths allocation-free.
- Give policy numbers and strings one descriptive owner. Name units, protocol identifiers, keys, defaults and thresholds with `const` where possible. Reuse the existing definition. Do not replace literals with aliases such as `Number32` or `StringFoo`.
- Keep hardware and file-format limits in their contract. Validate before recording work and report requested versus supported values. Keep shader and host declarations in sync.
- Use typed subsystem options, bound at host registration, for application-specific budgets. Inject a service only for replaceable behavior. Document defaults, units, memory cost, exhaustion and whether changes require a restart.
- Intentional degradation requires a deterministic selection policy and observable dropped-work counters. Never claim a complete result from a partial operation.
- Review `AIBOU073` diagnostics. Check packed data, fixed scratch buffers, implicit array bounds, `Min`/`Clamp`, early exits, and string-based configuration lookups. A named constant explains a limit; it does not make truncation safe.
