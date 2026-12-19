using System.Collections.ObjectModel;
using Aibou.Content.Assets;

namespace Aibou.Animation.Humanoid;

/// <summary>
/// Case-insensitive role bindings shared by retargeting and rig generation. In addition to
/// <see cref="HumanoidBone"/>, supports Root, VRM fingers/eyes/jaw, FrontLeftPaw, FrontRightPaw,
/// BackLeftPaw, BackRightPaw, Tail1...TailN and arbitrary user roles such as Turret.
/// </summary>
public sealed class SkeletonRoleProfile
{
    private static readonly Dictionary<string, string> ExtraRoles = BuildExtraRoles();

    private SkeletonRoleProfile(AibouSkeleton skeleton, SkeletonProfileKind kind,
        Dictionary<string, int> roles, List<string> diagnostics)
    {
        Skeleton = skeleton;
        Kind = kind;
        Roles = new ReadOnlyDictionary<string, int>(roles);
        Diagnostics = diagnostics.AsReadOnly();
        HumanoidMap = new HumanoidAvatarMap();
        foreach (HumanoidBone bone in Enum.GetValues<HumanoidBone>())
        {
            if (roles.TryGetValue(bone.ToString(), out int index))
            {
                HumanoidMap.SetBone(bone, index);
            }
        }

        Bind = new BindHierarchy(skeleton);
        HumanoidMap.CaptureBindPose(skeleton, Bind);
        foreach ((string role, int tip) in roles)
        {
            if (kind == SkeletonProfileKind.Custom && role.EndsWith("Tip", StringComparison.OrdinalIgnoreCase))
            {
                CheckChain(role[..^3] + "Upper", role[..^3] + "Lower", tip);
            }
            else if (kind != SkeletonProfileKind.Custom && role.EndsWith("Hand", StringComparison.OrdinalIgnoreCase))
            {
                CheckChain(role[..^4] + "UpperArm", role[..^4] + "LowerArm", tip);
            }
            else if (kind != SkeletonProfileKind.Custom && (role.EndsWith("Foot", StringComparison.OrdinalIgnoreCase) ||
                role.EndsWith("Paw", StringComparison.OrdinalIgnoreCase)))
            {
                string prefix = role[..^(role.EndsWith("Paw", StringComparison.OrdinalIgnoreCase) ? 3 : 4)];
                CheckChain(prefix + "UpperLeg", prefix + "LowerLeg", tip);
            }
        }

        void CheckChain(string upper, string lower, int tip)
        {
            if (roles.TryGetValue(upper, out int a) && roles.TryGetValue(lower, out int b) &&
                (!IsAncestor(a, b) || !IsAncestor(b, tip)))
            {
                diagnostics.Add($"Disconnected chain '{upper}' → '{lower}' → joint {tip}.");
            }
        }
    }

    private bool IsAncestor(int ancestor, int child)
    {
        for (int i = Skeleton.Joints[child].ParentIndex; i >= 0; i = Skeleton.Joints[i].ParentIndex)
        {
            if (i == ancestor)
            {
                return true;
            }
        }

        return false;
    }

    internal BindHierarchy Bind { get; }

    /// <summary>Gets the profile's skeleton. Joint order and rest transforms must remain unchanged.</summary>
    public AibouSkeleton Skeleton { get; }

    /// <summary>Gets the resolved naming convention.</summary>
    public SkeletonProfileKind Kind { get; }

    /// <summary>Gets case-insensitive role-to-joint bindings; absent roles are omitted.</summary>
    public IReadOnlyDictionary<string, int> Roles { get; }

    /// <summary>Gets mapping conflicts and missing required roles. Partial profiles remain usable.</summary>
    public IReadOnlyList<string> Diagnostics { get; }

    /// <summary>Gets the legacy humanoid subset with its captured bind pose.</summary>
    public HumanoidAvatarMap HumanoidMap { get; }

    /// <summary>
    /// Resolves roles in priority order: overrides (−1 suppresses a role), humanoid metadata,
    /// then exported names. Custom overrides define the entire custom role set. Duplicate
    /// candidates at the same priority keep the first. Invalid parent chains are rejected.
    /// </summary>
    public static SkeletonRoleProfile Build(AibouSkeleton skeleton, SkeletonProfileKind kind = SkeletonProfileKind.Auto,
        IReadOnlyDictionary<string, int>? overrides = null)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        SkeletonJoint[] joints = skeleton.Joints;
        var diagnostics = new List<string>();
        var roles = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var claimed = new Dictionary<int, string>();
        var suppressed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new string[joints.Length];
        for (int i = 0; i < joints.Length; i++)
        {
            string name = joints[i].Name ?? string.Empty;
            names[i] = name[(name.AsSpan().LastIndexOfAny(':', '|') + 1)..].Trim();
        }

