# «Как в игре» vs the game

## Checks (Task 11)

- Tests: `dotnet run --project tests/RenderLook -c Release` → ALL PASS (35 tests).
- All 7 apps build: errors 0.
- «Обычный» vs the Task 1 baselines (`shots.py` + `compare.py`, rule from Task 1: median 0, mean shift ≤ 0.5/255, ≤ 8% pixels):
  all six shots OK; the most-changed pixels are streaming/animation (downtown_12 4.35%, vespucci_12 3.08%, mean shift ≤ 0.08).
- Review Focus 4: 10 switches «Обычный» ↔ «Как в игре»: VRAM 264.9 → 266.8 (game, AO textures) → 264.9 MB; a resize in the game look
  recreates the AO textures (275.7 MB at the new size, freed on leaving).
- Review Focus 5: with «Deferred shading» and «HDR rendering» off, «Как в игре» renders deferred + HDR (luminance 4.35, EV −2.6
  downtown 12:00), the user's checkboxes stay off and are still off after going back to «Обычный».

## Side by side

| Place | CodeWalker «Как в игре» | The game (max settings) |
|---|---|---|
| Downtown, EXTRASUNNY 12:00, camera −150, −800, 40 (distance 120, heading 20, pitch −20) | ![](2026-12-17-game-look/cw_downtown_extrasunny_12.png) | to add: the owner's screenshot |
| Agroprom, `stalker_default`, OVERCAST 12:00 (stalker-graphics resource), camera −1000, −1000, 860 (distance 200, heading 45, pitch −20) | ![](2026-12-17-game-look/cw_agroprom_overcast_stalker_12.png) | to add: the owner's screenshot (hour and point from the owner) |

## Known differences / what to calibrate from the game shots

- **Fog**: the density / falloff / haze scales (`GameLookParams.FogDensityScale`, `FogHazeDensityScale`, `FogFalloffScale`, `FogNearFarRate`) are
  reconstructed; OVERCAST and `stalker_default` look very thick from high up (the Agroprom frame). Tune against the game frame.
- **AO**: one SAO pass, intensity 0.25, raised to `ssao_inten × ssao_cp_strength` (2 for vanilla); the game's CP/QS mixes are not reproduced.
- **Lamps**: falloff shape and spot cone as in the game; k = the falloff exponent and the brightness scale are reconstructions
  (`2026-12-17-lamps-vs-game.md`).
- **Not fogged**: forward (alpha) geometry and the sky.
- **Exposure**: CPU EV from a one-frame-late luminance readback.
