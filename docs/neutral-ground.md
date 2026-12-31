# Shared neutral outdoor ground

The supplied `assets/textures/environment/ground/outdoor-floor-neutral.png`
is a 64×64 grayscale source. All outdoor ground surfaces now share a single repeating
texture, including grass, water/ponds, bridges, sand, rock and paths. Their colors
come from GX material tinting, not separate colored texture copies. Indoor floors
retain their existing separate color treatment. Terrain collision, town generation
and saved terrain IDs are unchanged.

Edit `assets/terrain/terrain.json`:

```json
"neutralFloor": {
  "source": "assets/textures/environment/ground/outdoor-floor-neutral.png",
  "brightnessFloor": 0.86,
  "tints": { "grass": "#72B955", "water": "#4B9ABB" },
  "seasons": {
    "fall": { "grass": "#AD9694" },
    "winter": { "grass": "#FFFFFF" }
  }
}
```

This excerpt illustrates the controls; the repository config includes all outdoor
surface names. `tints` defines default opaque `#RRGGBB` colors. A season's entry
overrides only that surface. Grass is green in spring/summer, reddish gray in
fall, and bright white in winter. `building` is the ground fallback for building
cells and follows grass. The top-level `season` can remain `auto` (console RTC),
or be forced to `spring`, `summer`, `fall` or `winter` for development.

GX tinting multiplies a texture's brightness. To permit bright snow from a gray
source, the build creates one common grayscale master: observed luminance is
mapped to `brightnessFloor..1`. The default 0.86 keeps the pattern while allowing
white highlights and a bright winter surface. Lowering this value increases
contrast/darkness for every variant. It does not modify the original PNG or make
season-specific image copies. Changes take effect on rebuilding.

The cooker writes two shared outdoor packages. The 32×32 default includes a
16×16 mip (640 CMPR bytes). The 64×64 option includes a 32×32 mip (2,560
CMPR bytes). Each package uploads directly. The four seasonal metadata files
supply tints, and each indoor solid uses a prepacked 4×4 texture.
UVs repeat every two metres across strip and acre joins.

Transition sheets are authoring references for the alternate terrain pipeline.
The neutral floor configuration uses no nine-slice artwork.
