using System.Numerics;

namespace Autoball.Sim
{
    public struct PlayerInput
    {
        public const byte JumpBit = 1;
        public const byte BoostBit = 2;

        public sbyte Throttle;  // -127..127
        public sbyte Steer;     // -127..127, positivo = derecha
        public byte Buttons;

        public float ThrottleF => Throttle / 127f;
        public float SteerF => Steer / 127f;
        public bool Jump => (Buttons & JumpBit) != 0;
        public bool Boost => (Buttons & BoostBit) != 0;

        public static PlayerInput From(float throttle, float steer, bool jump, bool boost)
        {
            return new PlayerInput
            {
                Throttle = Quantize(throttle),
                Steer = Quantize(steer),
                Buttons = (byte)((jump ? JumpBit : 0) | (boost ? BoostBit : 0)),
            };
        }

        static sbyte Quantize(float v)
        {
            if (v > 1f) v = 1f;
            if (v < -1f) v = -1f;
            return (sbyte)System.MathF.Round(v * 127f);
        }
    }

    public struct CarState
    {
        public Vector3 Pos;
        public Vector3 Vel;
        public float Yaw;       // 0 = mirando a +z
        public float Boost;     // 0..100
        public float AirTime;
        public bool OnGround;
        public bool JumpHeld;
        public bool HasJumped;
        public bool HasDodged;

        public Vector3 Forward => new Vector3(System.MathF.Sin(Yaw), 0f, System.MathF.Cos(Yaw));
        public Vector3 Right => new Vector3(System.MathF.Cos(Yaw), 0f, -System.MathF.Sin(Yaw));
    }

    public struct BallState
    {
        public Vector3 Pos;
        public Vector3 Vel;
    }

    public sealed class GameState
    {
        public const int CarCount = 2;

        public int Tick;
        public int FreezeTicks;
        public int ScoreBlue;
        public int ScoreOrange;
        public int LastGoalTick = -1;
        public readonly CarState[] Cars = new CarState[CarCount];
        public BallState Ball;

        public void CopyFrom(GameState o)
        {
            Tick = o.Tick;
            FreezeTicks = o.FreezeTicks;
            ScoreBlue = o.ScoreBlue;
            ScoreOrange = o.ScoreOrange;
            LastGoalTick = o.LastGoalTick;
            for (int i = 0; i < CarCount; i++) Cars[i] = o.Cars[i];
            Ball = o.Ball;
        }

        public GameState Clone()
        {
            var s = new GameState();
            s.CopyFrom(this);
            return s;
        }
    }
}
