using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace BadScoutWatcher
{
    public partial class BadScoutWatcherPlugin
    {
        private static MethodInfo? warpPlayerRpcMethod;

        /// <summary>
        /// Calls Character.WarpPlayerRPC(position, false) directly. Newer game builds added a trailing PhotonMessageInfo parameter,
        /// so the call is made by reflection and works with either signature.
        /// </summary>
        private static void CallWarpPlayerRpc(Character character, Vector3 position)
        {
            // Newer game builds only run WarpPlayerRPC for messages sent by the host, and an empty PhotonMessageInfo has no sender,
            // so the local call goes to the method the RPC itself calls: WarpPlayer(position, bool).
            warpPlayerRpcMethod ??= typeof(Character).GetMethod("WarpPlayer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(Vector3), typeof(bool) }, null)
                ?? typeof(Character).GetMethod("WarpPlayerRPC", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (warpPlayerRpcMethod == null) return;
            ParameterInfo[] parameters = warpPlayerRpcMethod.GetParameters();
            var args = new object?[parameters.Length];
            for (int i = 0; i < args.Length; i++)
            {
                Type t = parameters[i].ParameterType;
                args[i] = i == 0 ? position : i == 1 ? false : (t.IsValueType ? Activator.CreateInstance(t) : null);
            }
            warpPlayerRpcMethod.Invoke(character, args);
        }

        private static void UpdateAirborneSnapbacks(bool enabled)
        {
            foreach (PlayerData player in Players.Values)
            {
                if (player == null || !player.AirborneSnapbackActive) continue;
                Character? remoteCharacter = ResolvePlayerCharacter(player.PlayerComponent);
                if (remoteCharacter == null)
                {
                    player.AirborneSnapbackActive = false;
                    continue;
                }

                try
                {
                    if (player.AirborneSnapbackApplied && !remoteCharacter.warping &&
                        player.PlayerComponent != null && TryGetPeakGrounded(player.PlayerComponent, out bool returnedToGround) && returnedToGround)
                    {
                        player.AirborneSnapbackActive = false;
                        player.AirborneSnapbackApplied = false;
                        player.AirborneSnapbackWarned = false;
                        player.AirborneStartedAt = -1f;
                        player.AirborneTimer = 0f;
                        continue;
                    }

                    if (enabled)
                    {
                        if (!remoteCharacter.IsLocal && !PhotonNetwork.IsMasterClient)
                        {
                            // Never warp a remote replica locally: it can diverge from the
                            // owner's CharacterSyncer stream and leave a frozen ghost behind.
                            player.AirborneSnapbackActive = false;
                            player.AirborneSnapbackApplied = false;
                            player.AirborneSnapbackWarned = false;
                            continue;
                        }

                        if (!player.AirborneSnapbackApplied)
                        {
                            // PEAK's own warp routine moves every ragdoll body and halts
                            // its velocity; changing only the root transform gets undone.
                            if (remoteCharacter.IsLocal)
                            {
                                CallWarpPlayerRpc(remoteCharacter, player.AirborneSnapbackPosition);
                            }
                            else
                            {
                                PhotonView view = remoteCharacter.photonView;
                                if (view != null)
                                    view.RPC(nameof(Character.WarpPlayerRPC), RpcTarget.All, player.AirborneSnapbackPosition, false);
                                else
                                    CallWarpPlayerRpc(remoteCharacter, player.AirborneSnapbackPosition);
                            }
                            player.AirborneSnapbackApplied = true;
                        }
                    }
                    else
                    {
                        // Do not write a cached position into a replicated character when
                        // the guard is disabled; the normal sync stream owns that transform.
                        player.AirborneSnapbackActive = false;
                        player.AirborneSnapbackApplied = false;
                        player.AirborneSnapbackWarned = false;
                    }
                }
                catch
                {
                    // A stale/destroyed remote object should not interrupt the rest of the guard.
                    player.AirborneSnapbackActive = false;
                }
            }
        }
    }
}
