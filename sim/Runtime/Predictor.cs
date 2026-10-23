using System.Numerics;

namespace Autoball.Sim
{
    // Predicción con corrección: el cliente corre por delante del servidor con sus propias
    // entradas, y cada foto del servidor rehace la simulación desde ahí. Al rival se le supone
    // la última entrada conocida (lo normal en este género).
    public sealed class Predictor
    {
        const int Ring = 256;

        readonly PlayerInput[] _inputs = new PlayerInput[Ring];
        readonly Vector3[] _predCar = new Vector3[Ring];
        readonly Vector3[] _predBall = new Vector3[Ring];
        readonly int[] _predTickAt = new int[Ring];

        public readonly GameState Current = new GameState();
        public readonly GameState Previous = new GameState();
        public int Slot { get; private set; }
        public bool HasState { get; private set; }

        Snapshot _pending;
        readonly PlayerInput[] _opponentInputs = new PlayerInput[GameState.CarCount];

        // Medidas: cuánto se equivocó la predicción frente a lo que dijo el servidor.
        public float LastCarError;
        public float LastBallError;
        public int Corrections;

        public void Start(int slot, int startTick)
        {
            Slot = slot;
            var s = Simulation.NewMatch();
            s.Tick = startTick;
            Current.CopyFrom(s);
            Previous.CopyFrom(s);
            for (int i = 0; i < Ring; i++) _predTickAt[i] = -1;
            HasState = true;
        }

        public void OnSnapshot(Snapshot snap)
        {
            if (_pending == null || snap.State.Tick > _pending.State.Tick)
            {
                _pending ??= new Snapshot();
                _pending.State.CopyFrom(snap.State);
                for (int i = 0; i < GameState.CarCount; i++) _pending.LastInputs[i] = snap.LastInputs[i];
                _hasPending = true;
            }
        }

        bool _hasPending;

        // Mueve el tick de la predicción (para ponerse delante del servidor sin rehacer nada a mano).
        public void ShiftTo(int tick)
        {
            if (!HasState) return;
            if (_pending == null) { Current.Tick = tick; Previous.Tick = tick - 1; return; }
            Reconcile(_pending, tick);
        }

        public void Advance(PlayerInput local)
        {
            // Si la foto es más nueva que la predicción, el cliente va por detrás: salta a ella.
            if (_hasPending) Reconcile(_pending, System.Math.Max(Current.Tick, _pending.State.Tick));

            int t = Current.Tick;
            _inputs[t & (Ring - 1)] = local;
            Previous.CopyFrom(Current);
            StepWith(Current, local);
            Remember(Current);
        }

        void Reconcile(Snapshot snap, int targetTick)
        {
            int s = snap.State.Tick;
            int idx = s & (Ring - 1);
            if (_predTickAt[idx] == s)
            {
                LastCarError = Vector3.Distance(_predCar[idx], snap.State.Cars[Slot].Pos);
                LastBallError = Vector3.Distance(_predBall[idx], snap.State.Ball.Pos);
                if (LastCarError > 0.01f || LastBallError > 0.01f) Corrections++;
            }

            for (int i = 0; i < GameState.CarCount; i++) _opponentInputs[i] = snap.LastInputs[i];
            Current.CopyFrom(snap.State);
            Remember(Current);
            if (targetTick - s > Ring - 1) targetTick = s;
            while (Current.Tick < targetTick)
            {
                Previous.CopyFrom(Current);
                StepWith(Current, _inputs[Current.Tick & (Ring - 1)]);
                Remember(Current);
            }
            _hasPending = false;
        }

        void StepWith(GameState s, PlayerInput local)
        {
            PlayerInput opp = _opponentInputs[1 - Slot];
            if (Slot == 0) Simulation.Step(s, local, opp);
            else Simulation.Step(s, opp, local);
        }

        void Remember(GameState s)
        {
            int idx = s.Tick & (Ring - 1);
            _predTickAt[idx] = s.Tick;
            _predCar[idx] = s.Cars[Slot].Pos;
            _predBall[idx] = s.Ball.Pos;
        }

        public PlayerInput InputAt(int tick) => _inputs[tick & (Ring - 1)];
    }
}
