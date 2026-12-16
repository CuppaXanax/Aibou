namespace Aibou.Cinematics.Movie;

/// <summary>One independent job for sequential batch export.</summary>
public sealed record MovieExportJob(MovieExportOptions Options, IMovieSampleEvaluator Evaluator, Aibou.Audio.Mixing.AudioMixer AudioMixer);
