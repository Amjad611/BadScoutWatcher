using System.Collections.Generic;

namespace BadScoutWatcher.Detectors
{
    /// <summary>Everything the extra detectors remember about one remote player.</summary>
    internal sealed class ExtraPlayerState
    {
        public struct PendingHit
        {
            public Hit Hit;
            public double Due;
        }

        public readonly int Actor;
        public Character? Character;
        public VoiceTap? Tap;

        public readonly List<ISampleDetector> SampleDetectors = new List<ISampleDetector>();
        public readonly List<IVoiceDetector> VoiceDetectors = new List<IVoiceDetector>();
        // One detector per shoved player, so a blast that pushes several scouts is not counted as spam on one of them.
        private readonly Dictionary<int, ForceSpamDetector> forceByTarget = new Dictionary<int, ForceSpamDetector>();
        private readonly Dictionary<int, int> forceLastFrame = new Dictionary<int, int>();
        public readonly StatusPeerDetector StatusPeer = new StatusPeerDetector(0.4f);

        public double LastPacketAt = double.NaN;
        public double LastJumpRpcAt = double.NegativeInfinity;
        public double LastTeleportEventAt = double.NegativeInfinity;
        public float LastFallSeconds;
        public double FallChangedAt = double.NegativeInfinity;
        public bool HasLastPosition;
        public UnityEngine.Vector3 LastPosition;

        // Used to tell "statuses are synced to us" from "statuses simply never change".
        public bool StatusSyncProven;
        public float LastOtherStatusSum = float.NaN;

        public readonly float[] StatusPrev = new float[2];
        public readonly float[] StatusRise = new float[2];
        public bool StatusPrevValid;

        public readonly Dictionary<string, double> LastFlagAt = new Dictionary<string, double>();
        public readonly Dictionary<string, List<double>> Sightings = new Dictionary<string, List<double>>();
        public readonly List<PendingHit> Pending = new List<PendingHit>();

        public ExtraPlayerState(int actor)
        {
            Actor = actor;
            // Lenient thresholds: slightly looser than the standard defaults so a one-off oddity is not flagged.
            SampleDetectors.Add(new TeleportDetector(30f, 0.5f, 0.35f));
            SampleDetectors.Add(new FlingDetector());
            SampleDetectors.Add(new GroundedInAirDetector(4.0f, 1.5, 10.0, 0.6f));
            SampleDetectors.Add(new GravityDetector(2.0, 0.6, 0.5f, 2f, 0.8, 8.0, 0.5f));
            SampleDetectors.Add(new SpeedDetector(18f, 2f, 0.3f));
            SampleDetectors.Add(new SuperJumpDetector(5f, 0.25f));
            SampleDetectors.Add(new FlightDetector(12f, 0.15f));
            SampleDetectors.Add(new LandingDetector(35f, 0.05f, 1.5, 0.4f));
            SampleDetectors.Add(new StaminaDetector());
            SampleDetectors.Add(new HungerDetector());
            SampleDetectors.Add(new NoclipDetector(1.0f, 0.3f));
            SampleDetectors.Add(new VoidPositionDetector());
            VoiceDetectors.Add(new ReplayDetector());
            VoiceDetectors.Add(new EarrapeDetector());
            VoiceDetectors.Add(new NotSpeechDetector());
            VoiceDetectors.Add(new NonstopDetector());
        }

        public ForceSpamDetector ForceSpamFor(int targetActor)
        {
            if (!forceByTarget.TryGetValue(targetActor, out ForceSpamDetector? detector) || detector == null)
            {
                detector = new ForceSpamDetector(8, 2.0, 0.5f);
                forceByTarget[targetActor] = detector;
            }
            return detector;
        }

        // A single push can send several force RPCs in the same frame (one per body part); count it once.
        public bool NewForceFrame(int targetActor, int frame)
        {
            if (forceLastFrame.TryGetValue(targetActor, out int last) && last == frame) return false;
            forceLastFrame[targetActor] = frame;
            return true;
        }

        public void ResetMotion()
        {
            foreach (ISampleDetector detector in SampleDetectors) detector.Reset();
            LastPacketAt = double.NaN;
            HasLastPosition = false;
            Pending.Clear();
        }
    }
}