        if (kind == SkeletonProfileKind.Auto)
        {
            kind = Detect(joints, names);
        }

        bool extendedSpine = names.Contains("spine_05", StringComparer.OrdinalIgnoreCase);
        bool unityThumbs = kind == SkeletonProfileKind.UnityHumanoid ||
            joints.Any(joint => joint.HumanoidBoneName?.EndsWith("ThumbIntermediate", StringComparison.OrdinalIgnoreCase) == true);
        if (overrides is not null)
        {
            foreach ((string role, int index) in overrides)
            {
                if (string.IsNullOrWhiteSpace(role) || index < -1 || index >= joints.Length)
                {
                    diagnostics.Add($"Invalid role override '{role}' at joint {index}.");
                    continue;
                }

                if (index == -1)
                {
                    suppressed.Add(role);
                    continue;
                }

                Bind(role, index);
            }
        }

        if (kind != SkeletonProfileKind.Custom || overrides is null)
        {
            for (int i = 0; i < joints.Length; i++)
            {
                if (joints[i].PrimaryJointIndex < 0 && joints[i].HumanoidBoneName is { Length: > 0 } metadata && !claimed.ContainsKey(i))
                {
                    string? role = kind == SkeletonProfileKind.Custom ? metadata : Canonical(metadata, unityThumbs);
                    if (role is not null)
                    {
                        Bind(role, i);
                    }
                }
            }

            for (int i = 0; i < joints.Length; i++)
            {
                if (joints[i].PrimaryJointIndex >= 0 || claimed.ContainsKey(i) || names[i].Length == 0)
                {
                    continue;
                }

                string? role = Resolve(names[i], kind, extendedSpine, unityThumbs);
                if (role is not null)
                {
                    Bind(role, i);
                }
            }
        }

        string[] required = kind switch
        {
            SkeletonProfileKind.Custom => [],
            SkeletonProfileKind.Quadruped => ["FrontLeftPaw", "FrontRightPaw", "BackLeftPaw", "BackRightPaw"],
            _ => ["Hips", "Spine", "Head", "LeftUpperArm", "LeftLowerArm", "LeftHand", "RightUpperArm",
                "RightLowerArm", "RightHand", "LeftUpperLeg", "LeftLowerLeg", "LeftFoot",
                "RightUpperLeg", "RightLowerLeg", "RightFoot"],
        };
        foreach (string role in required)
        {
            if (!roles.ContainsKey(role))
            {
                diagnostics.Add($"Missing role '{role}'.");
            }
        }

        if (roles.Count == 0)
        {
            diagnostics.Add("No skeleton roles resolved.");
        }

        return new SkeletonRoleProfile(skeleton, kind, roles, diagnostics);

