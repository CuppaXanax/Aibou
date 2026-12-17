using System.Diagnostics.CodeAnalysis;

namespace Aibou.Animation.Vector;

/// <summary>Edits and inspects a vector document's frame-based exposure and motion tracks.</summary>
public static class VectorDocumentEditor
{
    /// <summary>Validates document structure, references, timing, and authored values.</summary>
    /// <exception cref="ArgumentNullException">The document is null.</exception>
    /// <exception cref="ArgumentException">The document contains invalid data.</exception>
    public static void Validate(VectorDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Version != 1 || document.Width <= 0 || document.Height <= 0 || document.Fps <= 0)
        {
            Invalid("document", "Version must be 1 and width, height, and FPS must be positive.");
        }

        List<VectorArtwork> symbols = document.Symbols ?? InvalidValue<List<VectorArtwork>>("symbols", "Collection is required.");
        List<VectorShot> shots = document.Shots ?? InvalidValue<List<VectorShot>>("shots", "Collection is required.");
        Dictionary<string, VectorArtwork> symbolsById = new(StringComparer.Ordinal);
        for (int i = 0; i < symbols.Count; i++)
        {
            VectorArtwork artwork = symbols[i] ?? InvalidValue<VectorArtwork>($"symbols[{i}]", "Entry is required.");
            RequireId(artwork.Id, $"symbols[{i}].id");
            if (!symbolsById.TryAdd(artwork.Id, artwork))
            {
                Invalid($"symbols[{i}].id", $"Duplicate symbol ID '{artwork.Id}'.");
            }

            List<VectorLayer> layers = artwork.Layers ?? InvalidValue<List<VectorLayer>>($"symbols[{i}].layers", "Collection is required.");
            HashSet<string> layerIds = new(StringComparer.Ordinal);
            for (int layerIndex = 0; layerIndex < layers.Count; layerIndex++)
            {
                VectorLayer layer = layers[layerIndex] ?? InvalidValue<VectorLayer>($"symbols[{i}].layers[{layerIndex}]", "Entry is required.");
                string layerPath = $"symbols[{i}].layers[{layerIndex}]";
                RequireId(layer.Id, $"{layerPath}.id");
                if (!layerIds.Add(layer.Id))
                {
                    Invalid($"{layerPath}.id", $"Duplicate layer ID '{layer.Id}'.");
                }

                RequireId(layer.CelTrack, $"{layerPath}.celTrack");
                RequireId(layer.MotionTrack, $"{layerPath}.motionTrack");
                if (layer.CelTrack == layer.MotionTrack)
                {
                    Invalid($"{layerPath}.motionTrack", "Exposure and motion track IDs must differ within a layer.");
                }
                if (layer.Step is < 1 or > 3)
                {
                    Invalid($"{layerPath}.step", "Sampling step must be one, two or three.");
                }

                List<VectorCel> cels = layer.Cels ?? InvalidValue<List<VectorCel>>($"{layerPath}.cels", "Collection is required.");
                ValidateOrderedKeys(cels, $"{layerPath}.cels", ValidateCel);
                ValidateTweenTargets(cels, $"{layerPath}.cels");
                List<VectorPose> poses = layer.Poses ?? InvalidValue<List<VectorPose>>($"{layerPath}.poses", "Collection is required.");
                ValidateOrderedKeys(poses, $"{layerPath}.poses", ValidatePose);
            }
        }

        HashSet<string> shotIds = new(StringComparer.Ordinal);
        for (int i = 0; i < shots.Count; i++)
        {
            VectorShot shot = shots[i] ?? InvalidValue<VectorShot>($"shots[{i}]", "Entry is required.");
            string path = $"shots[{i}]";
            RequireId(shot.Id, $"{path}.id");
            if (!shotIds.Add(shot.Id))
            {
                Invalid($"{path}.id", $"Duplicate shot ID '{shot.Id}'.");
            }

            RequireId(shot.Symbol, $"{path}.symbol");
            if (!symbolsById.ContainsKey(shot.Symbol))
            {
                Invalid($"{path}.symbol", $"Missing root symbol '{shot.Symbol}'.");
            }

            if (shot.Frames <= 0)
            {
                Invalid($"{path}.frames", "Shot duration must be positive.");
            }

            if (shot.Audio is not null && (string.IsNullOrWhiteSpace(shot.Audio) || Path.IsPathRooted(shot.Audio)))
            {
                Invalid($"{path}.audio", "Audio must be a non-empty path relative to the document.");
            }
        }

