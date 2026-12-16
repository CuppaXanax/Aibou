namespace Aibou.Animation.MotionCapture;

/// <summary>Built-in humanoid bone and ARKit blend-shape name mapping for replay.</summary>
public sealed class MotionCaptureNameMap
{
    private static readonly string[] ArkitBlendShapes =
    [
        "BrowDownLeft", "BrowDownRight", "BrowInnerUp", "BrowOuterUpLeft", "BrowOuterUpRight",
        "CheekPuff", "CheekSquintLeft", "CheekSquintRight", "EyeBlinkLeft", "EyeBlinkRight",
        "EyeLookDownLeft", "EyeLookDownRight", "EyeLookInLeft", "EyeLookInRight", "EyeLookOutLeft",
        "EyeLookOutRight", "EyeLookUpLeft", "EyeLookUpRight", "EyeSquintLeft", "EyeSquintRight",
        "EyeWideLeft", "EyeWideRight", "JawForward", "JawLeft", "JawOpen", "JawRight",
        "MouthClose", "MouthDimpleLeft", "MouthDimpleRight", "MouthFrownLeft", "MouthFrownRight",
        "MouthFunnel", "MouthLeft", "MouthLowerDownLeft", "MouthLowerDownRight", "MouthPressLeft",
        "MouthPressRight", "MouthPucker", "MouthRight", "MouthRollLower", "MouthRollUpper",
        "MouthShrugLower", "MouthShrugUpper", "MouthSmileLeft", "MouthSmileRight", "MouthStretchLeft",
        "MouthStretchRight", "MouthUpperUpLeft", "MouthUpperUpRight", "NoseSneerLeft", "NoseSneerRight",
        "TongueOut"
    ];

    private readonly Dictionary<string, string> _boneNames;
    private readonly Dictionary<string, string> _channelNames;

    private MotionCaptureNameMap(
        Dictionary<string, string> boneNames,
        Dictionary<string, string> channelNames)
    {
        _boneNames = boneNames;
        _channelNames = channelNames;
    }

    /// <summary>Gets exact-name replay mapping without retargeting.</summary>
    public static MotionCaptureNameMap Identity { get; } = new(
        new Dictionary<string, string>(StringComparer.Ordinal),
        new Dictionary<string, string>(StringComparer.Ordinal));

    /// <summary>Gets common VMC, Mixamo and VRM humanoid aliases with ARKit expression channel names.</summary>
    public static MotionCaptureNameMap HumanoidWithArkit { get; } = CreateHumanoidWithArkit();

    internal string MapBoneName(string sourceName)
    {
        if (_boneNames.Count == 0)
        {
            return sourceName;
        }

        string normalized = StripNamespace(sourceName);
        return _boneNames.TryGetValue(normalized, out string? target) ? target : sourceName;
    }

    internal string MapChannelName(string sourceName) =>
        _channelNames.TryGetValue(sourceName, out string? target) ? target : sourceName;

    internal bool TryMapHumanoidBoneName(string? sourceName, out string targetName)
    {
        targetName = string.Empty;
        if (sourceName is null || _boneNames.Count == 0)
        {
            return false;
        }

        return _boneNames.TryGetValue(StripNamespace(sourceName), out targetName!);
    }

