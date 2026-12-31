# AnimalTown terrain transition atlases

16 opaque PNG atlases grouped by center material. Each center has spring grass, fall grass/leaves, winter snow, and sand borders. The borders have visible organic fringes, contact shadows, snowbanks, or raised sand lips.

| Center material | Atlas folder |
| --- | --- |
| terracotta | [atlases](terracotta/atlases/) |
| water | [atlases](water/atlases/) |
| sand | [atlases](sand/atlases/) |
| stone_pavement | [atlases](stone_pavement/atlases/) |

Each atlas is **768 x 768 pixels**, containing a **3 x 3** layout of **256 x 256** slices. No gutters, labels, or guides occur in the actual atlas files. Coordinates start at the top-left.

```text
top_left      top       top_right
left          center    right
bottom_left   bottom    bottom_right
```

Slice origins are x/y = 0, 256, 512. Use standard nine-slice **stretch** mode: preserve the corners, stretch top/bottom horizontally, left/right vertically, and center along both axes. These are continuous illustrations; opposite slice edges are not designed for repeat tiling. Stretching also stretches texture features within the extended slices.

The road study uses the [spring pavement preview](stone_pavement/previews/spring_preview.png).
