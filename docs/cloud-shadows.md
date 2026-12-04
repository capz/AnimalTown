# Cloud shadows

> The automated Dolphin capture commands in this document apply to the [archived source revision](https://github.com/capz/AnimalTown/tree/1a8c0b7dc9682544f0aae204a77c8fa7323941ae).

See the [native seasonal test captures](screenshots/seasonal-shadows/README.md)
for the four-season comparison, raw screenshots and capture provenance.

Clouds, cliffs, trees, buildings and villagers use the same coverage union and
shadow tint: RGB (35,49,66), with maximum opacity 66/255. Winter clouds use a
lower peak of 33/255; other casters retain their existing intensity. Coverage combines by
maximum, so a cloud passing over another shadow does not darken it twice.
There is no separate cloud material, ambient tint, GPU cloud texture or TEV
program. Receiving ground, caps and opaque water sample the shared map in their
four-stage TEV footer. Indoors retain their actor shadows without outdoor clouds
or cliffs.

**Debug / testing → Clouds: On/Off (session)** switches with Left/Right or A.
Off releases the separately charged 4 KiB pattern and 32 KiB composite field,
clears the managed motion staging, and samples the existing static field directly.
Actor pages, cliffs, lamps and ordinary shadows remain owned by their shared
cache. On recreates the cloud resources; an allocation refusal leaves clouds off.
The choice is session-only and does not change saves or console preferences.

The periodic 64×64 I8 cloud pattern occupies 4 KiB in the charged cloud
buffer. Autumn retains the original heavy cloud coverage, 32-metre repeat and
contrast. Spring removes density levels below 96 and remaps the remaining
96–255 range; summer removes levels below 176 before applying its narrower
64-level transition. This opens more clear ground instead of merely fading the
same cloud footprint. On the shared mask, coverage above 10% of peak is about
69% in autumn, 47% in spring/winter and 26% in summer, before terrain sampling.
Summer retains the hardest edges and the shared 66/255 maximum. Winter uses
the same density cutoff as spring, stretches the mask to a 64-metre repeat and
halves its opacity: transitions span twice the world distance without a blur
texture. Its proportional coverage matches spring despite the larger clouds.
Drift remains 0.6 / 0.3 m/s in every season, independent
of camera motion, terrain bending and landscape debug animation settings. The
former 128 m repeat at 0.18 / 0.09 m/s made soft patches look like uniform dimming
through the gameplay camera. Animation reuses one six-float managed array:
normalized drift, repeat distance, edge width, opacity and density cutoff. The calendar season,
season preview and forced terrain-season setting all use the same selection.
Season changes dirty the existing cloud composite; no pattern is regenerated,
and static lamp/cliff data is retained. The native style parameters fit existing
allocation padding, keeping the clouds-on host allocation at 439,328 bytes. Managed
staging uses six floats (24 bytes); no per-frame allocation, texture or draw is
added. The cutoff/contrast are combined once on a style change, so each sampled
texel still needs only one contrast multiply and bias add.

The static terrain field and moving composite each use 256×128 IA4 (32 KiB).
The low nibble holds shadow coverage and the high nibble holds lamp coverage.
Together they occupy 64 KiB, with one texel per metre and filtering gutters.
The composite scales the cloud mask
with bilinear sampling, takes the maximum with cliff coverage, and merges into
existing 32×32 object/actor pages. Existing GPU bilinear filtering softens edges;
there is no extra draw call, blur texture or caster/page slot.

Drift is quantized to one eighth of a world metre, so the global field and affected
pages refresh only when that phase changes, rather than every rendered frame.
Vacated cloud coverage is restored from static data, avoiding trails. The global
update is bounded; actor-page work retains its own deadline. The native allocation
is 439,328 bytes with clouds on in the host ABI, below 512 KiB, including local-light staging.
The old separate 4 KiB GPU cloud mask/effect is removed. These are
allocation measurements, not whole-game MEM1 or hardware frame-time measurements.

Outdoor cloud cover and cast shadows follow the console clock. The Classic
schedule fades them in from 05:30 to 07:30 and out from 17:00 to 19:30. Lamps
follow the inverse fade and reach full strength overnight. The shared shader scales shadow
opacity, so cliffs, scenery and villagers fade together without changing their
coverage or rebuilding every shadow page as the clock advances. Static ground
light pools and dynamic model lights keep their existing rendering paths.

**Start → Settings → Daylight location** chooses the schedule for the whole
town. By location uses the selected city's coordinates and date-specific UTC
offset while offline, so set the GameCube clock to that city's local time.
The panel previews sunrise and sunset for the console date. Apply updates the
current session and the normal Save actions keep the shared choice.

The game samples a single local clock snapshot. It interpolates the solar terms
at neighboring UTC midnights and updates tint, lamp strength and shadow opacity
on minute changes. The lighting curve follows solar elevation through civil
twilight and the apparent horizon, including at polar locations with no crossing.
The game calendar still rolls over at 06:00 local. The city table is compiled from
IANA tzdb 2026f for the console RTC's 2000–2099 range. Regenerate the table with
`tools/generate-daylight-zones.py` and a compiled IANA zoneinfo directory.

At full darkness, cloud coverage is removed once and wind stops dirtying the
cloud field. Sunrise resumes the current wind position and season style beneath
the same gradual shadow fade. Indoor contact shadows retain their room lighting.
This adds no texture, render target or mask storage; the charged native shadow
allocation with clouds on remains 439,328 bytes in the host ABI. Clock gains are scalar state.

The former title shadow/cloud-cover options, L+R+Z+Y lighting cycle and
L+R+D-pad Right cloud cycle remain retired. The new session-only Clouds row
does not reuse their saved fields. Villager rim lighting has been removed.

Release CI captures 12:00, 06:30, 18:00 and 20:00 from the same ISO. Native
shader/coverage tests check all fade levels, absence of night shadows, surviving
lamps, quiescent sleeping clouds, sunrise restoration and unchanged alpha.
Screenshots and reports are kept in the `daylight-COMMIT` Actions artifact and
the Depot ZIP's `release/daylight-*` files, bound to the verified ISO hash.

`tools/test-changes.ps1` covers cloud packing, repeat seams and scrolling, native
maximum composition, drifting/restored coverage, shared intensity, page gutters,
indoor isolation, bridge input validation, GPU dimensions/UVs and alpha retention.
`tools/iso-smoke.py --cloud-shadows --dsp-hle` captures stationary clouds twenty
seconds apart, menus, interiors and return outside. Its fresh-card save assertions
still predate consolidated record storage; use a disposable existing saved town
and the real resume UI for visual acceptance until that helper is migrated.

For visual acceptance, keep the camera stationary: distinct light and shaded
patches should move across the ground. Check cliff/ramp and actor overlaps for
unchanged maximum darkness, and check interiors for absence of cloud motion.
Physical GameCube visual quality and timing remain unverified.