        void Bind(string role, int index)
        {
            if (suppressed.Contains(role))
            {
                return;
            }

            if (roles.TryGetValue(role, out int previous))
            {
                diagnostics.Add($"Duplicate role '{role}': kept joint {previous}, skipped joint {index}.");
            }
            else if (claimed.TryGetValue(index, out string? other))
            {
                diagnostics.Add($"Joint {index} already bound to '{other}'; skipped '{role}'.");
            }
            else
            {
                roles.Add(role, index);
                claimed.Add(index, role);
            }
        }
    }

    private static SkeletonProfileKind Detect(SkeletonJoint[] joints, string[] names)
    {
        if (names.Any(name => LegRole(Key(name)) is not null))
        {
            return SkeletonProfileKind.Quadruped;
        }

        if (names.Any(name => name.StartsWith("FACIAL_", StringComparison.OrdinalIgnoreCase)))
        {
            return SkeletonProfileKind.MetaHuman;
        }

        if (names.Contains("spine_01", StringComparer.OrdinalIgnoreCase) ||
            names.Contains("thigh_l", StringComparer.OrdinalIgnoreCase) ||
            names.Contains("clavicle_l", StringComparer.OrdinalIgnoreCase))
        {
            return SkeletonProfileKind.UnrealMannequin;
        }

        return joints.Any(joint => !string.IsNullOrWhiteSpace(joint.HumanoidBoneName)) ||
            names.Any(name => name.EndsWith("ThumbMetacarpal", StringComparison.OrdinalIgnoreCase))
            ? SkeletonProfileKind.Vrm : SkeletonProfileKind.UnityHumanoid;
    }

    private static string? Resolve(string name, SkeletonProfileKind kind, bool extendedSpine, bool unityThumbs)
    {
        if (kind == SkeletonProfileKind.Custom)
        {
            return name;
        }

        string key = Key(name);
        if (kind == SkeletonProfileKind.Quadruped)
        {
            if (LegRole(key) is { } leg)
            {
                return leg;
            }

            if (key is "SPINE1" or "SPINE01" or "SPINE2" or "SPINE02" or "SPINE3" or "SPINE03")
            {
                return key[^1] switch { '1' => "Spine", '2' => "SpineMid", _ => "SpineUpper" };
            }

            if (key.StartsWith("TAIL", StringComparison.Ordinal) && int.TryParse(key.AsSpan(4), out int number))
            {
                return $"Tail{number}";
            }

            if (key is "TAIL" or "TAILBASE" or "TAILMID" or "TAILTIP")
            {
                return key switch { "TAILMID" => "Tail2", "TAILTIP" => "Tail3", _ => "Tail1" };
            }
        }

        if (kind is SkeletonProfileKind.UnrealMannequin or SkeletonProfileKind.MetaHuman or SkeletonProfileKind.Quadruped)
        {
            if (extendedSpine && key is "SPINE02" or "SPINE03" or "SPINE04" or "SPINE05")
            {
                return key switch { "SPINE02" => "SpineLower", "SPINE03" => "Chest", "SPINE04" => "SpineUpper", _ => "UpperChest" };
            }

            if (HumanoidAvatarMap.TryMapUnrealMannequinBone(name, out HumanoidBone unreal))
            {
                return unreal.ToString();
            }
        }

        return Canonical(name, unityThumbs) ??
            (HumanoidAvatarMap.TryMapMixamoBone(name, out HumanoidBone mixamo) ? mixamo.ToString() : null);
    }

    private static string? Canonical(string name, bool unityThumbs)
    {
        string key = Key(name);
        if (unityThumbs && key.EndsWith("THUMBPROXIMAL", StringComparison.Ordinal))
        {
            key = key[..^8] + "METACARPAL";
        }

        return ExtraRoles.TryGetValue(key, out string? role) ? role :
            HumanoidAvatarMap.TryMapUnityHumanoidBone(key, out HumanoidBone bone) ? bone.ToString() : null;
    }

    private static string Key(string name) => name.Replace("_", string.Empty, StringComparison.Ordinal)
        .Replace(" ", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal)
        .Replace(".", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

    private static string? LegRole(string key)
    {
        foreach (string part in LegParts)
        {
            int index = key.IndexOf(part, StringComparison.Ordinal);
            if (index < 0)
            {
                continue;
            }

            string? prefix = key.Remove(index, part.Length) switch
            {
                "FL" or "FRONTLEFT" or "LEFTFRONT" or "FRONTL" => "FrontLeft",
                "FR" or "FRONTRIGHT" or "RIGHTFRONT" or "FRONTR" => "FrontRight",
                "BL" or "HL" or "BACKLEFT" or "LEFTBACK" or "BACKL" or "HINDLEFT" or "LEFTHIND" or "HINDL" => "BackLeft",
                "BR" or "HR" or "BACKRIGHT" or "RIGHTBACK" or "BACKR" or "HINDRIGHT" or "RIGHTHIND" or "HINDR" => "BackRight",
                _ => null,
            };
            if (prefix is not null)
            {
                return prefix + (part switch
                {
                    "UPPER" or "UPPERLEG" or "THIGH" => "UpperLeg",
                    "LOWER" or "LOWERLEG" or "SHIN" => "LowerLeg",
                    _ => "Paw",
                });
            }
        }

        return null;
    }

    private static readonly string[] LegParts = ["PAW", "FOOT", "UPPERLEG", "LOWERLEG", "UPPER", "LOWER", "THIGH", "SHIN"];

    private static Dictionary<string, string> BuildExtraRoles()
    {
        var roles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Root"] = "Root",
            ["Jaw"] = "Jaw",
            ["Neck02"] = "UpperNeck",
        };
        foreach (string side in new[] { "Left", "Right" })
        {
            char suffix = side[0];
            roles[side + "Eye"] = side + "Eye";
            roles["Eye" + suffix] = side + "Eye";
            roles[side + "ThumbIntermediate"] = side + "ThumbProximal";
            foreach (string finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
            {
                string[] segments = finger == "Thumb"
                    ? ["Metacarpal", "Proximal", "Distal"] : ["Proximal", "Intermediate", "Distal"];
                for (int i = 0; i < segments.Length; i++)
                {
                    string role = side + finger + segments[i];
                    roles[role] = role;
                    string unreal = finger == "Little" ? "Pinky" : finger;
                    roles[$"{unreal}0{i + 1}{suffix}"] = role;
                }
            }
        }

        return roles;
    }
}
