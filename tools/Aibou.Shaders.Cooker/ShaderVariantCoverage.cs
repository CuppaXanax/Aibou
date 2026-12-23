using Aibou.Rhi;

namespace Aibou.Shaders.Cooker;

/// <summary>Compares a development capture with a cooked archive without requiring a graphics device.</summary>
public static class ShaderVariantCoverage
{
    /// <summary>Returns the sorted identities requested by a capture but absent from the cooked manifest.</summary>
    public static IReadOnlyList<string> FindMissingVariants(
        IEnumerable<string> capturedIdentities,
        IEnumerable<string> cookedIdentities)
    {
        ArgumentNullException.ThrowIfNull(capturedIdentities);
        ArgumentNullException.ThrowIfNull(cookedIdentities);

        HashSet<string> cooked = new(cookedIdentities.Select(CompileIdentity), StringComparer.Ordinal);
        SortedSet<string> missing = new(StringComparer.Ordinal);
        foreach (string identity in capturedIdentities)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(identity);
            if (!cooked.Contains(CompileIdentity(identity)))
            {
                missing.Add(identity);
            }
        }

        return Array.AsReadOnly(missing.ToArray());
    }

    private static string CompileIdentity(string identity)
    {
        if (identity.StartsWith("program:v1:", StringComparison.Ordinal))
        {
            return identity;
        }
        if (identity.StartsWith("source:", StringComparison.Ordinal))
        {
            int start = identity.LastIndexOf(':', StringComparison.Ordinal) + 1;
            if (identity.Length - start == System.Security.Cryptography.SHA256.HashSizeInBytes * 2)
            {
                return "source:" + identity[start..];
            }
        }
        return identity;
    }

    /// <summary>Throws one actionable error listing all capture requests missing from the cooked archive.</summary>
    public static void VerifyCoverage(ShaderVariantArchive capture, ShaderVariantArchive cooked)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(cooked);
        if (!string.Equals(capture.Format, cooked.Format, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"Cannot compare '{capture.Format}' capture data with a '{cooked.Format}' shader archive.",
                nameof(cooked));
        }

        IReadOnlyList<string> missing = FindMissingVariants(capture.VariantIdentities, cooked.VariantIdentities);
        if (missing.Count == 0)
        {
            return;
        }

        var message = new System.Text.StringBuilder();
        message.Append("Shader coverage failed: ")
            .Append(missing.Count)
            .Append(' ')
            .Append(capture.Format)
            .AppendLine(" variant(s) requested by the smoke capture are absent from the cooked archive:");
        foreach (string identity in missing)
        {
            message.Append("  - ").AppendLine(identity);
        }
        message.AppendLine("Add the missing material/pass/capability to ShaderSet, or declare a genuinely dynamic request as an explicit extra, then recook.");
        throw new InvalidOperationException(message.ToString());
    }
}
