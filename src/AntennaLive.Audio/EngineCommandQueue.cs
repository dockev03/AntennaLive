namespace AntennaLive.Audio;

internal enum CommandKind { Load, Play, Pause, Stop, Unload, StartNext, PlayPreview, FadeStop, ReplaceWithFade }

internal readonly record struct EngineCommand(CommandKind Kind, DecodedTrack? Track = null, long Frames = 0);

// Producers serialize on the control side. The single consumer never takes
// that lock and only processes the batch present at the start of the callback.
internal sealed class EngineCommandQueue
{
    private readonly EngineCommand[] commands = new EngineCommand[64];
    private int head;
    private int tail;

    public int Pending => unchecked(Volatile.Read(ref tail) - head);

    public bool TryEnqueue(EngineCommand command)
    {
        if (unchecked(tail - Volatile.Read(ref head)) == commands.Length)
            return false;

        commands[(int)((uint)tail % commands.Length)] = command;
        Volatile.Write(ref tail, unchecked(tail + 1));
        return true;
    }

    public EngineCommand Dequeue()
    {
        int index = (int)((uint)head % commands.Length);
        var command = commands[index];
        commands[index] = default;
        Volatile.Write(ref head, unchecked(head + 1));
        return command;
    }
}
