# Adjusting the specter character

Open [PointCloudViewer.unity](../Scenes/PointCloudViewer.unity) and find `SampleCharacter1` in the **Hierarchy**. In the **Project** window, open `Assets/ParticleWorld/Materials`, select a material and change its settings in the **Inspector**. Check the **Game** view for bloom. Use Play mode to judge the motion.

## Quick controls

| I want to… | Where to look | What to change |
| --- | --- | --- |
| Brighten just the outline | [SpecterRim.mat](../ParticleWorld/Materials/SpecterRim.mat) | Raise **Contour Brightness**. Keep **Contour Width (mm)** fixed. |
| Hide the outline | SpecterRim | Set **Contour Width (mm)** to `0`. Restore it to `6.5` to show it again. |
| Show fewer particles | [SpecterMovingPoints.mat](../ParticleWorld/Materials/SpecterMovingPoints.mat) | Lower **Visible Fraction**. Try `0.5` for roughly half, or `0` to hide all points. |
| Stop the particles drifting | SpecterMovingPoints | Set **Motion Speed (cycles/sec)** to `0`. The points still follow the rig. |
| Switch the chest light off | Hierarchy → `Specter Heart Light` | Clear the active checkbox at the top of the Inspector. This keeps the material settings intact. |
| Keep just the core or halo | [SpecterHeartLight.mat](../ParticleWorld/Materials/SpecterHeartLight.mat) | Toggle **Light Core** and **Bloom Halo** independently. |
| Change glow across the scene | Hierarchy → `Specter Bloom` → **Volume** → **Bloom** | Adjust **Intensity**. Disable the GameObject to turn off this volume. |

**Restoring the look.** The tables below record the values saved in this project. Unity’s material **Reset** can give different values. Colors are approximate hex values for the color picker. Material edits affect every renderer that shares that asset and can persist after Play mode. Duplicate and assign a material first if you want a separate look for one character or body part.

## Contour and transparency

Select **SpecterRim**. The contour follows the outer silhouette. Its colors blend according to which way the edge faces on screen.

| Inspector control | Saved value | Range | Effect |
| --- | --- | --- | --- |
| Left Contour | `#ED8CFF` | RGB | Violet on left-facing edges. |
| Right Contour | `#73D1FF` | RGB | Blue on right-facing edges. Match the left color for a single-color outline. |
| Contour Width (mm) | 6.5 | 0–12 | Thickness. A small minimum on screen keeps the edge visible at a distance. |
| Contour Brightness | 7.53 | 0–12 | Emission along the edge. Higher values can also produce more bloom. |

Leave [SpecterSilhouetteMask.mat](../ParticleWorld/Materials/SpecterSilhouetteMask.mat) in place. The body, suit and shoes use **SpecterRim** in material slot 0 and **SpecterSilhouetteMask** in slot 1. The mask keeps the outline out of the interior. A brightness of zero can leave a black edge, so use width zero to hide it.

If the body looks filled in, try lowering **Visible Fraction** or **Disc Diameter (mm)** first. If only the chest looks too bright, lower **Halo Brightness**.

## Moving surface particles

Select **SpecterMovingPoints**. The character uses three skinned point meshes. Search the Hierarchy for `Moving Points` to toggle `Body - Moving Points`, `Suit - Moving Points` or `Shoes - Moving Points` individually. The environment point cloud has its own controls.

| Inspector control | Saved value | Range | Effect |
| --- | --- | --- | --- |
| Violet Points | `#BD8CFF` | RGB | First end of the particle color blend. |
| Ice Points | `#85DEFF` | RGB | Second end. Set both colors alike for a uniform hue. |
| Point Brightness | 5 | 0–5 | Light per point. The saved value is already at the maximum. |
| Visible Fraction | 1 | 0–1 | Proportion of the existing points shown. At `1`, all are visible. |
| Disc Diameter (mm) | 5.43 | 1–16 | Base size of each particle. Smaller discs leave more space between points. |
| Motion Speed (cycles/sec) | 0.1 | 0–2 | Base rate of the back-and-forth motion. At `0.1`, a cycle takes about 10 seconds, with some variation per point. |
| Flow Distance (m) | 0.037 | 0–0.5 | Travel along the flow direction. The saved span is 3.7 cm. |
| Flow Direction (world) | `(0.35, 1, 0.1, 0)` | X, Y, Z, W | World-space axis. Try `(0, 1, 0, 0)` for vertical motion. The shader normalizes XYZ and ignores W. |
| Swirl Radius (m) | 0.0231 | 0–0.15 | Adds sideways motion in the world XZ plane. Set to `0` for motion only along the flow axis. |

For a **gentler drift close to the surface**, try speed `0.06`, flow distance `0.015` and swirl radius `0.005`. Speed controls how fast the particles move. Distance and swirl control how far they stray.

## Heart light

Select **SpecterHeartLight**. The `Specter Heart Light` object follows the `spine01` chest bone. To reposition it, select that object and use the Move tool in the Scene view. Use the radius controls to resize the glow.

| Inspector control | Saved value | Range | Effect |
| --- | --- | --- | --- |
| Light Core | On | On / Off | Toggles the bright center. |
| Core Color | `#FFDE73` | RGB | Tint of the center. |
| Core Brightness | 6 | 0–16 | Strength of the center and how strongly it contributes to scene bloom. |
| Core Radius (cm) | 3.2 | 0.5–6 | Size of the bright center. |
| Bloom Halo | On | On / Off | Toggles the soft glow around the center. Works with the core off. |
| Halo Color | `#FF8516` | RGB | Tint of the outer glow. |
| Halo Brightness | 2.15 | 0–5 | Strength of the local glow. |
| Halo Radius (cm) | 27 | 4–35 | Distance over which the halo fades out. |

For a **smaller light inside the chest**, keep the core on and try **Halo Radius** `16` cm and **Halo Brightness** `1.2`. For a diffuse glow with no bright center, turn **Light Core** off and leave **Bloom Halo** on.

## Scene bloom and VR

The heart’s **Bloom Halo** is local to the chest. [SpecterBloom.asset](../Settings/SpecterBloom.asset) is a global URP Volume Profile. It can soften the contour, particles, bright core and bright parts of the environment. This is why the core can still glow with **Bloom Halo** off.

Select `Specter Bloom` in the Hierarchy and expand **Bloom** in its Volume. Keep the override checkbox beside each setting enabled for changes to take effect. If needed, reveal the additional properties for **Downscale** and **Max Iterations**.

| Bloom control | Saved value | Effect |
| --- | --- | --- |
| Threshold | 1 | Raise it to limit bloom to brighter areas. |
| Intensity | 0.36 | Overall bloom strength. Try `0.2` if points blend together. |
| Scatter | 0.523 | Spread of the glow, from `0` to `1`. |
| High Quality Filtering | Off | Smoother filtering costs more GPU time. |
| Downscale | Quarter | Starts bloom at a lower resolution than Half. |
| Max Iterations | 2 | Limits the bloom passes. The available range is 2–8. |

If scene bloom is missing, check **Main Camera → Rendering → Post Processing**, the active `Specter Bloom` object, its profile and its **Weight** of `1`. The local halo can still appear when scene bloom is off.

For VR, start with the saved bloom quality settings. Smaller discs and a smaller halo reduce the number of pixels drawn. To remove an unused effect’s draw calls, disable its `Moving Points` or `Specter Heart Light` GameObjects. Check the result at the intended viewing distance in the headset.