        ValidateSymbolGraph(symbolsById);
    }

    /// <summary>Gets the cel active at a zero-based frame, or null when the layer has no earlier key.</summary>
    public static VectorCel? GetCelAtFrame(VectorLayer layer, int frame)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        return FindKeyAtFrame(layer.Cels, frame);
    }

    /// <summary>Gets the pose active at a zero-based frame, or null when the layer has no earlier key.</summary>
    public static VectorPose? GetPoseAtFrame(VectorLayer layer, int frame)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        return FindKeyAtFrame(layer.Poses, frame);
    }

    /// <summary>Finds a cel by its stable key ID.</summary>
    public static VectorCel? FindCelById(VectorLayer layer, string keyId)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        return layer.Cels.FirstOrDefault(key => string.Equals(key.Id, keyId, StringComparison.Ordinal));
    }

    /// <summary>Finds a pose by its stable key ID.</summary>
    public static VectorPose? FindPoseById(VectorLayer layer, string keyId)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        return layer.Poses.FirstOrDefault(key => string.Equals(key.Id, keyId, StringComparison.Ordinal));
    }

    /// <summary>Adds or replaces a cel by stable ID and keeps the track ordered by frame.</summary>
    public static void SetCel(VectorLayer layer, VectorCel cel)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(cel);
        SetKey(layer.Cels, cel);
    }

    /// <summary>Adds or replaces a pose by stable ID and keeps the track ordered by frame.</summary>
    public static void SetPose(VectorLayer layer, VectorPose pose)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(pose);
        SetKey(layer.Poses, pose);
    }

    /// <summary>Removes a cel by stable key ID.</summary>
    public static bool RemoveCel(VectorLayer layer, string keyId)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        return layer.Cels.RemoveAll(key => string.Equals(key.Id, keyId, StringComparison.Ordinal)) != 0;
    }

    /// <summary>Removes a pose by stable key ID.</summary>
    public static bool RemovePose(VectorLayer layer, string keyId)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        return layer.Poses.RemoveAll(key => string.Equals(key.Id, keyId, StringComparison.Ordinal)) != 0;
    }

    private static void ValidateOrderedKeys<T>(List<T> keys, string path, Action<T, string> validate) where T : VectorFrameKey
    {
        HashSet<string> ids = new(StringComparer.Ordinal);
        int previousFrame = -1;
        for (int i = 0; i < keys.Count; i++)
        {
            T key = keys[i] ?? InvalidValue<T>($"{path}[{i}]", "Entry is required.");
            string keyPath = $"{path}[{i}]";
            RequireId(key.Id, $"{keyPath}.id");
            if (!ids.Add(key.Id))
            {
                Invalid($"{keyPath}.id", $"Duplicate key ID '{key.Id}' in track.");
            }

            if (key.Frame < 0 || key.Frame <= previousFrame)
            {
                Invalid($"{keyPath}.frame", "Frames must be non-negative and strictly increasing within a track.");
            }

            previousFrame = key.Frame;
            ValidateEase(key.Ease, $"{keyPath}.ease");
            validate(key, keyPath);
        }
    }

    private static void ValidateCel(VectorCel cel, string path)
    {
        int visualCount = (cel.Path is null ? 0 : 1) + (cel.Symbol is null ? 0 : 1) + (cel.Image is null ? 0 : 1);
        if (visualCount > 1)
        {
            Invalid(path, "A cel can contain at most one path, symbol, or image.");
        }

        if (cel.Path is not null)
        {
            RequireId(cel.Path, $"{path}.path");
            try
            {
                _ = VectorSvgImporter.ParsePath(cel.Path);
            }
            catch (FormatException exception)
            {
                Invalid($"{path}.path", $"Invalid SVG path: {exception.Message}");
            }
        }

        if (cel.Symbol is not null) { RequireId(cel.Symbol, $"{path}.symbol"); }
        if (cel.Image is not null) { RequireId(cel.Image, $"{path}.image"); }
        if (cel.Viseme is not null) { RequireId(cel.Viseme, $"{path}.viseme"); }
        ValidateColor(cel.Fill, $"{path}.fill");
        ValidateColor(cel.Stroke, $"{path}.stroke");
        if (!float.IsFinite(cel.StrokeWidth) || cel.StrokeWidth < 0)
        {
            Invalid($"{path}.strokeWidth", "Stroke width must be finite and non-negative.");
        }

        if ((cel.Gradient is null) != (cel.GradientEnd is null))
        {
            Invalid(path, "Gradient coordinates and end color must be supplied together.");
        }

        if (cel.Gradient is { } gradient)
        {
            if (gradient.Length != 4 || gradient.Any(value => !float.IsFinite(value)))
            {
                Invalid($"{path}.gradient", "Gradient must contain four finite endpoint coordinates.");
            }

            ValidateColor(cel.GradientEnd!, $"{path}.gradientEnd");
        }

        if (cel.Correspondence is { } correspondence && correspondence.Any(index => index < 0))
        {
            Invalid($"{path}.correspondence", "Correspondence indices must be non-negative.");
        }

        if (cel.Normalize < 0 || cel.Normalize == 1)
        {
            Invalid($"{path}.normalize", "Normalize must be zero or at least two samples.");
        }

        if (cel.Tween && cel.Path is null)
        {
            Invalid($"{path}.tween", "Only path cels can tween.");
        }
    }

    private static void ValidateTweenTargets(List<VectorCel> cels, string path)
    {
        for (int i = 0; i < cels.Count; i++)
        {
            VectorCel cel = cels[i];
            if (!cel.Tween) { continue; }
            if (i + 1 >= cels.Count || cels[i + 1].Path is null)
            {
                Invalid($"{path}[{i}].tween", "A tween needs a following path cel as its destination.");
            }
        }
    }

    private static void ValidatePose(VectorPose pose, string path)
    {
        if (!IsFinite(pose.X) || !IsFinite(pose.Y) || !IsFinite(pose.ScaleX) || !IsFinite(pose.ScaleY) ||
            !IsFinite(pose.PivotX) || !IsFinite(pose.PivotY) || !IsFinite(pose.Angle) ||
            !IsFinite(pose.Opacity) || pose.Opacity is < 0 or > 1)
        {
            Invalid(path, "Pose coordinates, scale, angle, and opacity must be finite; opacity must be in [0, 1].");
        }

        if (pose.Rotation is not ("shortest" or "cw" or "ccw" or "direct"))
        {
            Invalid($"{path}.rotation", "Rotation must be shortest, cw, ccw, or direct.");
        }

        if (pose.Controls is { } controls && (controls.Length != 4 || controls.Any(value => !IsFinite(value))))
        {
            Invalid($"{path}.controls", "Motion controls must contain four finite values.");
        }
    }

    private static void ValidateEase(float[]? ease, string path)
    {
        if (ease is null) { return; }
        if (ease.Length != 4 || ease.Any(value => !IsFinite(value)) ||
            ease[0] is < 0 or > 1 || ease[2] is < 0 or > 1)
        {
            Invalid(path, "Ease must contain finite cubic control points with x coordinates in [0, 1].");
        }
    }

    private static void ValidateColor(string? color, string path)
    {
        if (color == "none") { return; }
        if (color is null) { Invalid(path, "Color is required."); }
        if (color.Length != 7 || color[0] != '#' || !color.AsSpan(1).ToString().All(Uri.IsHexDigit))
        {
            Invalid(path, "Color must be 'none' or an sRGB #RRGGBB value.");
        }
    }

    private static void ValidateSymbolGraph(Dictionary<string, VectorArtwork> symbols)
    {
        const int maximumDepth = 64;
        Dictionary<string, int> heights = new(StringComparer.Ordinal);
        foreach (KeyValuePair<string, VectorArtwork> pair in symbols)
        {
            Visit(pair.Key, 0);
        }

        int Visit(string id, int depth)
        {
            if (depth > maximumDepth)
            {
                Invalid($"symbols[{id}]", "Artwork nesting exceeds 64 levels.");
            }
            if (heights.TryGetValue(id, out int height))
            {
                if (height < 0) { Invalid($"symbols[{id}]", $"Nested symbol cycle includes '{id}'."); }
                if (depth + height > maximumDepth) { Invalid($"symbols[{id}]", "Artwork nesting exceeds 64 levels."); }
                return height;
            }

            heights[id] = -1;
            foreach (VectorLayer layer in symbols[id].Layers)
            {
                foreach (VectorCel cel in layer.Cels)
                {
                    if (cel.Symbol is not string child) { continue; }
                    if (!symbols.ContainsKey(child))
                    {
                        Invalid($"symbols[{id}].layers[{layer.Id}]", $"Missing nested symbol '{child}'.");
                    }

                    height = Math.Max(height, 1 + Visit(child, depth + 1));
                }
            }

            heights[id] = height;
            return height;
        }
    }

    private static TKey? FindKeyAtFrame<TKey>(List<TKey> keys, int frame) where TKey : VectorFrameKey
    {
        int low = 0;
        int high = keys.Count - 1;
        int found = -1;
        while (low <= high)
        {
            int middle = low + ((high - low) >> 1);
            if (keys[middle].Frame <= frame)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found < 0 ? null : keys[found];
    }

    private static void SetKey<TKey>(List<TKey> keys, TKey replacement) where TKey : VectorFrameKey
    {
        RequireId(replacement.Id, nameof(replacement.Id));
        ArgumentOutOfRangeException.ThrowIfNegative(replacement.Frame);
        int existing = keys.FindIndex(key => string.Equals(key.Id, replacement.Id, StringComparison.Ordinal));
        for (int i = 0; i < keys.Count; i++)
        {
            if (i != existing && keys[i].Frame == replacement.Frame)
            {
                throw new ArgumentException($"A key already exists at frame {replacement.Frame}.", nameof(replacement));
            }
        }

        if (existing >= 0) { keys[existing] = replacement; }
        else { keys.Add(replacement); }
        keys.Sort(static (left, right) => left.Frame.CompareTo(right.Frame));
    }

    private static bool IsFinite(float value) => float.IsFinite(value);

    private static void RequireId(string? value, string path)
    {
        if (string.IsNullOrWhiteSpace(value)) { Invalid(path, "Value must be non-empty."); }
    }

    private static T InvalidValue<T>(string path, string message) => throw new ArgumentException($"{path}: {message}");
    [DoesNotReturn]
    private static void Invalid(string path, string message) => throw new ArgumentException($"{path}: {message}");
}
