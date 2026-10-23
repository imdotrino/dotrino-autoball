using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Autoball.Sim;

// Servidor autoritativo de una partida 1 contra 1. Corre la simulación a 60 ticks por segundo
// y manda una foto del estado a cada jugador en cada tick.
//
//   autoball-server [--port 7777] [--idle-exit s] [--lag ms] [--jitter ms] [--loss pct]
//
// --idle-exit: sale (código 0) tras s segundos sin jugadores. En la nube, quien lo lanza apaga la
// máquina cuando el proceso termina.
// --lag/--jitter/--loss simulan una red mala (por sentido), para probar la predicción en local.

var opts = Options.Parse(args);
var server = new MatchServer(opts);
Console.CancelKeyPress += (_, e) => { e.Cancel = true; server.Stop(); };
server.Run();

sealed class Options
{
    public int Port = 7777;
    public int IdleExitSec;
    public int LagMs;
    public int JitterMs;
    public double LossPct;

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"missing value for {args[i]}");
            switch (args[i])
            {
                case "--port": o.Port = int.Parse(next()); break;
                case "--idle-exit": o.IdleExitSec = int.Parse(next()); break;
                case "--lag": o.LagMs = int.Parse(next()); break;
                case "--jitter": o.JitterMs = int.Parse(next()); break;
                case "--loss": o.LossPct = double.Parse(next(), System.Globalization.CultureInfo.InvariantCulture); break;
                default: throw new ArgumentException($"unknown option {args[i]}");
            }
        }
        return o;
    }
}

sealed class Player
{
    const int Ring = 256;
    public EndPoint EndPoint;
    public byte Slot;
    public double LastSeenMs;
    public int LatestInputTick = -1;
    public uint LastClientTimeMs;
    public double LastClientTimeAtMs;
    public PlayerInput LastUsed;
    public int LateTicks;
    readonly PlayerInput[] _inputs = new PlayerInput[Ring];
    readonly int[] _tags = new int[Ring];

    public Player() { Array.Fill(_tags, -1); }

    public void Store(int tick, PlayerInput input)
    {
        _inputs[tick & (Ring - 1)] = input;
        _tags[tick & (Ring - 1)] = tick;
        if (tick > LatestInputTick) LatestInputTick = tick;
    }

    public PlayerInput Take(int tick)
    {
        if (_tags[tick & (Ring - 1)] == tick) LastUsed = _inputs[tick & (Ring - 1)];
        else LateTicks++;   // no llegó a tiempo: se repite la anterior
        return LastUsed;
    }
}

sealed class MatchServer
{
    const double TimeoutMs = 5000;

    readonly Options _opts;
    readonly Socket _sock;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly byte[] _rx = new byte[Protocol.MaxPacket];
    readonly byte[] _tx = new byte[Protocol.MaxPacket];
    readonly Player[] _players = new Player[GameState.CarCount];
    readonly PlayerInput[] _used = new PlayerInput[GameState.CarCount];
    readonly NetworkConditioner _net;
    GameState _state = Simulation.NewMatch();
    volatile bool _running = true;

