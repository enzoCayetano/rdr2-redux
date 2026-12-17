// The train copy's drift (plan slice P2-a): how far the copy's engine and last carriage sit from where the
// owner says they should be. A rolling window of the newest samples; pure, so the tests run without the game.
using System;
using System.Globalization;

namespace RDR2Coop.Net
{
    public sealed class TrainDrift
    {
        public const int Window = 120;

        sealed class Ring
        {
            readonly double[] _v = new double[Window];
            int _at, _count;
            public void Add(double v) { _v[_at] = v; _at = (_at + 1) % Window; if (_count < Window) _count++; }
            public void Clear() { _at = 0; _count = 0; }
            public int Count { get { return _count; } }
            public double Percentile(double p)
            {
                if (_count == 0) return -1.0;
                var copy = new double[_count];
                Array.Copy(_v, copy, _count);
                Array.Sort(copy);
                int i = (int)Math.Ceiling(p * _count) - 1;
                if (i < 0) i = 0;
                if (i >= _count) i = _count - 1;
                return copy[i];
            }
            public double Max()
            {
                double m = -1.0;
                for (int i = 0; i < _count; i++) if (_v[i] > m) m = _v[i];
                return m;
            }
        }

        readonly Ring _engine = new Ring(), _car = new Ring();

        public void Add(double engineGap, double lastCarGap)
        {
            _engine.Add(engineGap);
            if (!double.IsNaN(lastCarGap)) _car.Add(lastCarGap);
        }

        public int Count { get { return _engine.Count; } }
        public int CarCount { get { return _car.Count; } }
        public double EngineP95 { get { return _engine.Percentile(0.95); } }
        public double EngineMax { get { return _engine.Max(); } }
        public double CarP95 { get { return _car.Percentile(0.95); } }
        public double CarMax { get { return _car.Max(); } }

        public void Reset() { _engine.Clear(); _car.Clear(); }

        public string Json()
        {
            return "{\"n\":" + Count + ",\"engineP95\":" + F(EngineP95) + ",\"engineMax\":" + F(EngineMax)
                + ",\"carN\":" + CarCount + ",\"carP95\":" + F(CarP95) + ",\"carMax\":" + F(CarMax) + "}";
        }

        static string F(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
    }
}
