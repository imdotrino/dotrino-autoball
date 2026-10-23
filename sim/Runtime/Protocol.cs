using System;
using System.Numerics;

namespace Autoball.Sim
{
    // El cable entre el cliente y el servidor: UDP, little endian, un mensaje por datagrama.
    public static class Protocol
    {
        // Sube solo cuando cambia el cable. Lo comparan los dos lados en el saludo.
        public const int Version = 1;
        public const int InputRedundancy = 8;   // cada paquete repite las últimas N entradas
        public const int MaxPacket = 512;

        public const byte ClientHello = 1;
        public const byte ClientInput = 2;
        public const byte ServerWelcome = 10;
        public const byte ServerSnapshot = 11;
        public const byte ServerReject = 12;

        public const byte RejectFull = 1;
        public const byte RejectVersion = 2;
    }

    public struct InputPacket
    {
        public uint ClientTimeMs;
        public int FirstTick;
        public int Count;
        public PlayerInput[] Inputs;    // Inputs[i] es para el tick FirstTick + i
    }

    public sealed class Snapshot
    {
        public readonly GameState State = new GameState();
        public readonly PlayerInput[] LastInputs = new PlayerInput[GameState.CarCount];
        public uint EchoClientTimeMs;   // el último ClientTimeMs que llegó de ti
        public ushort EchoHoldMs;       // cuánto lo tuvo el servidor antes de contestar
        public sbyte InputLead;         // ticks que tu entrada llega antes de hacer falta (negativo = tarde)
        public byte YourSlot;
    }

    public struct PacketWriter
    {
        readonly byte[] _buf;
        public int Length;

        public PacketWriter(byte[] buf) { _buf = buf; Length = 0; }

        public void U8(byte v) { _buf[Length++] = v; }
        public void S8(sbyte v) { _buf[Length++] = unchecked((byte)v); }
        public void U16(ushort v) { _buf[Length++] = (byte)v; _buf[Length++] = (byte)(v >> 8); }
        public void I32(int v) { U32(unchecked((uint)v)); }
        public void U32(uint v)
        {
            _buf[Length++] = (byte)v; _buf[Length++] = (byte)(v >> 8);
            _buf[Length++] = (byte)(v >> 16); _buf[Length++] = (byte)(v >> 24);
        }
        public void F32(float v) { I32(BitConverter.SingleToInt32Bits(v)); }
        public void Vec(Vector3 v) { F32(v.X); F32(v.Y); F32(v.Z); }
    }

    public struct PacketReader
    {
        readonly byte[] _buf;
        readonly int _len;
        int _pos;

        public PacketReader(byte[] buf, int len) { _buf = buf; _len = len; _pos = 0; }

        void Need(int n) { if (_pos + n > _len) throw new FormatException("packet truncated"); }
        public byte U8() { Need(1); return _buf[_pos++]; }
        public sbyte S8() { Need(1); return unchecked((sbyte)_buf[_pos++]); }
        public ushort U16() { Need(2); int v = _buf[_pos] | (_buf[_pos + 1] << 8); _pos += 2; return (ushort)v; }
        public int I32() { return unchecked((int)U32()); }
        public uint U32()
        {
            Need(4);
            uint v = (uint)(_buf[_pos] | (_buf[_pos + 1] << 8) | (_buf[_pos + 2] << 16) | (_buf[_pos + 3] << 24));
            _pos += 4;
            return v;
        }
        public float F32() { return BitConverter.Int32BitsToSingle(I32()); }
        public Vector3 Vec() { float x = F32(), y = F32(), z = F32(); return new Vector3(x, y, z); }
    }

    public static class Codec
    {
        public static int WriteHello(byte[] buf)
        {
            var w = new PacketWriter(buf);
            w.U8(Protocol.ClientHello);
            w.I32(Protocol.Version);
            return w.Length;
        }

        public static int WriteWelcome(byte[] buf, byte slot, int serverTick)
        {
            var w = new PacketWriter(buf);
            w.U8(Protocol.ServerWelcome);
            w.I32(Protocol.Version);
            w.U8(slot);
            w.I32(serverTick);
            return w.Length;
        }

