using System;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using Autoball.Sim;

// Jugador automático: se conecta como un cliente más, persigue la pelota y mide cuánto se
// equivoca la predicción frente al servidor. Sirve para probar la red sin abrir Unity.
//
//   autoball-bot [--host 127.0.0.1] [--port 7777] [--seconds 20]

string host = "127.0.0.1";
int port = 7777;
double seconds = 20;
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--host": host = args[++i]; break;
        case "--port": port = int.Parse(args[++i]); break;
        case "--seconds": seconds = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        default: Console.Error.WriteLine($"unknown option {args[i]}"); return 2;
    }
}

using var net = new NetClient(host, port);
var clock = Stopwatch.StartNew();
double last = 0;
double carErrSum = 0, ballErrSum = 0, carErrMax = 0, ballErrMax = 0, rttSum = 0;
int samples = 0, lastSnaps = 0;
double nextLog = 2;

while (clock.Elapsed.TotalSeconds < seconds)
{
    double now = clock.Elapsed.TotalSeconds;
    PlayerInput input = net.Status == NetStatus.Playing ? Drive(net.Predictor) : default;
    net.Update(now - last, input);
    last = now;

    if (net.Status == NetStatus.Rejected) { Console.Error.WriteLine($"rejected: {net.LastError}"); return 1; }
    if (net.SnapshotsReceived != lastSnaps && net.Predictor.HasState)
    {
        lastSnaps = net.SnapshotsReceived;
        // Los primeros segundos el reloj se está colocando; no cuentan.
        if (now > 2)
        {
            var p = net.Predictor;
            carErrSum += p.LastCarError; ballErrSum += p.LastBallError; rttSum += net.RttMs;
            carErrMax = Math.Max(carErrMax, p.LastCarError); ballErrMax = Math.Max(ballErrMax, p.LastBallError);
            samples++;
        }
    }
    if (net.Predictor.HasState && now >= nextLog)
    {
        nextLog += 2;
        var cs = net.Predictor.Current;
        Console.WriteLine($"t={now:F0} me={cs.Cars[net.Predictor.Slot].Pos} ball={cs.Ball.Pos} v={cs.Ball.Vel.Length():F1} freeze={cs.FreezeTicks}");
    }
    Thread.Sleep(1);
}

if (net.Status != NetStatus.Playing || samples == 0)
{
    Console.Error.WriteLine($"never got into a match: {net.Status} {net.LastError}");
    return 1;
}
GameState s = net.Predictor.Current;
Console.WriteLine($"slot {net.Predictor.Slot} snapshots {net.SnapshotsReceived} rtt {rttSum / samples:F1} ms lead {net.InputLead} " +
                  $"car error avg {carErrSum / samples:F3} max {carErrMax:F3} m, ball error avg {ballErrSum / samples:F3} max {ballErrMax:F3} m, " +
                  $"score {s.ScoreBlue}-{s.ScoreOrange}");
return 0;

static PlayerInput Drive(Predictor p)
{
    GameState s = p.Current;
    CarState me = s.Cars[p.Slot];
    Vector3 ball = s.Ball.Pos;
    // Ponerse detrás de la pelota respecto a la portería rival.
    float attackZ = p.Slot == 0 ? Tuning.HalfLength : -Tuning.HalfLength;
    Vector3 toGoal = Vector3.Normalize(new Vector3(0, 0, attackZ) - ball);
    Vector3 target = ball - toGoal * 1.5f;
    Vector3 d = target - me.Pos;
    d.Y = 0;
    float dist = d.Length();
    float side = Vector3.Dot(Vector3.Normalize(d), me.Right);
    float ahead = Vector3.Dot(Vector3.Normalize(d), me.Forward);
    float steer = Math.Clamp(side * 3f, -1f, 1f);
    if (ahead < 0) steer = side >= 0 ? 1f : -1f;
    bool jump = dist < 3f && ball.Y > 2.5f && me.OnGround;
    return PlayerInput.From(1f, steer, jump, dist > 12f && ahead > 0.8f);
}
