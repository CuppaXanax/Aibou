using Aibou.Animation.Curves;

namespace Aibou.Cinematics.Animation;

internal readonly record struct TimelineSequenceClip(
    long Start,
    long End,
    AnimationTimeline Timeline,
    SequenceTrackBinding[] Tracks,
    SequenceClipTiming Timing,
    int Priority,
    string Order);