    public MatchServer(Options opts)
    {
        _opts = opts;
        _sock = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp) { DualMode = true };
        _sock.Bind(new IPEndPoint(IPAddress.IPv6Any, opts.Port));
        _net = new NetworkConditioner(opts);
    }

    double NowMs => _clock.Elapsed.TotalMilliseconds;

    public void Stop() => _running = false;

    public void Run()
    {
        string version = typeof(MatchServer).Assembly.GetName().Version?.ToString(3);
        Console.WriteLine($"autoball-server {version} protocol {Protocol.Version} listening on udp/{_opts.Port} " +
                          $"(idle exit {(_opts.IdleExitSec > 0 ? _opts.IdleExitSec + " s" : "off")}, " +
                          $"lag {_opts.LagMs} ms, jitter {_opts.JitterMs} ms, loss {_opts.LossPct}%)");
        double lastActiveMs = NowMs;
        double nextTick = NowMs;
        double nextReport = NowMs + 5000;
        while (_running)
        {
            ReceiveUntil(nextTick);
            if (NowMs < nextTick) continue;
            nextTick += Tuning.Dt * 1000.0;
            if (NowMs - nextTick > 250) nextTick = NowMs;   // el proceso estuvo parado: no correr para alcanzar

            Tick();
            if (NowMs >= nextReport) { Report(); nextReport += 5000; }

            if (Array.Exists(_players, p => p != null)) lastActiveMs = NowMs;
            else if (_opts.IdleExitSec > 0 && NowMs - lastActiveMs > _opts.IdleExitSec * 1000.0)
            {
                Console.WriteLine($"no players for {_opts.IdleExitSec} s, exiting");
                break;
            }
        }
        Console.WriteLine("autoball-server stopped");
    }

    void ReceiveUntil(double untilMs)
    {
        while (true)
        {
            _net.FlushDue(NowMs, _sock, Deliver);
            double waitMs = untilMs - NowMs;
            if (waitMs <= 0) return;
            if (!_sock.Poll((int)Math.Min(waitMs * 1000, 2000), SelectMode.SelectRead)) continue;
            EndPoint from = new IPEndPoint(IPAddress.IPv6Any, 0);
            int n;
            try { n = _sock.ReceiveFrom(_rx, ref from); }
            catch (SocketException e) { Console.WriteLine($"receive error: {e.SocketErrorCode}"); continue; }
            _net.Incoming(NowMs, _rx, n, from, Deliver);
        }
    }

    void Deliver(byte[] data, int n, EndPoint from)
    {
        try { Handle(data, n, from); }
        catch (FormatException e) { Console.WriteLine($"bad packet from {from}: {e.Message}"); }
    }

    void Handle(byte[] data, int n, EndPoint from)
    {
        var r = new PacketReader(data, n);
        byte type = r.U8();
        Player p = Find(from);

        if (type == Protocol.ClientHello)
        {
            int version = r.I32();
            if (version != Protocol.Version)
            {
                Console.WriteLine($"rejected {from}: client protocol {version}, server {Protocol.Version}");
                Send(Codec.WriteReject(_tx, Protocol.RejectVersion), from);
                return;
            }
            if (p == null)
            {
                int slot = Array.IndexOf(_players, null);
                if (slot < 0) { Send(Codec.WriteReject(_tx, Protocol.RejectFull), from); return; }
                p = _players[slot] = new Player { EndPoint = from, Slot = (byte)slot, LastSeenMs = NowMs };
                Console.WriteLine($"player {slot} joined from {from}");
                RestartMatch();
            }
            p.LastSeenMs = NowMs;
            Send(Codec.WriteWelcome(_tx, p.Slot, _state.Tick), from);
            return;
        }

        if (p == null) return;
        p.LastSeenMs = NowMs;

        if (type == Protocol.ClientInput)
        {
            InputPacket ip = Codec.ReadInput(ref r);
            for (int i = 0; i < ip.Count; i++)
            {
                int tick = ip.FirstTick + i;
                if (tick >= _state.Tick) p.Store(tick, ip.Inputs[i]);
            }
            if (ip.ClientTimeMs != p.LastClientTimeMs)
            {
                p.LastClientTimeMs = ip.ClientTimeMs;
                p.LastClientTimeAtMs = NowMs;
            }
        }
    }

    void Tick()
    {
        for (int i = 0; i < _players.Length; i++)
        {
            Player p = _players[i];
            if (p != null && NowMs - p.LastSeenMs > TimeoutMs)
            {
                Console.WriteLine($"player {i} timed out");
                _players[i] = null;
                RestartMatch();
                p = null;
            }
            _used[i] = p != null ? p.Take(_state.Tick) : default;
        }

        int processed = _state.Tick;
        int goalsBefore = _state.ScoreBlue + _state.ScoreOrange;
        Simulation.Step(_state, _used[0], _used[1]);
        if (_state.ScoreBlue + _state.ScoreOrange != goalsBefore)
            Console.WriteLine($"goal at tick {processed}: blue {_state.ScoreBlue} - orange {_state.ScoreOrange}");

        foreach (Player p in _players)
        {
            if (p == null) continue;
            int lead = Math.Clamp(p.LatestInputTick - processed, -127, 127);
            ushort hold = (ushort)Math.Min(NowMs - p.LastClientTimeAtMs, ushort.MaxValue);
            Send(Codec.WriteSnapshot(_tx, _state, _used, p.LastClientTimeMs, hold, (sbyte)lead, p.Slot), p.EndPoint);
        }
    }

    void RestartMatch()
    {
        int tick = _state.Tick;
        _state = Simulation.NewMatch();
        _state.Tick = tick;   // el tick nunca retrocede: los clientes cuentan con eso
    }

    void Report()
    {
        foreach (Player p in _players)
        {
            if (p == null) continue;
            Console.WriteLine($"player {p.Slot}: lead {p.LatestInputTick - _state.Tick + 1} ticks, late inputs {p.LateTicks}");
            p.LateTicks = 0;
        }
    }

    Player Find(EndPoint ep)
    {
        foreach (Player p in _players) if (p != null && p.EndPoint.Equals(ep)) return p;
        return null;
    }

    void Send(int len, EndPoint to) => _net.Outgoing(NowMs, _tx, len, to, _sock);
}

// Retrasa y pierde paquetes a propósito para probar en local cómo se siente una red real.
sealed class NetworkConditioner
{
    readonly Options _o;
    readonly Random _rng = new Random(1);
    readonly List<(double due, byte[] data, EndPoint ep, bool outgoing)> _queue = new();

    public NetworkConditioner(Options o) { _o = o; }

    bool Active => _o.LagMs > 0 || _o.JitterMs > 0 || _o.LossPct > 0;
    double Delay() => _o.LagMs + _rng.NextDouble() * _o.JitterMs;
    bool Drop() => _o.LossPct > 0 && _rng.NextDouble() * 100 < _o.LossPct;

    public void Incoming(double now, byte[] data, int n, EndPoint from, Action<byte[], int, EndPoint> deliver)
    {
        if (!Active) { deliver(data, n, from); return; }
        if (Drop()) return;
        _queue.Add((now + Delay(), data.AsSpan(0, n).ToArray(), from, false));
    }

    public void Outgoing(double now, byte[] data, int n, EndPoint to, Socket sock)
    {
        if (!Active) { SendRaw(sock, data, n, to); return; }
        if (Drop()) return;
        _queue.Add((now + Delay(), data.AsSpan(0, n).ToArray(), to, true));
    }

    public void FlushDue(double now, Socket sock, Action<byte[], int, EndPoint> deliver)
    {
        for (int i = 0; i < _queue.Count; i++)
        {
            var q = _queue[i];
            if (q.due > now) continue;
            _queue.RemoveAt(i--);
            if (q.outgoing) SendRaw(sock, q.data, q.data.Length, q.ep);
            else deliver(q.data, q.data.Length, q.ep);
        }
    }

    static void SendRaw(Socket sock, byte[] data, int n, EndPoint to)
    {
        try { sock.SendTo(data, 0, n, SocketFlags.None, to); }
        catch (SocketException e) { Console.WriteLine($"send error to {to}: {e.SocketErrorCode}"); }
    }
}
