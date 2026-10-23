using System;
using System.Numerics;
using static Autoball.Sim.Tuning;

namespace Autoball.Sim
{
    // La física del juego. El servidor la corre para decidir y el cliente la misma para predecir:
    // por eso no toca UnityEngine ni nada que dependa de la máquina.
    public static class Simulation
    {
        public static GameState NewMatch()
        {
            var s = new GameState();
            ResetKickoff(s);
            return s;
        }

        public static void ResetKickoff(GameState s)
        {
            float h = CarHalfExtents.Y;
            s.Cars[0] = new CarState { Pos = new Vector3(0f, h, -HalfLength * 0.6f), Yaw = 0f, Boost = BoostStart, OnGround = true };
            s.Cars[1] = new CarState { Pos = new Vector3(0f, h, HalfLength * 0.6f), Yaw = MathF.PI, Boost = BoostStart, OnGround = true };
            s.Ball = new BallState { Pos = new Vector3(0f, BallRadius, 0f) };
            s.FreezeTicks = KickoffFreezeTicks;
        }

        public static void Step(GameState s, PlayerInput in0, PlayerInput in1)
        {
            if (s.FreezeTicks > 0)
            {
                s.FreezeTicks--;
                s.Cars[0].JumpHeld = in0.Jump;
                s.Cars[1].JumpHeld = in1.Jump;
                s.Tick++;
                return;
            }

            StepCar(ref s.Cars[0], in0);
            StepCar(ref s.Cars[1], in1);
            StepBall(ref s.Ball);
            CollideCars(ref s.Cars[0], ref s.Cars[1]);
            CollideCarBall(ref s.Cars[0], ref s.Ball);
            CollideCarBall(ref s.Cars[1], ref s.Ball);

            float goalLine = HalfLength + BallRadius;
            if (s.Ball.Pos.Z > goalLine) { s.ScoreBlue++; s.LastGoalTick = s.Tick; ResetKickoff(s); }
            else if (s.Ball.Pos.Z < -goalLine) { s.ScoreOrange++; s.LastGoalTick = s.Tick; ResetKickoff(s); }

            s.Tick++;
        }

        static void StepCar(ref CarState c, PlayerInput inp)
        {
            const float dt = Dt;
            bool jumpPressed = inp.Jump && !c.JumpHeld;
            c.JumpHeld = inp.Jump;
            float throttle = inp.ThrottleF;
            float steer = inp.SteerF;

            if (c.OnGround)
            {
                Vector3 fwd = c.Forward, right = c.Right;
                float vF = Vector3.Dot(c.Vel, fwd);
                float vR = Vector3.Dot(c.Vel, right);

                // Parado no gira; marcha atrás gira al revés, como un coche.
                float speedFactor = Math.Min(MathF.Abs(vF) / 4f, 1f);
                float highSpeedCut = 1f - 0.45f * Math.Min(MathF.Abs(vF) / CarMaxSpeed, 1f);
                c.Yaw += steer * YawRate * highSpeedCut * speedFactor * (vF >= 0f ? 1f : -1f) * dt;

                if (throttle != 0f && vF != 0f && MathF.Sign(throttle) != MathF.Sign(vF) && MathF.Abs(vF) > 0.5f)
                    vF += throttle * BrakeDecel * dt;
                else if (throttle != 0f)
                {
                    float next = vF + throttle * ThrottleAccel * dt;
                    // El acelerador no pasa del tope; el turbo sí (abajo).
                    if (MathF.Abs(next) < CarMaxSpeed || MathF.Abs(next) < MathF.Abs(vF)) vF = next;
                    else if (MathF.Abs(vF) < CarMaxSpeed) vF = MathF.Sign(next) * CarMaxSpeed;
                }
                else
                    vF -= MathF.Sign(vF) * Math.Min(MathF.Abs(vF), CoastDecel * dt);

                vR -= vR * Math.Min(1f, LateralGrip * dt);
                c.Vel = c.Forward * vF + c.Right * vR;

                if (jumpPressed)
                {
                    c.Vel.Y = JumpSpeed;
                    c.OnGround = false;
                    c.HasJumped = true;
                    c.HasDodged = false;
                    c.AirTime = 0f;
                }
            }
            else
            {
                c.AirTime += dt;
                c.Yaw += steer * AirYawRate * dt;
                c.Vel.Y -= Gravity * dt;

                if (jumpPressed && c.HasJumped && !c.HasDodged && c.AirTime < DodgeWindow)
                {
                    c.HasDodged = true;
                    Vector3 dir = c.Forward * throttle + c.Right * steer;
                    if (dir.LengthSquared() > 0.01f)
                    {
                        c.Vel += Vector3.Normalize(dir) * DodgeSpeed;
                        c.Vel.Y = Math.Max(c.Vel.Y, 1f);
                    }
                    else
                        c.Vel.Y += JumpSpeed * 0.8f;
                }
            }

            if (inp.Boost && c.Boost > 0f)
            {
                c.Vel += c.Forward * (BoostAccel * dt);
                c.Boost = Math.Max(0f, c.Boost - BoostDrain * dt);
            }
            else
                c.Boost = Math.Min(100f, c.Boost + BoostRegen * dt);

            var flat = new Vector3(c.Vel.X, 0f, c.Vel.Z);
            float flatSpeed = flat.Length();
            if (flatSpeed > CarBoostMaxSpeed)
            {
                flat *= CarBoostMaxSpeed / flatSpeed;
                c.Vel.X = flat.X;
                c.Vel.Z = flat.Z;
            }

            c.Pos += c.Vel * dt;
            ConfineCar(ref c);
        }

