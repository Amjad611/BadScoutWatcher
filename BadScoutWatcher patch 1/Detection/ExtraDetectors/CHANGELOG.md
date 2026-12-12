# Changelog - Extra Detectors

## October 21 - first version of the ExtraDetectors folder

New folder `Detection/ExtraDetectors/`, built from the detector files you supplied.

### Core/
- Shared detector types: Hit, Sample, VoiceBlock, RpcFacts, Clock, ISampleDetector, IVoiceDetector, VoiceAnalysis.
- Copied unchanged, except nullable annotations (`Hit?`) and block-style namespaces for C# 9.

### Detectors/ (the detector classes from this day)
- Movement: Teleport, Speed, Flight, Noclip, Super jump, Landing, Walking on air (GroundedInAir), Defying gravity (Gravity), Nonstop.
- Combat/physics: Fling, Force spam.
- Needs: Stamina, Hunger.
- Voice: Earrape, Not speech.
- Logic compared against the supplied files, identical apart from nullable annotations.

### Engine/
- `ExtraDetectorEngine`: runs the detectors per remote player and turns hits into normal BadScoutWatcher flags (threat score, offense list, banner, lobby log, auto-kick).
- `GameSampler`: builds a Sample from PEAK's movement packet and the remote Character.
- `VoiceTap`: listens to the remote voice AudioSource and feeds VoiceAnalysis.
- `ExtraDetectorCatalog`: defaults, descriptions, severity and points.
- `ExtraPlayerState`, `GameFields`: helpers.

### Config and hooks
- `DetectorConfig.cs`: one switch per detector in the "Extra Detectors" section.
- `ExtraDetectorPatches.cs`: Harmony hooks on JumpRpc, WarpPlayerRPC, RPCA_ReviveAtPosition, RPCA_AddForceToBodyPart, RPCA_AddForceAtPosition. A missing game method is skipped, not failed.
- Small edits to BadScoutWatcherPlugin.cs, MovementPatch.cs, PhotonCallbacks.cs, PlayerMonitor.cs, SettingsPage.cs. Nothing removed.
- Settings page: Enable all / Disable all and one switch per detector.

### Defaults and safeguards
- All detectors on by default.
- Movement checks pause during lag and long packet gaps, and reset on warps, revives and checkpoint teleports.
- Exemptions: balloons, parachute, jetpack, parasol, low gravity, tornado, cannon, bouncers, invincibility, and similar.
- Downed, carried or hauled players are ignored.
- Weaker checks need two sightings within two minutes. Per-player cooldown 10 s (strong) or 30 s (weak).
- Hunger stays quiet until statuses are seen to change.
- Force spam counts per shoved player and ignores the host, rescue hooks and creature/hook hauling.
- Thresholds: Teleport 30 m, Speed 18 m/s for 2 s, Flight 12 s, Landing 35 m, Noclip 1.0 m. Points per flag 2-15.

### Note
- Not compiled where it was built. Build in Visual Studio first.
