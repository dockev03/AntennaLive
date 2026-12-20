namespace AntennaLive.Core;

public sealed record AudioAnalysis(double? LoudnessLufs, long DurationTicks, long LeadingSilenceTicks,
    long TrailingSilenceTicks, byte[] Waveform, double? PeakDbfs = null, int? Bpm = null);
