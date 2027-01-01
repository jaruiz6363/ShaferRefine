# ShaferRefine: command line

`shafer-refine` is installed beside the app. It does what the app does, for scripts and batch runs, and it can build
one lens from its surface order. The Windows installer can add it to PATH; otherwise run it from the install folder.
On Linux it is the AppImage with `--cli` first; on macOS, `ShaferRefine.app/Contents/MacOS/shafer-refine`.

```
shafer-refine layouts [options]                        every layout of air-spaced singlets, then real glasses, then refinement
shafer-refine build  --order "<surfaces>" [options]    build one lens from its surface order (as the app prints it)
shafer-refine search --order "<surfaces>" [options]    try every catalog glass where the order says *
shafer-refine --help
```

Options are `--name value`; a name alone is a flag. Numbers use a decimal point. Check the spelling of options: one
the program does not know is ignored.

---

## layouts

```
shafer-refine layouts --efl 150 --fno 5.6 --hfov 8 --color 50 --refine --out results
```

The same search as **Run** in the app: every layout of 1 to `--elements` air-spaced singlets optimized with model
glasses at the design wavelength; then, with `--color N`, the best N layouts (and the best of each size) given real
glasses and their color corrected; then, with `--refine`, the best lenses refined.

**Unlike the app, the limits are in focal lengths, not millimeters, and the color and refinement stages are off unless
`--color` and `--refine` are given.** At 150 mm, `--min-bfl 0.1` is 15 mm.

### The lens and the layouts

