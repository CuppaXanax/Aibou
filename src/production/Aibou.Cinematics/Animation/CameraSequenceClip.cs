namespace Aibou.Cinematics.Animation;

internal readonly record struct CameraSequenceClip(long Start, long End, CameraRig Rig, int Priority, string Order);
