namespace AntennaLive.Core;

/// <param name="Beats">Grille de temps et fiabilité (AUD-17), absente sans pulsation nette.</param>
public sealed record AudioAnalysis(double? LoudnessLufs, long DurationTicks, long LeadingSilenceTicks,
    long TrailingSilenceTicks, byte[] Waveform, double? PeakDbfs = null, int? Bpm = null, BeatAnalysis? Beats = null);