        static void ConfineCar(ref CarState c)
        {
            float h = CarHalfExtents.Y;
            float r = CarWallRadius;

            if (c.Pos.Y <= h)
            {
                c.Pos.Y = h;
                if (c.Vel.Y < 0f) c.Vel.Y = 0f;
                if (!c.OnGround)
                {
                    c.OnGround = true;
                    c.HasJumped = false;
                    c.HasDodged = false;
                    c.AirTime = 0f;
                }
            }

            bool inGoal = MathF.Abs(c.Pos.Z) > HalfLength;
            float maxX = inGoal ? GoalHalfWidth - r : HalfWidth - r;
            float maxY = inGoal ? GoalHeight - h : Height - h;
            bool mouth = MathF.Abs(c.Pos.X) < GoalHalfWidth - r && c.Pos.Y < GoalHeight - h;
            float maxZ = mouth ? HalfLength + GoalDepth - r : HalfLength - r;

            ClampAxis(ref c.Pos.X, ref c.Vel.X, maxX, 0f);
            ClampAxis(ref c.Pos.Z, ref c.Vel.Z, maxZ, 0f);
            if (c.Pos.Y > maxY) { c.Pos.Y = maxY; if (c.Vel.Y > 0f) c.Vel.Y = 0f; }
        }

        static void StepBall(ref BallState b)
        {
            const float dt = Dt;
            float r = BallRadius;
            b.Vel.Y -= Gravity * dt;
            b.Vel *= 1f - BallDrag * dt;
            float speed = b.Vel.Length();
            if (speed > BallMaxSpeed) b.Vel *= BallMaxSpeed / speed;
            b.Pos += b.Vel * dt;

            if (b.Pos.Y < r)
            {
                b.Pos.Y = r;
                if (b.Vel.Y < 0f) b.Vel.Y = b.Vel.Y < -1f ? -b.Vel.Y * BallRestitution : 0f;
                float f = 1f - Math.Min(1f, BallGroundFriction * dt);
                b.Vel.X *= f;
                b.Vel.Z *= f;
            }

            bool inGoal = MathF.Abs(b.Pos.Z) > HalfLength;
            float maxY = inGoal ? GoalHeight - r : Height - r;
            if (b.Pos.Y > maxY) { b.Pos.Y = maxY; if (b.Vel.Y > 0f) b.Vel.Y = -b.Vel.Y * BallRestitution; }

            float maxX = inGoal ? GoalHalfWidth - r : HalfWidth - r;
            ClampAxis(ref b.Pos.X, ref b.Vel.X, maxX, BallRestitution);

            bool mouth = MathF.Abs(b.Pos.X) < GoalHalfWidth - r && b.Pos.Y < GoalHeight - r;
            float maxZ = mouth ? HalfLength + GoalDepth - r : HalfLength - r;
            ClampAxis(ref b.Pos.Z, ref b.Vel.Z, maxZ, BallRestitution);
        }

        static void ClampAxis(ref float pos, ref float vel, float max, float restitution)
        {
            if (pos > max) { pos = max; if (vel > 0f) vel = -vel * restitution; }
            else if (pos < -max) { pos = -max; if (vel < 0f) vel = -vel * restitution; }
        }

        static void CollideCars(ref CarState a, ref CarState b)
        {
            Vector3 d = b.Pos - a.Pos;
            float dist = d.Length();
            float min = CarBumpRadius * 2f;
            if (dist >= min || dist < 1e-5f) return;
            Vector3 n = d / dist;
            float push = (min - dist) * 0.5f;
            a.Pos -= n * push;
            b.Pos += n * push;
            float vn = Vector3.Dot(b.Vel - a.Vel, n);
            if (vn >= 0f) return;
            float j = -(1f + 0.3f) * vn * 0.5f;
            a.Vel -= n * j;
            b.Vel += n * j;
            if (a.OnGround && a.Vel.Y < 0f) a.Vel.Y = 0f;
            if (b.OnGround && b.Vel.Y < 0f) b.Vel.Y = 0f;
        }

        static void CollideCarBall(ref CarState c, ref BallState b)
        {
            Vector3 fwd = c.Forward, right = c.Right, up = Vector3.UnitY;
            Vector3 d = b.Pos - c.Pos;
            var local = new Vector3(Vector3.Dot(d, right), d.Y, Vector3.Dot(d, fwd));
            Vector3 he = CarHalfExtents;
            var closest = new Vector3(
                Math.Clamp(local.X, -he.X, he.X),
                Math.Clamp(local.Y, -he.Y, he.Y),
                Math.Clamp(local.Z, -he.Z, he.Z));
            Vector3 diff = local - closest;
            float dist = diff.Length();
            if (dist >= BallRadius) return;

            Vector3 nl = dist > 1e-4f ? diff / dist : Vector3.UnitY;
            Vector3 n = right * nl.X + up * nl.Y + fwd * nl.Z;
            b.Pos += n * (BallRadius - dist);

            float vn = Vector3.Dot(b.Vel - c.Vel, n);
            if (vn >= 0f) return;
            float j = -(1f + HitRestitution) * vn / (1f + 1f / CarMassRatio);
            b.Vel += n * (j + Math.Min(-vn * HitExtra, HitExtraMax));
            c.Vel -= n * (j / CarMassRatio);
            if (c.OnGround && c.Vel.Y < 0f) c.Vel.Y = 0f;
        }
    }
}
