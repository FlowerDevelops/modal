# Modal icons: design guidelines

Modal's own icons (Settings › Advanced › Icons › Modal). They're drawn as geometry in `generate.mjs`, which checks the
rules marked **[checked]** and refuses to write an icon that breaks one. The rest are for the person drawing.

The set should read as Modal's at a glance: rounded, heavy and calm, built from squircles like Modal's own boxes and
logo, and fundamentally not another set's drawing with new corners.

## 1. Canvas

- **24 × 24 grid**, shown at 16–20 px (the sidebar uses 18). Designed for 18: check every icon there first.
- **Live area 2–22.** Everything drawn, including half of each line's width, stays inside it. **[checked]**
- **Keylines.** An icon's main form fits one of these (outer edges, not the line's centre), so different icons carry
  the same visual weight:

  | Shape | Outer size | For |
  |---|---|---|
  | Circle | 20 Ø | round things (the compass) |
  | Square | 18 × 18 | squircle containers (the face, the portrait, the cards) |
  | Portrait | 16 × 20 | tall things (the server tower) |
  | Landscape | 20 × 16 | wide things (a picture) |

  A circle is drawn larger than a square on purpose: at the same size it looks smaller.

## 2. Line

- **One weight: 2.5** (Lucide's is 2). Centred on the path, round caps, round joins. Never thinner for detail: if a
  detail doesn't fit at 2.5, the detail goes.
- **Terminals stay round** and never point at another part from close by (see gaps).

## 3. Corners: squircles

- Every corner is a **squircle corner**: one curve that leaves each straight side with no bend at all, so a corner
  flows out of its sides the way Modal's boxes do (a circular arc starts bending at once, which reads as "stuck on").
- Three radii, nothing in between (the radius of the circle a corner looks like, on the line's centre):

  | Radius | For |
  |---|---|
  | 4 | containers (squares, frames, the portrait) |
  | 1.5 | solid cores (cards, knobs, the door) |
  | 0.8 | small parts and points (the needle, a roof's peak) |

- **Concentric**: a part inside a container has a smaller radius than the container's inner edge, never a larger one.

## 4. Outline and a solid core

- Each icon is a **heavy outline plus one solid part**, the core of what it means: the door, the card you're on, the
  needle, the knob, the person. Lucide is outline only; this is what makes the set Modal's.
- **At most two solid parts**, and two only when they're the same thing twice (eyes, knobs) or one thing in two
  pieces (head and shoulders, hill and sun). **[checked]**
- **All solid, when an outline can't hold the shape.** A shape whose meaning is in narrow details (a jigsaw piece's
  pinched necks) closes up as an outline at 15 px. Draw it as one solid silhouette, its corners still squircles.
- **One shape, not two parts glued together.** Where a line runs into a solid part (an arrow's shaft into its head),
  the solid's neck is exactly the line's width and its inside corners are rounded, so the two read as one shape.
- **Small round dots are out**: a dot under 3 across is a speck at 18 px. Use a short solid bar (2.5 × 4 or more).
- **A solid part is never smaller than 2.5 across** (it would be a speck at 18 px). **[checked]**
- A solid part either **floats** (clear of every line, see gaps) or **sits on** a line (overlapping it by at least half
  its width, like a door on a floor). Never in between.

## 5. Space

- **Gap ≥ 1.75** between any two parts that don't touch: edge to edge, after line widths and round caps. **[checked]**
- **No near misses.** Parts either clearly touch (overlap by at least half a line) or clearly don't (the gap above).
  A sliver of 0–1.75 is the most common way an icon goes muddy at small sizes. **[checked]**
- **Counters** (the open space inside a form) are at least 3 across, so the form stays open at 18 px.

## 6. Form

- **Front-facing and flat.** No perspective, no tilt, no shadows.
- **Symmetrical** where the thing is; otherwise balanced around the centre (12, 12).
- **Diagonals at 45°.**
- **Fewest parts that still say it.** Two or three parts per icon; a fourth has to earn its place at 18 px. Small
  marks joined to a line (a compass's points, a sun's rays) count as detail on that line, not as parts.
- **Obvious beats clever.** Where everyone already looks for one picture (a gear for settings), draw that picture in
  Modal's way rather than a new one.

## 7. Metaphors

Modal's own pictures, chosen for what the page is in Modal rather than taken from another set:

| Page | Icon | Why |
|---|---|---|
| Home | roof floating over squircle walls, solid door on the floor | home, with Modal's squircle walls |
| Instances | a solid game card with another behind it | each instance is its own game |
| Discover | a compass ring, its four points marked, a solid needle | finding things; the ring is round because compasses are |
| Skins | a blocky face, solid square eyes | a skin's front, as Minecraft draws it |
| Screenshots | a picture: solid hill on its floor, solid sun | a picture you took |
| My servers | one squircle tower split into two units, a solid drive slot in each | a machine that runs |
| Settings | a six-tooth gear with a solid hub | what everyone looks for |
| Account | a squircle portrait with a solid person | you |

Discover's tabs (the same picture wherever that thing appears in Modal):

| Tab | Icon | Why |
|---|---|---|
| Mods | a solid jigsaw piece: knobs out on its top and right, a socket in on its left | a piece that adds on |
| Modpacks | a chest, the lid's seam across it, a solid latch | many things packed together |
| Resource packs | a squircle tile checkered with two solid squares | a texture |
| Data packs | braces around a solid block | what a data pack is written in |
| Shaders | a solid sun with short rays | light |
| Worlds | a grass block's side, the solid grass dripping over the dirt | a world, as Minecraft draws one |
| Skins, Servers | as on the sidebar | |

Actions:

| Action | Icon | Why |
|---|---|---|
| Upload, import | a solid arrowhead rising out of a squircle tray | |
| Next, Back | a round-capped shaft flowing into a swept solid head | |
| Create a skin, edit | a leaning pencil: squircle body, solid point | drawing |
| From a file | a page with its corner cut, a solid plus on it | adding a file |
| From a player | a blocky face over another behind it | their skin, copied |

## 8. Checking

- `node tools/modalicons/generate.mjs` checks the rules marked **[checked]** and stops on the first icon that breaks
  one, saying which parts and by how much.
- Then look: `snapshots --modal-icons` draws every icon at 96 px (corners and gaps) and 18 px (the real size), beside
  Lucide's, in dark and light, and the sidebar with them. An icon is done when it reads at 18 px in both themes.
