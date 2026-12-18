# Lamps: CodeWalker vs the game

Compared `LightPS.hlsli` (`DeferredLight`, `DeferredLODLight`, `GetAttenuation`) with the game's
`point.fxc` / `spot.fxc` pixel shaders (`PS_pointCM_standard`, `PS_pointCM_instanced`, `PS_spotCM_standard`,
`common/win32_40_final` in gta-shaders).

## Falloff (different; the game look now uses the game's shape)

| | CodeWalker («Обычный») | The game |
|---|---|---|
| distance term | `saturate((1 - d) / (1 + d² · exp))`, d = dist / R | `x / (k + (1 - k) x)`, x = `saturate(1 - dist² / R²)` |
| k | — | `deferredLightParams[7].x` (instanced: per-instance `v4.y`), set on the CPU |

The game's curve reaches 0 at R smoothly (x falls as 1 - d²), CodeWalker's ends linearly.
The CPU mapping from the light's falloff exponent to k is not in the shaders; the game look takes **k = falloff exponent**
(a reconstruction: it keeps CodeWalker's direction — a bigger exponent falls off sooner — and gives similar values,
e.g. d = 0.3 R: game-shape 0.56 / 0.14 for exponent 8 / 64, CodeWalker 0.41 / 0.10). To calibrate against game screenshots.

## Spot cone (different; the game look uses the game's)

CodeWalker: linear in the angle between inner and outer. The game: `saturate(dot(-L, dir) · scale + offset)`, linear in the cosine
(`deferredLightParams[5].zw`, taken as 1 / (cos inner - cos outer) and -cos outer · scale).

## Brightness (not changed)

- The game: colour = `deferredLightParams[3].xyz × [3].w` (colour × intensity), then × a global (`cb2[13].z`, set on the CPU).
- CodeWalker: `Colour = rgb × 2 · intensity / 255` for lights, `rgb × a × 96` for LOD lights.
- Neither the packing of `[3]` nor the global is visible in the shaders, so the scale stays as it was; the game look only squares the albedo
  (as the game does) and fogs the lamps.

## Diffuse/specular (not changed, a follow-up)

The game's lamps use the same model as its sun: `kd = 1 - specInt · F(N·V)` (Schlick, f0 0.02) and normalized Blinn-Phong with
power `3 · min(p, 500) + 558 · max(p - 500, 0)` from the G-buffer; CodeWalker's lamps keep their own `exp(10 · R·L)` highlight.

## Culling plane

Both cull by a plane (`deferredLightParams[6]` / `InstCullingPlane*`); unchanged.
