namespace Aibou.Cinematics.Animation;

internal readonly record struct CameraClipDefinition(long Start, long Duration, CameraRig Rig, int Priority, SequenceClipTiming Timing, int Order);
