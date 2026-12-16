using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace AntennaLive.Integrations.X32;

/// <summary>
/// Liaison OSC avec la X32 (X32-01) : recherche, preuve de vie, abonnement `/xremote` et reconnexion sans limite d'essais.
/// Une fois la console connue, les paquets de toute autre adresse sont ignorés.
/// </summary>
public sealed class X32Client : IX32Console
{
    public const int Port = 10023;

    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(100);
    /// <summary>Délai avant de redemander les valeurs restées sans réponse.</summary>
    private static readonly TimeSpan QueryInterval = TimeSpan.FromSeconds(1);
    private static readonly byte[] Info = new OscMessage("/info").ToBytes();
    private static readonly byte[] XRemote = new OscMessage("/xremote").ToBytes();

    private readonly TimeProvider clock;
    private readonly int port;
    private readonly Func<IReadOnlyList<IPEndPoint>> discoveryTargets;
    private readonly Lock gate = new();
    private X32ConsoleState state = new(X32Status.Disabled);

    public X32Client(TimeProvider clock) : this(clock, Port, BroadcastTargets) { }

    internal X32Client(TimeProvider clock, int port, Func<IReadOnlyList<IPEndPoint>> discoveryTargets)
    {
        this.clock = clock;
        this.port = port;
        this.discoveryTargets = discoveryTargets;
    }

    public X32ConsoleState State => Volatile.Read(ref state);

    public event Action? StateChanged;
    public event Action? Synchronizing;
    public event Action<X32ChannelValue>? ValueReceived;

