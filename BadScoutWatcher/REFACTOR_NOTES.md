# BadScoutWatcher – refactor notes

Refactor of your latest `Class1.cs` (3372 lines) into a multi-file Visual Studio project. Logic, UI, thresholds, namespaces, GUID (`com.custom.peak.badscoutwatcher`), version (1.1.0), target framework (netstandard2.1, C# 9, nullable enabled) and `.csproj` are unchanged.

## How it was done
`BadScoutWatcherPlugin` is now a `partial class` split by topic (this keeps every private member and nested type reachable, so no access modifiers changed). The Harmony patch classes keep their original namespaces (`AntiCheatMovementPatch` in `BadScoutWatcher`, the rest in the global namespace). Code was moved by exact line ranges, not retyped.

## Only textual changes
1. `public class BadScoutWatcherPlugin` -> `public partial class BadScoutWatcherPlugin` (core file).
2. Each file repeats the same 11 `using` lines plus the namespace/class wrapper.
3. Blank lines only were added or collapsed at join points.

## Verification performed (inspection only)
- Every original non-blank line appears in the new files exactly as often as before (multiset compare: 0 differences, apart from the `partial` keyword and re-emitted wrappers/usings).
- No line is duplicated or dropped; the 132 method declarations in the original match the 132 found in the new files.
- Braces balance in every file.
- **NOT compiled.** No .NET SDK or game assemblies were available where this was produced, so a Visual Studio build is the first real compile check.

## Where everything went


| New file | Purpose | Types | Methods moved here |
|---|---|---|---|
| `BadScoutWatcherPlugin.cs` | Plugin entry point: metadata, constants, lifecycle (Awake/Update/OnDestroy). | BadScoutWatcherPlugin | Awake, Update, OnDestroy |
| `Configuration/PluginConfig.cs` | BepInEx ConfigEntry declarations (bound in Awake). | BadScoutWatcherPlugin | (fields only) |
| `Networking/PhotonCallbacks.cs` | IInRoomCallbacks implementation and callback-target registration. | BadScoutWatcherPlugin | OnEnable, OnDisable, OnPlayerEnteredRoom, OnPlayerLeftRoom, OnRoomPropertiesUpdate, OnPlayerPropertiesUpdate, OnMasterClientSwitched |
| `Players/PlayerData.cs` | Per-player record types (Offense, PlayerData). | BadScoutWatcherPlugin, Offense, PlayerData | (fields only) |
| `Players/PlayerMonitor.cs` | Player registry, lobby polling, actor/character lookup and cleanup. | BadScoutWatcherPlugin | ResolvePlayerCharacter, PollPhotonLobbyPlayers, GetNetPlayerByActor, GetOrCreatePlayerData, GetPlayerDataByActor, CleanupDisconnectedPlayers |
| `Players/PlayerFlags.cs` | Flagging, suspicion points, warning banner and monitor logging. | BadScoutWatcherPlugin | FlagPlayer, ShowNoticeBanner, GetCompactWarningCause, LogMonitoringStarted, LogMovementDetectorFailure |
| `Players/PlayerActions.cs` | Host checks, per-player voice mute and host kick. | BadScoutWatcherPlugin | IsPlayerHost, ApplyVoiceMuteState, RefreshMutedPlayers, RPC_KickPlayerCommand, ExecuteKick |
| `Detection/MovementDetection.cs` | Character-state helpers used by movement/airborne/landing detection. | BadScoutWatcherPlugin | TryGetCharacterData, TryGetPeakGrounded, IsFlightExempt, TryGetPeakInjury, IsLandingExempt, IsRecentlyWarped |
| `Detection/AirborneDetection.cs` | Airborne timer and snapback logic. | BadScoutWatcherPlugin | UpdateAirborneSnapbacks |
| `Detection/AntiFlingDetection.cs` | Anti-fling recovery and collision guard. | BadScoutWatcherPlugin, AntiFlingCollisionPair, AntiFlingCollisionState | UpdateLocalAntiFlingRecovery, ActivateAntiFlingSnapback, GetAntiFlingPairKey, UpdateAntiFlingCollisionGuard, RestoreAntiFlingCollisions, RestoreAllAntiFlingCollisions |
| `Detection/ItemDetection.cs` | Item spawn/drop/inventory event tracking and origin attribution. | BadScoutWatcherPlugin, ItemOriginRecord | MonitorPlayerInstantiation, MonitorNetworkInstantiation, RecordSpawnAfterBackpackData, GetItemGuid, GetItemGuid, GetItemInstanceData, MonitorItemInstanceData, RememberBackpackContents, GetBackpackContentGuids, GetBackpackContentGuids, IsRecentBackpackContent, RememberItemOrigin, TryGetItemOrigin, MonitorDrop, HasItemToDrop, HasItemInDropSlot, GetItemDataInDropSlot, MonitorDropFromCharacterItems, CaptureInventoryItemGuids, AddInventoryItemGuid, GetInventoryOwner, MonitorInventoryAdd, MonitorInventorySync, RecordInventoryAdditionByOrigin, TryMarkRecentInventoryGuid, RecordUnattributedInventoryChange, RecordAttributedInventoryChange |
| `Detection/ItemFloodDetection.cs` | Item-flood thresholds, lag guard, Anti-Item Flooding deletion. | BadScoutWatcherPlugin, FloodItemRef | RecordItemActivity, RecordItemDropActivity, HandleItemFloodResponse, TrackFloodItem, IsFloodDeleteActive, StartFloodDeletion, ExtendFloodDeletion, DeleteFloodItem, UpdateLagState, IsLagging, IsRoomHost, PruneItemFloodWindow, ResetExpiredItemFloodWindows, TryDeleteFloodedItem, VerifyFloodItemRemoval |
| `UI/BadScoutWatcherUI.cs` | OnGUI entry, window layout, cursor state, UI state fields. | BadScoutWatcherPlugin | UpdateCursorState, OnGUI, DrawWindowContent |
| `UI/UIStyles.cs` | GUIStyle/texture creation, deferred style rebuild, custom toggle. | BadScoutWatcherPlugin | InitStyles, CreateRoundedTexture, RebuildUIStyles, ApplyPendingStyleRebuild, DrawCustomToggle |
| `UI/LobbyPage.cs` | Lobby page drawing and threat bar. | BadScoutWatcherPlugin | DrawLobbyPage, DrawThreatBar |
| `UI/SettingsPage.cs` | Settings page drawing. | BadScoutWatcherPlugin | DrawSettingsPage |
| `UI/ColorPicker.cs` | HSV color picker (wheel, field, hex input). | BadScoutWatcherPlugin | GetSelectedPickerColor, SyncPickerFromSelectedColor, DrawThemeColorPicker, HandleColorPickerPointer, ApplyPickerHSVColor, SetSelectedPickerColor, FormatPickerHex, TryParsePickerHex, EnsureHueWheelTexture, UpdateSaturationBrightnessTexture, DrawPickerMarker |
| `Utilities/LobbyLogger.cs` | Dated per-lobby log files. | LobbyLogger | Tick, StartSession, EndSession, PlayerJoined, PlayerLeft, Record, Write, DisplayName, IdOf, ReportFailure |
| `Patches/MovementPatch.cs` | Harmony patch: CharacterSyncer.OnDataReceived movement checks. | AntiCheatMovementPatch | Postfix |
| `Patches/InventoryPatches.cs` | Harmony patches: Player.AddItem / SyncInventoryRPC. | AntiCheatInventoryAddPatch, AntiCheatInventorySyncPatch | Postfix, Prefix, Postfix |
| `Patches/ItemPatches.cs` | Harmony patches: item origin, spawn and drop RPCs. | AntiCheatItemOriginPatch, AntiCheatItemSpawnPatch, AntiCheatDropSlotState, AntiCheatDropItemRpcPatch, AntiCheatDropItemFromSlotPatch | Postfix, TargetMethod, Postfix, Prefix, Postfix, Prefix, Postfix |
| `Patches/LandingInjuryPatch.cs` | Harmony patch: landing injury exemption tracking. | AntiCheatLandingInjuryPatch | TargetMethod, Postfix |
| `Patches/RpcShieldPatch.cs` | Harmony patch: RPC rate shield and sender attribution. | AntiCheatRpcShieldPatch, RpcRateWindow | TargetMethod, Prefix, Finalizer, AllowWithinRate, Reject, ForgetActor |



Global-namespace patch files: `Patches/InventoryPatches.cs` (AntiCheatInventoryAddPatch, AntiCheatInventorySyncPatch), `Patches/ItemPatches.cs` (AntiCheatItemOriginPatch, AntiCheatItemSpawnPatch, AntiCheatDropSlotState, AntiCheatDropItemRpcPatch, AntiCheatDropItemFromSlotPatch), `Patches/LandingInjuryPatch.cs`, `Patches/RpcShieldPatch.cs`.

## Opening / building in Visual Studio
1. Copy this folder's contents over your project folder (next to `BadScoutWatcher.csproj`).
2. **Delete the old `Class1.cs`**, otherwise every type is defined twice (CS0101/CS0111).
3. The SDK-style `.csproj` includes `**/*.cs` automatically; no edits needed. The `HintPath`s are your original ones - fix them if your install paths differ.
4. Build (Release), copy `BadScoutWatcher.dll` to `BepInEx/plugins`.

## Behavior changes
None intended. Things to know:
- Static fields now live in different files; their initializers are independent of each other, so order does not matter.
- Your file does not contain the extra deletion hardening I wrote earlier (`PendingFloodDeletes`, `ProcessFloodDeletionQueue`); it was not re-added because this was a preserve-behavior refactor.
- Whether Anti-Item Flooding now detects spam from your MX mod (your new send-timestamp / `IsSpawnedByOtherPlugin` logic) is unverified and was not touched.

## Testing checklist (in PEAK)
- [ ] Plugin loads, `Harmony patches registered.` appears in the BepInEx log, no errors.
- [ ] F2 toggles the UI; window position, tabs, colors, opacity sliders, corner roundness, Color Picker and checkbox spacing look the same as before.
- [ ] Lobby page lists all players with threat bars; Settings page toggles persist after restart.
- [ ] Player join/leave updates the list; lobby log file appears in `BepInEx/BSWLobbyLogs`.
- [ ] Mute mutes only the selected player; unmute restores voice.
- [ ] Kick (as host) removes only the selected player; Auto-Kick behaves as configured.
- [ ] Item flood (6 events in 0.5 s) flags the right player, not the host; Anti-Item Flooding (Host) deletes only new spam items.
- [ ] Airborne/anti-fling snapback and landing-injury exemption behave as before.
- [ ] RPC shield warnings still appear for abnormal RPC rates; normal gameplay RPCs are unaffected.
