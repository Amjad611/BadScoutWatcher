using System;

namespace BadScoutWatcher.Detectors
{
    public struct Sample
    {
        public double Time;
        public float PacketGap;
        public float X;
        public float Y;
        public float Z;
        public float VX;
        public float VY;
        public float VZ;
        public bool Grounded;
        public bool Climbing;
        public bool Rope;
        public bool Sprinting;
        public float Stamina;
        public float MaxStamina;
        public float ExtraStamina;
        public float Hunger;
        public float Injury;
        public bool DownOrCarried;
        public bool FlightExempt;
        public bool LandingExempt;
        public bool InRun;
        public bool Warping;
        public float SolidThickness;
        public bool Hanging;
        public bool HungerBlocked;
        public bool StaminaBuffed;
        public bool SpeedBuffed;
        public bool AtCheckpoint;
        public bool JumpExempt;
        public bool OwnJump;
        public float FloorBelow;
        public float HorizontalSpeed => (float)Math.Sqrt(VX * VX + VZ * VZ);
    }
}
