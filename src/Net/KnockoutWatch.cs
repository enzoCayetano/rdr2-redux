// Keeps a downed stand-in down (plan step 3.3). The game ends the knocked-out pose by itself after a
// while, so it is checked every second and ordered again when it dropped. A model that never takes the
// pose (an animal AppearAs=) falls back to ragdoll after a few tries instead of being jerked every second.
//
// Pure, so the tests run without the game; Puppet.Follow calls it once per frame while they are down.
namespace RDR2Coop.Net
{
    public enum KoAction { None, Reissue, Fallback }

    public sealed class KnockoutWatch
    {
        public const int CheckMs = 1000, MaxTries = 3;

        long _nextMs;
        int _misses;
        bool _fell;

        /// <summary>The pose was refused outright: the caller should ragdoll instead.</summary>
        public bool FellBack { get { return _fell; } }

        /// <summary>Times the pose was ordered again this downed spell.</summary>
        public int Reissues { get; private set; }

        /// <summary>A downed spell starts: first check one second from now, not on the next frame.</summary>
        public void Start(long now)
        {
            _nextMs = now + CheckMs;
            _misses = 0;
            _fell = false;
            Reissues = 0;
        }

        /// <summary>True when this frame should read the pose's status (keeps the natives off every frame).</summary>
        public bool Due(long now) { return !_fell && now >= _nextMs; }

        /// <summary>held: the pose is running or they are ragdolled, so nothing needs doing.</summary>
        public KoAction Check(long now, bool held)
        {
            if (!Due(now)) return KoAction.None;
            _nextMs = now + CheckMs;
            if (held) { _misses = 0; return KoAction.None; }
            if (_misses >= MaxTries) { _fell = true; return KoAction.Fallback; }
            _misses++;
            Reissues++;
            return KoAction.Reissue;
        }
    }
}