| Option | Default | Meaning |
|---|---|---|
| `--efl` | 150 | Focal length. |
| `--fno` | 5.6 | F-number. |
| `--hfov` | 8 | Half field, degrees. |
| `--lambda` | 0.5875618 | Design wavelength, µm. Given a list, the middle one. |
| `--min-elements`, `--elements` | 1, 5 | Fewest and most elements. |
| `--index` | 1.45,1.80 | Model glass index range. |
| `--starts` | 4 | Starts optimized per layout; the best is kept. |
| `--screen` | 256 | Candidate starts judged per layout, half from a wide range; the best `--starts` that differ from each other are optimized. 0 takes the first random draws that can be built instead. |
| `--trials` | 0 | Give that many candidates `--trial-iterations` (8) each first, and optimize the best `--starts` of them fully. Slower, a little better. |
| `--top` | 50 | Layouts listed and written to the CSV. |
| `--mag` | infinity | A finite object at this magnification, negative: a real, inverted image. `--mag -1` is 1:1. |
| `--track` | none | With `--mag`: scale each lens to this object-to-image distance, mm, instead of to `--efl`. |
| `--field-height` | off | With `--mag`: `--hfov` is the object's height, mm, instead of an angle. |
| `--max-working-ratio` | 1.5 | With `--mag`: each lens's working f-number must be within this times N(1 − m); 0 for no limit. |
| `--engine` | auto | `native` (the C++ kernel), `managed` (the C# code), or `auto`: the kernel if it loads. The console says which ran. |

#### A finite object

With `--mag`, the object is at the distance that gives that magnification. The lens is scaled to `--efl`, or with
`--track` to the object-to-image distance. Refinement holds the magnification and the same focal length or distance.
`--fno` is still the f-number at infinity, as a lens is marked: the entrance pupil is `--efl`/`--fno` across. The cone
at the image is slower, about N(1 − m) (f/11.2 at 1:1 for f/5.6), and the Airy radius in the tables is taken at that.
Each exported lens's line gives its own working f-number, the object's distance, the object-to-image distance and the
focal length.

Without `--max-working-ratio`, the search finds lenses whose entrance pupil is very far away, so the cone from each
object point is nearly closed. Such lenses show tiny spots but pass little light.

With `--track` and no `--efl`, the limits in focal lengths are measured in a thin lens's focal length for that distance
and magnification, −m·track/(1 − m)²: 150 mm for 1:1 over 600 mm. Give `--efl` to measure them in another length.
`--max-length` is from the first vertex to the image, without the object's distance. With a finite object, a first
element aplanatic on both faces (AA) is allowed too: 4^N·(N+1) layouts for N elements.

### The limits

| Option | Default | Meaning |
|---|---|---|
| `--max-distortion` | 1 | Percent, at full field. |
| `--max-length` | 2 | First vertex to image, focal lengths. |
| `--min-bfl` | 0.1 | Back focus, the air path, focal lengths. |
| `--min-center` | 0.01 | Element center thickness, focal lengths. |
| `--min-edge` | 0.005 | Element edge thickness, focal lengths. |
| `--min-air` | 0.005 | Air space on the axis, focal lengths. |
| `--min-air-edge` | 0.005 | Air space between elements across their shared height, focal lengths. |
| `--max-cra` | off | Largest chief ray angle at the image, degrees, either sign. |
| `--cover GLASS,T[,GAP]` | none | A cover glass: `SCHOTT:N-BK7,1.1,0.5` is 1.1 mm of N-BK7, its back face 0.5 mm (the default) from the image. Thickness and gap in mm. |

### Real glasses and color

| Option | Default | Meaning |
|---|---|---|
| `--color N` | off | Give the best N layouts, and the best of each size, real glasses. N is required: `--color 50`. |
| `--color-lambda` | 0.4861327,0.5875618,0.6562725 | Wavelengths for color, µm. One wavelength gives each element the nearest single glass, no buried surfaces. |
| `--vendors` | SCHOTT,OHARA,HOYA,SUMITA,CDGM | Catalogs to choose from. |
| `--common` | off | Common glasses only (preferred, or melt frequency 1 or 2). |
| `--glass-tol` | 0.03 | A real glass's index may differ from the model glass's by this much. |
| `--buried-tol` | 0.01 | The two glasses either side of a buried surface may differ in index by this much. |
| `--abbe-split` | 10 | ... and must differ in Abbe number by at least this much. |
| `--color-keep` | 16 | Glass choices optimized by real rays per layout. |
| `--color-rounds` | 1 | Rounds of choosing glasses. Later rounds choose again for the thicknesses each lens was optimized to. |

### Refinement

| Option | Default | Meaning |
|---|---|---|
| `--refine [N]` | off (N 100) | Refine the best N lenses and the best of each size: of the color stage if it ran, the best glass choice of each layout; otherwise of every layout within the limits, not only `--top`. |
| `--refine-weights` | 1000,100,10,1,0 | The penalty on moving each surface's sag at its rim from the Shafer lens, lowered step by step. At weight 1, moving one surface by its whole rim height costs as much as the Shafer lens's whole spot. The last, 0, frees the radii entirely. |
| `--refine-iterations` | 60 | Levenberg–Marquardt iterations per weight. |
| `--refine-radii-only` | off | Hold the thicknesses, air spaces and model indices; move only the radii. |

### Output

| Option | Default | Meaning |
|---|---|---|
| `--out` | results | Output folder. |
| `--export` | 5 | Lenses written: the best N layouts and the best of each size; with `--color`, the best N colored lenses; with `--refine`, the best N refined lenses. |
| `--catalogs` | the installed catalogs | A folder of `.agf` glass catalogs. |

Written to `--out`:

| File | What |
|---|---|
| `layouts.csv` | The ranked layouts with model glasses: spot by field, distortion, length, indices, surface order. |
| `rank001_<layout>\` | The exported model-glass lenses, six formats each. |
| `color\color.csv` | Every lens with real glasses, ranked: spot, color, distortion, length, back focus, chief ray angle, glasses, surface order. |
| `color\color001_<layout>\` | The exported lenses with real glasses. |
| `refine\refine.csv` | The refined lenses, ranked, a row for every step of each one's path: weight, spot by field, distortion, length, whether within the limits, each surface's change of sag, surface order. |
| `refine\refined001_<layout>\` | The exported refined lenses. |

The console prints the refined lenses' table and the path of the best one, weight by weight. It also prints each
exported lens's spot as traced by AberrationCalculator, as a check on the search's own trace.

### Examples

```
shafer-refine layouts --color 50 --refine
shafer-refine layouts --fno 8 --hfov 10 --max-cra 3 --cover SCHOTT:N-BK7,1.1 --color 50 --refine --out f8-telecentric
shafer-refine layouts --elements 4 --refine 200 --out model-glass-refined
shafer-refine layouts --elements 4 --color 10 --color-lambda 0.5875618 --refine --out mono
shafer-refine layouts --mag -1 --field-height --hfov 12 --color 50 --refine --out one-to-one
shafer-refine layouts --mag -0.25 --track 500 --hfov 10 --color 50 --refine --out quarter-500mm
```

---

## build

```
shafer-refine build --order "S air 29.0, A SUMITA:K-LaFK50 39.6, C air 29.8, ..." --efl 150 --fno 5.6 --hfov 8 --export lens
```

Builds one lens from its surface order: the text under the drawing in the app, the `order` column of the CSVs, or one
written by hand. A Shafer lens's radii follow from the roles, so its order needs no radii; a refined lens's order gives
every radius as `F=`. It prints the prescription, the Seidel sums surface by surface (each concentric surface should
show no coma, astigmatism or distortion, each aplanatic one no spherical aberration, coma or astigmatism), and the
real-ray spots, and with `--export` writes the lens files.

Give the same `--efl`, `--fno` and `--hfov` as the run the order came from: the thicknesses are scaled to the focal
length.

### The surface order

Surfaces separated by commas, each `ROLE GLASS THICKNESS`:

| Part | Values |
|---|---|
| ROLE | `C` concentric about the chief ray; `A` aplanatic for the marginal ray; `M` centered on the marginal ray's axial point; `S` a stop plane; `F=radius` a fixed radius (`F=0` flat); `B` a buried surface whose radius is solved. A trailing `~` marks a buried surface (`C~`, `M~`); a trailing `@` puts the stop on that surface. |
| GLASS | The medium after the surface: `CATALOG:NAME`, `MODEL:index` (no dispersion), `air`, `=` (the glass before again), `=j` (the glass after surface j), or `*` (`search` only: try every catalog glass). |
| THICKNESS | To the next surface; omit on the last. |

Shafer's Figure 1: `--order "C SCHOTT:N-SK16 1, A@ air"`.

### Options

| Option | Default | Meaning |
|---|---|---|
| `--order` | (required) | The surface order. |
| `--efl`, `--fno`, `--hfov` | 100, 8, 3 | Focal length, f-number, half field in degrees. |
| `--mag`, `--track`, `--field-height` | infinity | A finite object, as in `layouts`. |
| `--lambda` | 0.4861,0.5876,0.6563 | Wavelengths, µm; the middle one is the design wavelength. |
| `--solve "petzval:2, lsa:1"` | none | Solve aberrations, each by the thickness after the surface named: `petzval`, `spherical` (third order), `lsa` (the real marginal ray to the paraxial focus), `coma`, `astigmatism`, `distortion`, `axial`, `lateral`. `rN` varies the radius of buried surface N instead. |
| `--sa-zone` | 1 | The pupil zone `lsa` brings to focus (0.85 balances better). |
| `--continuation` | off | If the targets cannot be solved directly, reach them in steps. |
| `--export <folder>` | none | Write the lens in the six formats. |
| `--catalogs` | the installed catalogs | A folder of `.agf` glass catalogs. |

---

## search

```
shafer-refine search --order "C * 1.5, B * 1.5, A air 2, S air 4.5, C * 0.75, B * 0.75, C air" --solve "lsa:4, petzval:5, axial:r2, lateral:r6" --efl 150 --fno 5.6 --hfov 8
```

Builds one surface order with every catalog glass wherever it says `*`, solves each, and ranks them. `--vendors`,
`--obsolete` (include obsolete glasses), `--shortlist 3000` (glass combinations fully solved), `--top`, `--out`,
`--export`; for buried surfaces `B *`, `--buried-base 200`, `--buried-tol` and `--abbe-split`; for a finite object
`--mag`, `--track` and `--field-height`. `shafer-refine --help`
lists them. The method notes ([method-notes.md](method-notes.md)) show it at work.

### Exit codes

0 done; 1 nothing could be built, or nothing came within the limits; 2 a mistake in the options or the order (the
message says which).
