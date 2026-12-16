using System.Net;
using System.Net.Sockets;
using AntennaLive.Integrations.X32;

namespace AntennaLive.X32Simulator;

/// <summary>
/// Fausse console X32 (X32-05) : identité, faders, touches ON et liaisons stéréo des 32 tranches, abonnements `/xremote` de 10 s.
/// Une modification est envoyée aux abonnés, sauf à celui qui l'a demandée.
/// </summary>
public sealed class X32SimulatorServer : IAsyncDisposable
{
    public const int ChannelCount = 32;
    public static readonly TimeSpan SubscriptionLifetime = TimeSpan.FromSeconds(10);

    private readonly TimeProvider clock;
    private readonly Socket socket;
    private readonly CancellationTokenSource stop = new();
    private readonly Task receiving;
    private readonly Lock gate = new();
    private readonly Dictionary<IPEndPoint, long> subscribers = [];
    private readonly float[] faders = new float[ChannelCount];
    private readonly int[] switches = new int[ChannelCount];
    private readonly int[] links = new int[ChannelCount / 2];
    private bool online = true;

    public X32SimulatorServer(IPEndPoint local, TimeProvider clock)
    {
        this.clock = clock;
        socket = OscSocket.Open(local);
        EndPoint = (IPEndPoint)socket.LocalEndPoint!;
        receiving = ReceiveAsync(stop.Token);
    }

    public IPEndPoint EndPoint { get; }

    /// <summary>Faux : la console est muette et oublie ses abonnés, comme après une coupure de courant.</summary>
    public bool Online
    {
        get { lock (gate) return online; }
        set
        {
            lock (gate)
            {
                online = value;
                if (!value)
                    subscribers.Clear();
            }
        }
    }

    public int SubscriberCount
    {
        get
        {
            lock (gate)
            {
                DropExpired();
                return subscribers.Count;
            }
        }
    }

    public float Fader(int channel) { lock (gate) return faders[Index(channel)]; }

    public bool IsOn(int channel) { lock (gate) return switches[Index(channel)] != 0; }

    public void SetFader(int channel, float value)
    {
        if (value is not (>= 0 and <= 1))
            throw new ArgumentOutOfRangeException(nameof(value));
        Change(X32Parameter.Fader, channel, value, null);
    }

    public void SetOn(int channel, bool value) => Change(X32Parameter.On, channel, value ? 1 : 0, null);

    public bool IsLinked(int channel) { lock (gate) return links[Index(channel) / 2] != 0; }

    /// <summary>Lie ou délie la paire impaire/paire qui contient cette tranche. Un geste sur l'une vaut ensuite pour les deux.</summary>
    public void SetLinked(int channel, bool value) => Change(X32Parameter.Link, Index(channel) / 2 * 2 + 1, value ? 1 : 0, null);

    private static int Index(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(channel, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, ChannelCount);
        return channel - 1;
    }

    private void Change(X32Parameter parameter, int channel, object value, IPEndPoint? author)
    {
        IPEndPoint[] targets;
        int[] channels = [channel];
        lock (gate)
        {
            if (parameter != X32Parameter.Link && links[Index(channel) / 2] != 0)
                channels = [channel, (Index(channel) ^ 1) + 1];
            foreach (int index in channels.Select(Index))
            {
                if (value is float level)
                    faders[index] = level;
                else if (parameter == X32Parameter.On)
                    switches[index] = (int)value;
                else
                    links[index / 2] = (int)value;
            }
            DropExpired();
            targets = [.. subscribers.Keys.Where(subscriber => !subscriber.Equals(author))];
        }
        foreach (int changed in channels)
        {
            var message = new OscMessage(X32ChannelValue.Address(parameter, changed), value);
            foreach (var target in targets)
                Send(message, target);
        }
    }

    private void DropExpired()
    {
        foreach (var (subscriber, since) in subscribers.ToArray())
        {
            if (clock.GetElapsedTime(since) >= SubscriptionLifetime)
                subscribers.Remove(subscriber);
        }
    }

    private async Task ReceiveAsync(CancellationToken token)
    {
        var buffer = new byte[4096];
        var any = new IPEndPoint(IPAddress.Any, 0);
        while (true)
        {
            try
            {
                var received = await socket.ReceiveFromAsync(buffer, SocketFlags.None, any, token).ConfigureAwait(false);
                if (Online && OscMessage.TryParse(buffer.AsSpan(0, received.ReceivedBytes), out var message))
                    Handle(message, (IPEndPoint)received.RemoteEndPoint);
            }
            catch (SocketException)
            {
                await Task.Delay(100, token).ConfigureAwait(false);
            }
        }
    }

    private void Handle(OscMessage message, IPEndPoint sender)
    {
        switch (message.Address)
        {
            case "/info":
                Send(new OscMessage("/info", "V2.07", "osc-server", "X32", "4.06"), sender);
                return;
            case "/status":
                Send(new OscMessage("/status", "active", EndPoint.Address.ToString(), "X32-Simulator"), sender);
                return;
            case "/xremote":
                lock (gate)
                    subscribers[sender] = clock.GetTimestamp();
                return;
        }

        if (!X32ChannelValue.TryParseAddress(message.Address, out var parameter, out int channel))
            return;

        int index = channel - 1;
        switch (message.Arguments)
        {
            case []: // Sans argument, le message demande la valeur.
                object current;
                lock (gate)
                {
                    current = parameter switch
                    {
                        X32Parameter.Fader => (object)faders[index],
                        X32Parameter.On => switches[index],
                        _ => links[index / 2]
                    };
                }
                Send(new OscMessage(message.Address, current), sender);
                break;
            case [float level] when parameter == X32Parameter.Fader && level is >= 0 and <= 1:
                Change(parameter, channel, level, sender);
                break;
            case [int value] when parameter != X32Parameter.Fader && value is 0 or 1:
                Change(parameter, channel, value, sender);
                break;
        }
    }

    private void Send(OscMessage message, IPEndPoint target)
    {
        try
        {
            socket.SendTo(message.ToBytes(), target);
        }
        catch (SocketException) { } // Abonné injoignable : son abonnement expirera.
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        await receiving.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        socket.Dispose();
        stop.Dispose();
    }
}
