using System.Globalization;
using System.Text;
using Aibou.Rendering.Materials;

namespace Aibou.Samples.Production;

/// <summary>One drawable primitive of the loaded model with its authored material slot.</summary>
/// <param name="Instance">The scene instance identifier.</param>
/// <param name="Slot">The material's index in the model, or -1 when the primitive's material is not listed.</param>
/// <param name="Name">The material name as imported.</param>
internal readonly record struct MaterialSlot(uint Instance, int Slot, string Name);

/// <summary>How the lookdev camera frames the model.</summary>
internal enum LookdevFraming
{
    Portrait,
    Full
}

/// <summary>
/// Exact material targeting parsed from <c>--targets</c>: comma-separated slot indices, exact material names, or
/// <c>*</c>, each optionally suffixed with <c>=Profile</c> to mix profiles across slots.
/// </summary>
internal sealed class LookdevPlan
{
    private readonly List<(string Selector, MaterialRenderProfile Profile)> _entries;

    private LookdevPlan(List<(string, MaterialRenderProfile)> entries, ToonSubsurfaceSettings? subsurface,
        ToonDiffusionProfile? diffusion, string? customTemplate)
    {
        _entries = entries;
        Subsurface = subsurface;
        Diffusion = diffusion;
        CustomTemplate = customTemplate;
    }

    public ToonSubsurfaceSettings? Subsurface { get; }
    public ToonDiffusionProfile? Diffusion { get; }
    public string? CustomTemplate { get; }
    public bool IsEmpty => _entries.Count == 0;

    public static LookdevPlan Parse(string? profile, string? targets, string? diffusion, string? customTemplate)
    {
        MaterialRenderProfile? fallback = profile is null ? null : ParseProfile(profile);
        ToonDiffusionProfile? preset = null;
        if (diffusion is not null)
        {
            if (!Enum.TryParse(diffusion, ignoreCase: true, out ToonDiffusionProfile parsed) || !Enum.IsDefined(parsed) ||
                char.IsDigit(diffusion[0]))
            {
                throw new ArgumentException($"Unknown --diffusion '{diffusion}'. Use skin, wax, jade or fur.");
            }

            preset = parsed;
        }

        var entries = new List<(string, MaterialRenderProfile)>();
        if (targets is null)
        {
            if (fallback is not null)
            {
                throw new ArgumentException("--profile needs --targets with exact slot indices or material names, or * for every slot.");
            }
        }
        else
        {
            foreach (string raw in targets.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int equals = raw.LastIndexOf('=');
                string selector = equals < 0 ? raw : raw[..equals].Trim();
                MaterialRenderProfile? entryProfile = equals < 0 ? fallback : ParseProfile(raw[(equals + 1)..].Trim());
                if (selector.Length == 0 || entryProfile is null)
                {
                    throw new ArgumentException($"Target '{raw}' needs a profile: use slot=Profile or pass --profile.");
                }

                entries.Add((selector, entryProfile.Value));
            }
        }

        bool needsCustom = entries.Any(e => e.Item2 == MaterialRenderProfile.Custom);
        if (needsCustom && string.IsNullOrWhiteSpace(customTemplate))
        {
            throw new ArgumentException("The Custom profile needs --custom-template <registered template name>.");
        }

        ToonSubsurfaceSettings? settings = preset is { } p ? ToonSubsurfaceSettings.FromProfile(p) : null;
        return new LookdevPlan(entries, settings, preset, customTemplate);
    }

    /// <summary>Throws when a selector matches no slot, so typos never silently render the authored look.</summary>
    public void Validate(IReadOnlyList<MaterialSlot> slots)
    {
        foreach (var (selector, _) in _entries)
        {
            if (!slots.Any(slot => Matches(selector, slot)))
            {
                throw new ArgumentException($"Target '{selector}' matches no material slot. Available slots:{Environment.NewLine}" +
                    Describe(slots));
            }
        }
    }

    public bool TryGetProfile(MaterialSlot slot, out MaterialRenderProfile profile)
    {
        // The most specific selector wins: an exact index or name overrides *.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                var (selector, entryProfile) = _entries[i];
                if ((selector == "*") == (pass == 1) && Matches(selector, slot))
                {
                    profile = entryProfile;
                    return true;
                }
            }
        }

        profile = default;
        return false;
    }

    /// <summary>Returns a canonical description for movie fingerprints and logs.</summary>
    public string Fingerprint()
    {
        if (IsEmpty)
        {
            return "authored";
        }

        var builder = new StringBuilder();
        foreach (var (selector, profile) in _entries)
        {
            builder.Append(selector).Append('=').Append(profile).Append(';');
        }

        builder.Append("diffusion=").Append(Diffusion?.ToString() ?? "authored");
        if (CustomTemplate is not null)
        {
            builder.Append(";custom=").Append(CustomTemplate);
        }

        return builder.ToString();
    }

    public static string Describe(IReadOnlyList<MaterialSlot> slots)
    {
        var builder = new StringBuilder();
        foreach (var group in slots.GroupBy(s => (s.Slot, s.Name)).OrderBy(g => g.Key.Slot))
        {
            builder.Append(CultureInfo.InvariantCulture, $"  {group.Key.Slot,3}  {group.Key.Name}  ({group.Count()} primitive(s)){Environment.NewLine}");
        }

        return builder.ToString();
    }

    private static bool Matches(string selector, MaterialSlot slot) =>
        selector == "*" ||
        (int.TryParse(selector, NumberStyles.None, CultureInfo.InvariantCulture, out int index) ? index == slot.Slot :
            string.Equals(selector, slot.Name, StringComparison.Ordinal));

    private static MaterialRenderProfile ParseProfile(string text)
    {
        if (text.Length == 0 || char.IsDigit(text[0]) || text[0] == '-' ||
            !Enum.TryParse(text, ignoreCase: true, out MaterialRenderProfile profile) || !Enum.IsDefined(profile))
        {
            throw new ArgumentException(
                $"Unknown profile '{text}'. Use {string.Join(", ", Enum.GetNames<MaterialRenderProfile>())}.");
        }

        return profile;
    }
}
