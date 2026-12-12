namespace BadScoutWatcher.Detectors
{
    public struct RpcFacts
    {
        public double Time;
        public string? Method;
        public int SenderActor;
        public bool SenderIsHost;
        public int TargetOwnerActor;
        public bool TargetIsCharacter;
        public string? TargetName;
        public bool SenderHoldingRescueHook;
        public bool SenderUsedWarpItemRecently;
        public bool SenderUsedEffigyRecently;
        public bool SenderNearRespawnChest;
        public bool SenderOwnsThrownWarpItemOfTarget;
        public bool RecentSegmentChange;
        public bool TargetNearSpawnPoint;
        public float WarpDistance;
        public string? Detail;
        public bool SpawnItemAllowed;
        public bool CannibalismPossible;
        public bool TargetHeldByCreature;
        public bool SenderNearSkeleton;
        public bool SenderWasHostRecently;
        public bool SenderRescued;
        public float ForceMagnitude;
        public float FallSeconds;
        public bool TargetDead;
        public bool IsKick;
        public float SenderDistance;
        public bool KicksBlocked;
    }
}
