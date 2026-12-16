using Aibou.Animation.Curves;

namespace Aibou.Cinematics.Animation;

internal readonly record struct TimelineClipDefinition(
    long Start,
    long Duration,
    AnimationTimeline Timeline,
    SequenceTrackBinding[] Tracks,
    SequenceClipTiming Timing,
    int Priority,
    int Order);

