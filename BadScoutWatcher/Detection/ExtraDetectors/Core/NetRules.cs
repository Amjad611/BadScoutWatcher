using System;

namespace BadScoutWatcher.Detectors
{
    /// <summary>
    /// Pure rules for network (RPC) evidence. They only look at the facts they are
    /// given; everything that needs the game (who sent it, who owns the target) is collected by NetworkRuleEngine.
    /// Kick-specific rules are not ported (they need kick tracking that is not part of this mod), so <c>IsKick</c> is never set.
    /// </summary>
    internal static class NetRules
    {
        public const float MaxBodyPartForce = 500f;
        public const float MaxPositionForce = 20000f;
        public const float MaxFallSeconds = 30f;

        public static Hit? Puppeteer(in RpcFacts f)
        {
            if (!f.TargetIsCharacter || f.SenderActor == f.TargetOwnerActor || f.SenderIsHost || f.TargetOwnerActor <= 0)
                return null;
            string text;
            switch (f.Method)
            {
                case "RPCA_Die":
                    if (f.CannibalismPossible) return null;
                    text = "die";
                    break;
                case "RPCA_PassOut":
                    text = "pass out";
                    break;
                case "RPC_PetrifyInstantly":
                    text = "turn to stone";
                    break;
                case "RPCA_Stick":
                    text = "get stuck in place";
                    break;
                case "WarpPlayerRPC":
                    if (f.SenderOwnsThrownWarpItemOfTarget) return null;
                    text = "teleport";
                    break;
                default:
                    return null;
            }
            return new Hit(DetectorIds.Puppeteer, 1f,
                "made " + f.TargetName + " " + text + " (sent " + f.Method + " on a scout they don't control)",
                $"method={f.Method} target_owner={f.TargetOwnerActor}", f.Time, proof: true);
        }

        public static Hit? NeverSent(in RpcFacts f)
        {
            // RPC_SetBlockedState is not listed here any more: the current game sends it itself (see NetworkRuleEngine).
            if (f.Method == "RPCEndGame_ForceWin")
                return new Hit(DetectorIds.ForceWin, 1f,
                    "forced the run to end, which deletes everyone's save (sent " + f.Method + ", a developer command)",
                    "method=" + f.Method, f.Time, proof: true);
            return null;
        }

        public static Hit? HostOnly(in RpcFacts f, float weight)
        {
            if (f.SenderIsHost || f.SenderWasHostRecently) return null;
            if (f.Method == "RPC_GetKicked")
                return new Hit(DetectorIds.HostKick, 1f, "tried to kick " + f.TargetName + " without being host",
                    "method=" + f.Method, f.Time, proof: true);
            if (f.Method == "RPC_SyncTime")
                return new Hit(DetectorIds.HostTimer, weight, "changed the run timer without being host",
                    "method=" + f.Method, f.Time);
            if (f.Method == "RPCA_SyncTime")
                return new Hit(DetectorIds.HostTimer, weight, "changed the time of day without being host",
                    "method=" + f.Method, f.Time);
            return null;
        }

        private static bool ForceImpossible(in RpcFacts f)
        {
            if (!f.TargetIsCharacter || f.SenderActor == f.TargetOwnerActor || f.SenderIsHost || f.SenderHoldingRescueHook || f.TargetHeldByCreature)
                return false;
            switch (f.Method)
            {
                case "RPCA_AddForceToBodyPart": return f.ForceMagnitude > MaxBodyPartForce;
                case "RPCA_AddForceAtPosition": return f.ForceMagnitude > MaxPositionForce;
                case "RPCA_Fall": return f.FallSeconds > MaxFallSeconds;
                default: return false;
            }
        }

        public static Hit? ImpossibleForce(in RpcFacts f, float weight)
        {
            if (!ForceImpossible(in f)) return null;
            string reason = f.Method == "RPCA_Fall"
                ? $"knocked {f.TargetName} down for {f.FallSeconds:0} s (the game never does more than {MaxFallSeconds:0})"
                : $"shoved {f.TargetName} with an impossible force ({f.ForceMagnitude:0}, the game never pushes harder than " +
                  $"{(f.Method == "RPCA_AddForceToBodyPart" ? MaxBodyPartForce : MaxPositionForce):0})";
            return new Hit(DetectorIds.HugeForce, weight, reason,
                $"method={f.Method} force={f.ForceMagnitude:0.0} fall={f.FallSeconds:0.0} target_owner={f.TargetOwnerActor}", f.Time);
        }

        public static Hit? SelfWarp(in RpcFacts f, float weight)
        {
            if (f.Method != "WarpPlayerRPC" || !f.TargetIsCharacter || f.SenderActor != f.TargetOwnerActor) return null;
            if (f.SenderIsHost || f.SenderUsedWarpItemRecently || f.RecentSegmentChange || f.TargetNearSpawnPoint || f.SenderRescued)
                return null;
            return new Hit(DetectorIds.SelfWarp, weight, $"teleported themselves {f.WarpDistance:0} m with no warp item",
                $"distance={f.WarpDistance:0.0}m", f.Time);
        }

        public static Hit? SpawnInHand(in RpcFacts f, float weight)
        {
            if (f.SpawnItemAllowed || f.Method != "RPC_SpawnItemInHandMaster") return null;
            return new Hit(DetectorIds.SpawnRequest, weight, "asked the host to spawn a " + f.Detail + " in their hand",
                "item=" + f.Detail + " method=" + f.Method, f.Time);
        }
    }
}
