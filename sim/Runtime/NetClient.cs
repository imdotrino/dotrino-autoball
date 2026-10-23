using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Autoball.Sim
{
    public enum NetStatus { Connecting, Playing, Rejected, Unreachable }

    // Conexión del cliente: saludo, envío de entradas, fotos del servidor y el reloj que mantiene
    // la predicción unos ticks por delante del servidor. La usan el cliente de Unity y el bot.
    public sealed class NetClient : IDisposable
    {
        const int TargetLead = 2;
        const double HelloEveryMs = 250;

        readonly Socket _sock;
        readonly byte[] _rx = new byte[Protocol.MaxPacket];
        readonly byte[] _tx = new byte[Protocol.MaxPacket];
        readonly PlayerInput[] _redundant = new PlayerInput[Protocol.InputRedundancy];
        readonly Snapshot _snap = new Snapshot();
        readonly Stopwatch _clock = Stopwatch.StartNew();

        public readonly Predictor Predictor = new Predictor();
        public NetStatus Status { get; private set; } = NetStatus.Connecting;
        public string LastError { get; private set; }
        public float RttMs { get; private set; }
        public int InputLead { get; private set; }
        public int SnapshotsReceived { get; private set; }
        public double Alpha => _acc / Tuning.Dt;   // para interpolar entre Previous y Current

        double _acc;
        double _lastHelloMs = double.NegativeInfinity;
        double _helloSentMs;
        double _lastShiftMs = double.NegativeInfinity;

        public NetClient(string host, int port)
        {
            IPAddress addr = Dns.GetHostAddresses(host)[0];
            _sock = new Socket(addr.AddressFamily, SocketType.Dgram, ProtocolType.Udp) { Blocking = false };
            _sock.Connect(new IPEndPoint(addr, port));
        }

        double NowMs => _clock.Elapsed.TotalMilliseconds;

        // Llamar cada frame con el tiempo real transcurrido y la entrada actual.
        public void Update(double realDt, PlayerInput input)
        {
            Receive();

            if (Status == NetStatus.Connecting || Status == NetStatus.Unreachable)
            {
                if (NowMs - _lastHelloMs >= HelloEveryMs)
                {
                    _lastHelloMs = _helloSentMs = NowMs;
                    Send(Codec.WriteHello(_tx));
                }
                return;
            }
            if (Status != NetStatus.Playing) return;

            // Ajuste suave del reloj: si mi entrada llega justa, corro un poco más rápido.
            double scale = InputLead < TargetLead - 1 ? 1.05 : InputLead > TargetLead + 2 ? 0.95 : 1.0;
            _acc += realDt * scale;
            int steps = 0;
            while (_acc >= Tuning.Dt && steps < 8)
            {
                _acc -= Tuning.Dt;
                steps++;
                Predictor.Advance(input);
                SendInputs();
            }
            if (_acc > Tuning.Dt) _acc = 0;   // frame muy largo: no intentar recuperar más
        }

        void SendInputs()
        {
            // El último tick simulado es Current.Tick - 1; se mandan los N últimos.
            int last = Predictor.Current.Tick - 1;
            int count = Math.Min(Protocol.InputRedundancy, last + 1);
            int first = last - count + 1;
            for (int i = 0; i < count; i++) _redundant[i] = Predictor.InputAt(first + i);
            Send(Codec.WriteInput(_tx, (uint)NowMs, first, _redundant, count));
        }

        void Receive()
        {
            while (true)
            {
                int n;
                try
                {
                    if (_sock.Available <= 0) return;
                    n = _sock.Receive(_rx);
                }
                catch (SocketException e)
                {
                    // Linux devuelve el «puerto cerrado» del servidor como error del socket.
                    LastError = e.SocketErrorCode.ToString();
                    if (Status == NetStatus.Connecting) Status = NetStatus.Unreachable;
                    return;
                }
                Handle(n);
            }
        }

        void Handle(int n)
        {
            var r = new PacketReader(_rx, n);
            byte type = r.U8();
            if (type == Protocol.ServerWelcome)
            {
                int version = r.I32();
                if (version != Protocol.Version) { Fail($"server protocol {version}, client {Protocol.Version}"); return; }
                byte slot = r.U8();
                int serverTick = r.I32();
                if (Status == NetStatus.Playing) return;
                RttMs = (float)(NowMs - _helloSentMs);
                int ahead = (int)Math.Ceiling(RttMs / 1000.0 / Tuning.Dt) + TargetLead;
                Predictor.Start(slot, serverTick + ahead);
                Status = NetStatus.Playing;
                LastError = null;
            }
            else if (type == Protocol.ServerReject)
            {
                int version = r.I32();
                byte reason = r.U8();
                Fail(reason == Protocol.RejectVersion ? $"server protocol {version}, client {Protocol.Version}" : "server full");
            }
            else if (type == Protocol.ServerSnapshot && Status == NetStatus.Playing)
            {
                Codec.ReadSnapshot(ref r, _snap);
                SnapshotsReceived++;
                float rtt = (float)(NowMs - _snap.EchoClientTimeMs - _snap.EchoHoldMs);
                if (rtt >= 0 && rtt < 5000) RttMs = RttMs * 0.9f + rtt * 0.1f;
                InputLead = _snap.InputLead;
                Predictor.OnSnapshot(_snap);

                // Muy lejos del objetivo (arranque, pausa larga): saltar en vez de ajustar despacio.
                // Tras un salto, las fotos que ya venían en camino aún traen la medida vieja.
                if ((InputLead < -6 || InputLead > 20) && NowMs - _lastShiftMs > RttMs + 100)
                {
                    _lastShiftMs = NowMs;
                    Predictor.ShiftTo(Predictor.Current.Tick + (TargetLead - InputLead));
                }
            }
        }

        void Fail(string why)
        {
            Status = NetStatus.Rejected;
            LastError = why;
        }

        void Send(int len)
        {
            try { _sock.Send(_tx, 0, len, SocketFlags.None); }
            catch (SocketException e) { LastError = e.SocketErrorCode.ToString(); }
        }

        public void Dispose() => _sock.Dispose();
    }
}
