using System.Globalization;
using System.Net;
using System.Net.Sockets;
using AntennaLive.Integrations.X32;

namespace AntennaLive.X32Simulator;

/// <summary>
/// Fausse console X32 (X32-05) : identité, faders et touches ON des 32 tranches, abonnements `/xremote` de 10 s.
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
        Change(Index(channel), value, null);
    }

    public void SetOn(int channel, bool value) => Change(Index(channel), value ? 1 : 0, null);

    private static int Index(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(channel, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, ChannelCount);
        return channel - 1;
    }

    private void Change(int index, object value, IPEndPoint? author)
    {
        IPEndPoint[] targets;
        lock (gate)
        {
            if (value is float level)
                faders[index] = level;
            else
                switches[index] = (int)value;
            DropExpired();
            targets = [.. subscribers.Keys.Where(subscriber => !subscriber.Equals(author))];
        }
        var message = new OscMessage(Address(index, value is float), value);
        foreach (var target in targets)
            Send(message, target);
    }

    private static string Address(int index, bool fader) =>
        string.Create(CultureInfo.InvariantCulture, $"/ch/{index + 1:00}/mix/{(fader ? "fader" : "on")}");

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

        string[] parts = message.Address.Split('/');
        if (parts is not ["", "ch", { Length: 2 } number, "mix", "fader" or "on"] ||
            !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int channel) ||
            channel is < 1 or > ChannelCount)
            return;

        int index = channel - 1;
        bool fader = parts[4] == "fader";
        switch (message.Arguments)
        {
            case []: // Sans argument, le message demande la valeur.
                object current;
                lock (gate)
                    current = fader ? (object)faders[index] : switches[index];
                Send(new OscMessage(message.Address, current), sender);
                break;
            case [float level] when fader && level is >= 0 and <= 1:
                Change(index, level, sender);
                break;
            case [int value] when !fader && value is 0 or 1:
                Change(index, value, sender);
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