    private static MotionCaptureNameMap CreateHumanoidWithArkit()
    {
        var bones = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Add(bones, "Hips", "Pelvis", "J_Bip_C_Hips");
        Add(bones, "Spine", "J_Bip_C_Spine");
        Add(bones, "Chest", "J_Bip_C_Chest");
        Add(bones, "UpperChest", "J_Bip_C_UpperChest");
        Add(bones, "Neck", "J_Bip_C_Neck");
        Add(bones, "Head", "J_Bip_C_Head");
        Add(bones, "LeftEye", "J_Bip_L_Eye");
        Add(bones, "RightEye", "J_Bip_R_Eye");
        Add(bones, "Jaw", "J_Bip_C_Jaw");
        Add(bones, "LeftShoulder", "J_Bip_L_Shoulder", "mixamorig:LeftShoulder");
        Add(bones, "LeftUpperArm", "LeftArm", "J_Bip_L_UpperArm", "mixamorig:LeftArm");
        Add(bones, "LeftLowerArm", "LeftForeArm", "J_Bip_L_LowerArm", "mixamorig:LeftForeArm");
        Add(bones, "LeftHand", "J_Bip_L_Hand", "mixamorig:LeftHand");
        Add(bones, "RightShoulder", "J_Bip_R_Shoulder", "mixamorig:RightShoulder");
        Add(bones, "RightUpperArm", "RightArm", "J_Bip_R_UpperArm", "mixamorig:RightArm");
        Add(bones, "RightLowerArm", "RightForeArm", "J_Bip_R_LowerArm", "mixamorig:RightForeArm");
        Add(bones, "RightHand", "J_Bip_R_Hand", "mixamorig:RightHand");
        Add(bones, "LeftUpperLeg", "LeftUpLeg", "LeftThigh", "J_Bip_L_UpperLeg", "mixamorig:LeftUpLeg");
        Add(bones, "LeftLowerLeg", "LeftLeg", "J_Bip_L_LowerLeg", "mixamorig:LeftLeg");
        Add(bones, "LeftFoot", "J_Bip_L_Foot", "mixamorig:LeftFoot");
        Add(bones, "LeftToes", "LeftToeBase", "J_Bip_L_ToeBase", "mixamorig:LeftToeBase");
        Add(bones, "RightUpperLeg", "RightUpLeg", "RightThigh", "J_Bip_R_UpperLeg", "mixamorig:RightUpLeg");
        Add(bones, "RightLowerLeg", "RightLeg", "J_Bip_R_LowerLeg", "mixamorig:RightLeg");
        Add(bones, "RightFoot", "J_Bip_R_Foot", "mixamorig:RightFoot");
        Add(bones, "RightToes", "RightToeBase", "J_Bip_R_ToeBase", "mixamorig:RightToeBase");

        string[] fingerNames =
        [
            "ThumbProximal", "ThumbIntermediate", "ThumbDistal",
            "IndexProximal", "IndexIntermediate", "IndexDistal",
            "MiddleProximal", "MiddleIntermediate", "MiddleDistal",
            "RingProximal", "RingIntermediate", "RingDistal",
            "LittleProximal", "LittleIntermediate", "LittleDistal"
        ];
        string[] sides = ["Left", "Right"];
        foreach (string side in sides)
        {
            string vrmSide = side == "Left" ? "L" : "R";
            foreach (string finger in fingerNames)
            {
                string target = side + finger;
                string mixamo = side + finger;
                string vrm = $"J_Bip_{vrmSide}_{finger}";
                Add(bones, target, vrm, "mixamorig:" + mixamo);
            }
        }

        var channels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string shape in ArkitBlendShapes)
        {
            channels.Add(shape, "ARKit." + shape);
        }

        return new MotionCaptureNameMap(bones, channels);
    }

    private static void Add(Dictionary<string, string> map, string target, params string[] aliases)
    {
        map[target] = target;
        foreach (string alias in aliases)
        {
            map[StripNamespace(alias)] = target;
        }
    }

    private static string StripNamespace(string sourceName)
    {
        int separator = sourceName.LastIndexOf(':', StringComparison.Ordinal);
        string name = separator >= 0 ? sourceName[(separator + 1)..] : sourceName;
        if (name.StartsWith("J_Bip_", StringComparison.Ordinal))
        {
            name = name[6..];
            if (name.StartsWith("L_", StringComparison.Ordinal))
            {
                return "Left" + name[2..];
            }

            if (name.StartsWith("R_", StringComparison.Ordinal))
            {
                return "Right" + name[2..];
            }

            if (name.StartsWith("C_", StringComparison.Ordinal))
            {
                return name[2..];
            }
        }

        return name;
    }
}
