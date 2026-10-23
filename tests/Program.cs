using System;
using System.Numerics;
using Autoball.Sim;

int failures = 0;
void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name} {detail}");
    if (!ok) failures++;
}

// La predicción depende de esto: mismas entradas, mismo resultado.
{
    var a = Simulation.NewMatch();
    var b = Simulation.NewMatch();
    var rng = new Random(7);
    for (int t = 0; t < 2000; t++)
    {
        var i0 = PlayerInput.From((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, rng.Next(8) == 0, rng.Next(3) == 0);
        var i1 = PlayerInput.From(1f, 0.3f, false, true);
        Simulation.Step(a, i0, i1);
        Simulation.Step(b, i0, i1);
    }
    Check("deterministic", a.Cars[0].Pos == b.Cars[0].Pos && a.Ball.Pos == b.Ball.Pos && a.Tick == b.Tick);
}

// La pelota soltada desde arriba rebota y acaba quieta en el suelo.
{
    var s = Simulation.NewMatch();
    s.FreezeTicks = 0;
    s.Ball.Pos = new Vector3(0, 10, 0);
    for (int t = 0; t < 60 * 15; t++) Simulation.Step(s, default, default);
    Check("ball settles", MathF.Abs(s.Ball.Pos.Y - Tuning.BallRadius) < 1e-3f && s.Ball.Vel.Length() < 0.5f, $"y={s.Ball.Pos.Y} v={s.Ball.Vel.Length()}");
}

// Pelota lanzada a la portería naranja (+z): gol del azul y saque de centro.
{
    var s = Simulation.NewMatch();
    s.FreezeTicks = 0;
    s.Ball.Pos = new Vector3(0, 2, 25);
    s.Ball.Vel = new Vector3(0, 0, 30);
    for (int t = 0; t < 120 && s.ScoreBlue == 0; t++) Simulation.Step(s, default, default);
    Check("goal blue", s.ScoreBlue == 1 && s.Ball.Pos == new Vector3(0, Tuning.BallRadius, 0));
}

// Contra la pared lateral (fuera de la boca de gol) rebota y no es gol.
{
    var s = Simulation.NewMatch();
    s.FreezeTicks = 0;
    s.Ball.Pos = new Vector3(15, 2, 25);
    s.Ball.Vel = new Vector3(0, 0, 30);
    for (int t = 0; t < 120; t++) Simulation.Step(s, default, default);
    Check("wall bounce", s.ScoreBlue == 0 && s.Ball.Vel.Z < 0);
}

// El coche acelerando choca la pelota del saque y la mueve.
{
    var s = Simulation.NewMatch();
    s.FreezeTicks = 0;
    for (int t = 0; t < 120; t++) Simulation.Step(s, PlayerInput.From(1f, 0f, false, true), default);
    Check("car hits ball", s.Ball.Pos.Z > 3f && s.Ball.Vel.Z > 5f, $"z={s.Ball.Pos.Z} vz={s.Ball.Vel.Z}");
}

// Ida y vuelta por el cable sin perder nada.
{
    var s = Simulation.NewMatch();
    for (int t = 0; t < 300; t++) Simulation.Step(s, PlayerInput.From(1f, 0.5f, t % 50 == 0, true), PlayerInput.From(-0.4f, -1f, false, false));
    var buf = new byte[Protocol.MaxPacket];
    var inputs = new[] { PlayerInput.From(1, -1, true, false), PlayerInput.From(-0.5f, 0.25f, false, true) };
    int n = Codec.WriteSnapshot(buf, s, inputs, 1234, 5, -3, 1);
    var r = new PacketReader(buf, n);
    r.U8();
    var snap = new Snapshot();
    Codec.ReadSnapshot(ref r, snap);
    Check("snapshot roundtrip", snap.State.Cars[0].Pos == s.Cars[0].Pos && snap.State.Ball.Vel == s.Ball.Vel
        && snap.State.Tick == s.Tick && snap.LastInputs[1].Buttons == inputs[1].Buttons && snap.InputLead == -3 && snap.YourSlot == 1,
        $"{n} bytes");
}

// Predictor con el servidor exacto: si el rival hace lo que se supuso, el error es cero.
{
    var server = Simulation.NewMatch();
    var pred = new Predictor();
    pred.Start(0, 0);
    var snap = new Snapshot();
    var used = new PlayerInput[2];
    float maxErr = 0;
    for (int t = 0; t < 600; t++)
    {
        var mine = PlayerInput.From(1f, MathF.Sin(t * 0.05f), t % 90 == 0, t % 3 == 0);
        pred.Advance(mine);
        used[0] = mine; used[1] = default;
        Simulation.Step(server, used[0], used[1]);
        if (t > 4)
        {
            snap.State.CopyFrom(server);
            snap.LastInputs[0] = used[0]; snap.LastInputs[1] = used[1];
            pred.OnSnapshot(snap);
            maxErr = Math.Max(maxErr, Math.Max(pred.LastCarError, pred.LastBallError));
        }
    }
    Check("prediction exact", maxErr < 1e-5f, $"max={maxErr}");
}

Console.WriteLine(failures == 0 ? "all passed" : $"{failures} failed");
return failures == 0 ? 0 : 1;
