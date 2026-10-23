using System.Numerics;

namespace Autoball.Sim
{
    // Todos los números del juego en un sitio, para afinar la sensación sin buscar por el código.
    // Unidades: metros, segundos.
    public static class Tuning
    {
        public const int TickRate = 60;
        public const float Dt = 1f / TickRate;
        public const float Gravity = 13f;

        // Cancha: x = ancho, y = alto, z = largo. El azul (coche 0) defiende -z.
        public const float HalfWidth = 25f;
        public const float HalfLength = 35f;
        public const float Height = 14f;
        public const float GoalHalfWidth = 6f;
        public const float GoalHeight = 5f;
        public const float GoalDepth = 5f;

        public const float BallRadius = 1.2f;
        public const float BallRestitution = 0.6f;
        public const float BallGroundFriction = 0.6f;
        public const float BallDrag = 0.03f;
        public const float BallMaxSpeed = 50f;

        public static readonly Vector3 CarHalfExtents = new Vector3(0.6f, 0.4f, 1.0f);
        public const float CarWallRadius = 1.0f;
        public const float CarBumpRadius = 1.0f;
        public const float CarMassRatio = 3f;       // coche / pelota
        public const float CarMaxSpeed = 20f;
        public const float CarBoostMaxSpeed = 28f;
        public const float ThrottleAccel = 16f;
        public const float BrakeDecel = 35f;
        public const float CoastDecel = 4f;
        public const float LateralGrip = 14f;
        public const float YawRate = 3.2f;
        public const float AirYawRate = 2.4f;
        public const float BoostAccel = 14f;
        public const float BoostDrain = 33f;
        public const float BoostRegen = 8f;
        public const float BoostStart = 33f;
        public const float JumpSpeed = 6.5f;
        public const float DodgeSpeed = 9f;
        public const float DodgeWindow = 1.25f;

        public const float HitRestitution = 0.5f;
        public const float HitExtra = 0.35f;        // empujón extra para que los golpes se sientan
        public const float HitExtraMax = 8f;

        public const int KickoffFreezeTicks = TickRate * 3 / 2;
    }
}