        public static int WriteReject(byte[] buf, byte reason)
        {
            var w = new PacketWriter(buf);
            w.U8(Protocol.ServerReject);
            w.I32(Protocol.Version);
            w.U8(reason);
            return w.Length;
        }

        public static int WriteInput(byte[] buf, uint clientTimeMs, int firstTick, PlayerInput[] inputs, int count)
        {
            var w = new PacketWriter(buf);
            w.U8(Protocol.ClientInput);
            w.U32(clientTimeMs);
            w.I32(firstTick);
            w.U8((byte)count);
            for (int i = 0; i < count; i++) WriteInputBody(ref w, inputs[i]);
            return w.Length;
        }

        public static InputPacket ReadInput(ref PacketReader r)
        {
            var p = new InputPacket { ClientTimeMs = r.U32(), FirstTick = r.I32(), Count = r.U8() };
            if (p.Count > Protocol.InputRedundancy) throw new FormatException("too many inputs");
            p.Inputs = new PlayerInput[p.Count];
            for (int i = 0; i < p.Count; i++) p.Inputs[i] = ReadInputBody(ref r);
            return p;
        }

        public static int WriteSnapshot(byte[] buf, GameState s, PlayerInput[] lastInputs, uint echo, ushort hold, sbyte lead, byte slot)
        {
            var w = new PacketWriter(buf);
            w.U8(Protocol.ServerSnapshot);
            w.U32(echo);
            w.U16(hold);
            w.S8(lead);
            w.U8(slot);
            w.I32(s.Tick);
            w.I32(s.FreezeTicks);
            w.U8((byte)s.ScoreBlue);
            w.U8((byte)s.ScoreOrange);
            w.I32(s.LastGoalTick);
            for (int i = 0; i < GameState.CarCount; i++)
            {
                ref CarState c = ref s.Cars[i];
                w.Vec(c.Pos); w.Vec(c.Vel); w.F32(c.Yaw); w.F32(c.Boost); w.F32(c.AirTime);
                w.U8((byte)((c.OnGround ? 1 : 0) | (c.JumpHeld ? 2 : 0) | (c.HasJumped ? 4 : 0) | (c.HasDodged ? 8 : 0)));
                WriteInputBody(ref w, lastInputs[i]);
            }
            w.Vec(s.Ball.Pos); w.Vec(s.Ball.Vel);
            return w.Length;
        }

        public static void ReadSnapshot(ref PacketReader r, Snapshot snap)
        {
            snap.EchoClientTimeMs = r.U32();
            snap.EchoHoldMs = r.U16();
            snap.InputLead = r.S8();
            snap.YourSlot = r.U8();
            GameState s = snap.State;
            s.Tick = r.I32();
            s.FreezeTicks = r.I32();
            s.ScoreBlue = r.U8();
            s.ScoreOrange = r.U8();
            s.LastGoalTick = r.I32();
            for (int i = 0; i < GameState.CarCount; i++)
            {
                var c = new CarState { Pos = r.Vec(), Vel = r.Vec(), Yaw = r.F32(), Boost = r.F32(), AirTime = r.F32() };
                byte f = r.U8();
                c.OnGround = (f & 1) != 0; c.JumpHeld = (f & 2) != 0; c.HasJumped = (f & 4) != 0; c.HasDodged = (f & 8) != 0;
                s.Cars[i] = c;
                snap.LastInputs[i] = ReadInputBody(ref r);
            }
            s.Ball = new BallState { Pos = r.Vec(), Vel = r.Vec() };
        }

        static void WriteInputBody(ref PacketWriter w, PlayerInput i) { w.S8(i.Throttle); w.S8(i.Steer); w.U8(i.Buttons); }
        static PlayerInput ReadInputBody(ref PacketReader r) => new PlayerInput { Throttle = r.S8(), Steer = r.S8(), Buttons = r.U8() };
    }
}