    public async Task RunAsync(IPAddress? address, CancellationToken token)
    {
        Publish(new X32ConsoleState(X32Status.Searching));
        try
        {
            var configured = address is null ? null : new IPEndPoint(address, port);
            bool local = (configured is null ? discoveryTargets() : [configured]) is { Count: > 0 } targets &&
                targets.All(target => IPAddress.IsLoopback(target.Address));
            using var socket = OscSocket.Open(new IPEndPoint(local ? IPAddress.Loopback : IPAddress.Any, 0));
            socket.EnableBroadcast = true;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
            var session = new Session(configured, new X32LinkState(Elapsed));
            Task[] loops = [SendAsync(socket, session, stop.Token), ReceiveAsync(socket, session, stop.Token)];
            try
            {
                await (await Task.WhenAny(loops).ConfigureAwait(false)).ConfigureAwait(false);
            }
            finally
            {
                await stop.CancelAsync().ConfigureAwait(false);
                await Task.WhenAll(loops).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
        finally
        {
            Publish(new X32ConsoleState(token.IsCancellationRequested ? X32Status.Disabled : X32Status.Offline));
        }
    }

    private sealed class Session(IPEndPoint? configured, X32LinkState link)
    {
        public IPEndPoint? Configured { get; } = configured;
        public X32LinkState Link => link;
        public IPEndPoint? Console { get; set; } = configured;
        public string? Model { get; set; }
        public string? Firmware { get; set; }
        public HashSet<(X32Parameter Parameter, int Channel)> Unanswered { get; } = [];
        public TimeSpan NextQuery { get; set; }
        public X32ConsoleState Snapshot => new(link.Status, Console, Model, Firmware);
    }

    private TimeSpan Elapsed => clock.GetElapsedTime(0);

    private async Task SendAsync(Socket socket, Session session, CancellationToken token)
    {
        while (true)
        {
            X32LinkActions actions;
            IPEndPoint? console;
            bool changed;
            (X32Parameter Parameter, int Channel)[] queries = [];
            lock (gate)
            {
                actions = session.Link.Advance(Elapsed);
                if (session.Link.Status == X32Status.Offline && session.Configured is null)
                    session.Console = null; // L'adresse a pu changer : nouvelle recherche.
                console = session.Console;
                if (session.Link.Status == X32Status.Connected && session.Unanswered.Count > 0 && Elapsed >= session.NextQuery)
                {
                    queries = [.. session.Unanswered];
                    session.NextQuery = Elapsed + QueryInterval;
                }
                changed = SetState(session.Snapshot);
            }
            if (changed)
                StateChanged?.Invoke();

            if (actions.HasFlag(X32LinkActions.Poll))
            {
                foreach (var target in console is null ? discoveryTargets() : [console])
                    await TrySendAsync(socket, Info, target, token).ConfigureAwait(false);
            }
            if (actions.HasFlag(X32LinkActions.Renew) && console is not null)
                await TrySendAsync(socket, XRemote, console, token).ConfigureAwait(false);
            // Après l'abonnement : un geste fait entre les deux n'est pas perdu.
            if (console is not null)
            {
                foreach (var (parameter, channel) in queries)
                    await TrySendAsync(socket, new OscMessage(X32ChannelValue.Address(parameter, channel)).ToBytes(), console, token)
                        .ConfigureAwait(false);
            }

            await Task.Delay(Tick, token).ConfigureAwait(false);
        }
    }

    private static async Task TrySendAsync(Socket socket, byte[] packet, IPEndPoint target, CancellationToken token)
    {
        try
        {
            await socket.SendToAsync(packet, SocketFlags.None, target, token).ConfigureAwait(false);
        }
        catch (SocketException) { } // Réseau absent : le délai sans réponse fait passer hors ligne.
    }

    private async Task ReceiveAsync(Socket socket, Session session, CancellationToken token)
    {
        var buffer = new byte[4096];
        var any = new IPEndPoint(IPAddress.Any, 0);
        while (true)
        {
            SocketReceiveFromResult received;
            try
            {
                received = await socket.ReceiveFromAsync(buffer, SocketFlags.None, any, token).ConfigureAwait(false);
            }
            catch (SocketException)
            {
                await Task.Delay(Tick, token).ConfigureAwait(false);
                continue;
            }
            if (!OscMessage.TryParse(buffer.AsSpan(0, received.ReceivedBytes), out var message))
                continue;

            bool changed;
            bool connected;
            bool read = X32ChannelValue.TryRead(message, out var value);
            lock (gate)
            {
                var sender = (IPEndPoint)received.RemoteEndPoint;
                if (session.Console is { } console && !console.Equals(sender))
                    continue;
                // Réponse de la console : version du serveur, nom du serveur, modèle, firmware.
                bool identified = message.Address == "/info" && message.Arguments is [string, string, string, string];
                if (!identified && session.Link.Status != X32Status.Connected)
                    continue;
                if (identified)
                {
                    session.Console = sender;
                    session.Model = (string)message.Arguments[2];
                    session.Firmware = (string)message.Arguments[3];
                }
                connected = session.Link.Status != X32Status.Connected;
                if (connected)
                {
                    session.Unanswered.UnionWith(X32ChannelValue.All);
                    session.NextQuery = Elapsed;
                }
                if (read)
                    session.Unanswered.Remove((value.Parameter, value.Channel));
                session.Link.Heard(Elapsed);
                changed = SetState(session.Snapshot);
            }
            if (connected)
                Synchronizing?.Invoke();
            if (changed)
                StateChanged?.Invoke();
            if (read)
                ValueReceived?.Invoke(value);
        }
    }

    private void Publish(X32ConsoleState value)
    {
        bool changed;
        lock (gate)
            changed = SetState(value);
        if (changed)
            StateChanged?.Invoke();
    }

    /// <summary>À appeler sous <see cref="gate"/>, pour que les deux boucles publient dans l'ordre.</summary>
    private bool SetState(X32ConsoleState value)
    {
        if (state == value)
            return false;
        Volatile.Write(ref state, value);
        return true;
    }

    /// <summary>Adresse de diffusion de chaque carte active : 255.255.255.255 ne part que par une seule d'entre elles.</summary>
    private static IReadOnlyList<IPEndPoint> BroadcastTargets()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces()
                .Where(card => card.OperationalStatus == OperationalStatus.Up &&
                    card.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(card => card.GetIPProperties().UnicastAddresses)
                .Where(unicast => unicast.Address.AddressFamily == AddressFamily.InterNetwork && unicast.PrefixLength is > 0 and < 31)
                .Select(unicast => new IPEndPoint(Broadcast(unicast.Address, unicast.PrefixLength), Port))
                .Distinct()];
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    internal static IPAddress Broadcast(IPAddress address, int prefixLength)
    {
        byte[] bytes = address.GetAddressBytes();
        for (int bit = prefixLength; bit < 32; bit++)
            bytes[bit / 8] |= (byte)(0x80 >> bit % 8);
        return new IPAddress(bytes);
    }
}
