# Notes on the method

How ShaferRefine builds lenses by Shafer's rules, how its `build`, `search` and `layouts` commands use them, and what the
layout search found before the refinement was added. The figures were measured with model glasses unless the text says
otherwise; a few layouts' figures moved slightly when the trace of nearly flat surfaces was fixed.

## The method

- A surface **concentric about the chief ray** is centered where the chief ray crosses the axis. The chief ray passes
  through undeviated, so the surface adds no coma, astigmatism or distortion. It adds spherical aberration and Petzval
  curvature.
- An **aplanatic** surface works at Abbe's aplanatic conjugates for the marginal ray. It adds no spherical aberration,
  coma or astigmatism. It adds Petzval curvature and distortion, and changes the convergence of the beam by the index
  ratio. For a collimated beam it is flat.
- Color is corrected with buried surfaces: cemented interfaces between glasses of one index and different
  dispersions, which leave the monochromatic correction alone.

What remains after that, spherical aberration, Petzval curvature and distortion, is corrected one aberration at a
time, each by one distance in the lens.

## What it does now

```
shafer-refine build --order "C SCHOTT:N-LAF2 4, C SCHOTT:N-BK7 3, S SCHOTT:N-BK7 3, A air" --solve "lsa:1, petzval:3" --efl 150 --fno 5.6 --hfov 8
```

- **Radii from the rules.** Every radius follows from the paraxial marginal and chief rays: a concentric surface has
  curvature −ū/ȳ, an aplanatic one −(n + n′)u/(n y). Surfaces ahead of the stop depend on the ones after them, so
  the radii are solved together, by Newton's method, as the fixed point of the rules.
- **Targets.** Each target is solved by varying the thickness after one named surface: the Petzval sum, third-order
  spherical aberration, real spherical aberration (the real marginal ray brought to the paraxial focus) or
  third-order distortion.
- **Scale.** The lens is scaled to the focal length.
- **Analysis by AberrationCalculator.** Seidel sums surface by surface, which confirm what every surface does, and
  real-ray spots at every field and wavelength, on the paraxial image and at best focus.
- **Export** in ZEMAX, Code V, OSLO, Optalix, Optiland and LensHH-LT formats (`--export <folder>`).

`ShaferRefine --help` gives the surface-order syntax.

## The glass search

```
shafer-refine search --order "C * 1.5, B * 1.5, A air 2, S air 4.5, C * 0.75, B * 0.75, C air" --solve "lsa:4, petzval:5, axial:r2, lateral:r6" --efl 150 --fno 5.6 --hfov 8 --abbe-split 15
```

Every glass marked `*` is tried, in Shafer's order of work:

1. **Monochromatic.** Buried surfaces are left out. Every combination of the other glasses is built (third-order
   spherical aberration standing in for real) and scored by real-ray spot; the best 3000 are rebuilt with every target
   and ranked by real-ray RMS spot at best focus over the field and every wavelength.
2. **Color.** The best 200 are rebuilt with every partner glass for each buried surface: an index within
   `--buried-tol` (0.01) of the glass before it and an Abbe number at least `--abbe-split` (10) away. Every target is
   solved, axial and lateral color included, and the results ranked the same way.

A glass that a buried surface pairs with is only chosen from glasses that have such a partner. Each wavelength's rays
fill the physical stop. Results: a ranked CSV, and the best designs in six lens formats.

## Every layout at one wavelength

Shafer corrects the monochromatic design first and color after. `layouts` does the first part for air-spaced singlets,
with no cemented surfaces: every layout of 1 to N elements, each element CC, CA, AC or AA, and the stop in any air space
(3 · 4^(N−1) (N + 1) layouts; 5,802 for N = 5). A first element AA is left out: an aplanatic surface in the collimated
beam is flat, and so is the next, so it would be a plane plate that only adds length. The figures below were found
before that, over 7,736 layouts. Each surface's radius comes from its rule, so every lens is free of coma and
astigmatism by construction. The thicknesses, air spaces and indices of model glasses (no dispersion) are then optimized
by Levenberg-Marquardt on the real-ray spot at best focus, with distortion, length, center and edge thicknesses, air
spaces at the center and at the edge, and back focus held within limits. Each surface is as wide as real rays at three
fields need, with 4% to spare, as the lens is drawn. The radii never vary, so every result is still a Shafer lens.

```
shafer-refine layouts --elements 5 --efl 150 --fno 6 --hfov 8 --out results
```

At 150 mm, f/6, ±8°, d line (about 2 minutes, all 7,736 layouts):

| Elements | Best layout | RMS spot µm at best focus (0 / 0.7 / 1 field) | Distortion | Length |
|---|---|---|---|---|
| 1 | S AC | 37.8 / 30.8 / 37.9 | −0.72% | 276 mm |
| 2 | CC S AC | 8.4 / 5.6 / 9.6 | −0.59% | 280 mm |
| 3 | CC S AC AA | 3.1 / 3.2 / 3.9 | 0.04% | 263 mm |
| 4 | S CC AC AC AA | 0.40 / 0.54 / 0.70 | −0.59% | 286 mm |

The Airy radius at f/6 is 4.3 µm: three elements are diffraction limited, four have a tenth of it. The indices are
model glasses; real glasses, and color, come next.

### Color with buried surfaces

`--color N` then gives the best N layouts, and the best of each size, real glasses and corrects their color by
Shafer's buried surfaces: cemented surfaces between two glasses of nearly one index and different dispersions.

- **C~**, concentric about the chief ray: Ā = 0, so it changes axial color only, by −H (y/ȳ) Δ(δn/n). y/ȳ runs along
  the element, so where the surface sits sets how much.
- **M~**, centered on the marginal ray's axial point (role `M`): A = 0, so it changes lateral color only, by H Δ(δn/n),
  wherever it sits in the element.

One element is split by a C~ surface, at most one other by an M~, and the rest take single glasses within 0.03 of their
model index. With the geometry fixed, paraxial color is linear in the dispersions, so every choice of glasses is
screened in microseconds. The C~ surface's place is solved for no axial color, and the choice is judged by the
lateral color and secondary spectrum left over. The best 16 choices for each layout are then optimized by real rays
over F, d and C, with the radii still from the rules.

```
shafer-refine layouts --elements 5 --index 1.45,1.80 --color 50 --out results
```

At 150 mm, f/6, ±8°, the color stage took about 9 s on top of the layout search (about 70 s). It screened
600 million glass choices across 53 layouts and optimized 763 of them by real rays; 732 ended within the limits.
The best result is AA CA CC S AC AA:

- Glasses: H-ZK4, then N-SF11, then K-LaFK60 M~ FD300, then K-GFK70(M) C~ S-TIL27, then FF8.
- Polychromatic RMS spot 2.29 / 2.92 / 3.10 µm against the 4.3 µm Airy radius; AberrationCalculator's trace gives
  2.50 / 2.89 / 3.51 µm.
- Lateral color 3.2 µm, distortion 0.25%, length 274 mm.

The best four-element lens, CA CC S AA AC, reaches 2.75 / 3.30 / 5.27 µm.

`--common` keeps to common glasses: those their maker marks preferred, or melts most often (melt frequency 1 or 2,
read from the .agf files). SCHOTT marks its current glasses preferred and gives no melt frequency; OHARA marks almost
none preferred and ranks them all by melt frequency, so either one is enough. That leaves 457 of 974 glasses. The
best lens is then AA CA CC S AC AA in K-VC79 | N-SF11 | D-ZPK1A M~ FD300 | FCD500 C~ LLF1HTi | FF8, at
2.45 / 2.99 / 3.30 µm (AberrationCalculator: 2.56 / 2.94 / 3.63 µm), against 2.29 / 2.92 / 3.10 µm with every glass.

Color enough layouts. How sharp a layout is at the d line does not predict how well it takes color: coloring the
best 10 found 5.1 µm, the best 50 found 2.8 µm, and the best 200 found nothing better.

Cap the model index. With indices up to 1.95, the monochromatic optimum puts every element in dense flint (Vd 17–32).
That leaves millimeters of axial color, more than one C~ surface can take out, and the best colored lens was 28 µm.
Caps from 1.70 to 1.85 all gave 3.8–5 µm with the best 10 layouts colored.

At f/4 (Airy radius 2.9 µm) the best monochromatic lens is 2.6 µm, and the best colored one 6.5 µm, AA S CC AC AC AA.
What is left is the secondary spectrum of ordinary glasses: F − C is −70 µm in every zone of the pupil, and d falls
about 80 µm from F and C together, about f/2000. `--color-rounds N` picks the glasses again for the thicknesses each
lens was optimized to, and optimizes again, but at f/4 that gains little: 6.46, 6.34, then 6.25 µm over 1, 2 and 3
rounds, for 19, 66 and 229 s. So it is off by default.

Two other ideas were tried at f/4 and dropped, since neither moved the best lens from 6.45 µm:

- Letting glasses of anomalous partial dispersion replace a model glass from further off its index, 0.12 or 0.2
  instead of 0.03.
- Weighting the secondary spectrum 4 or 16 times more in the screen.

The best lens already used fluor crowns. Its 6.46 µm is 3.9 µm at the d line alone, 4.0–5.0 µm at F or C alone, and
the rest is the three foci apart.

Real glasses cost nothing at the d line. That layout was 4.9 µm with model glasses, and its real glasses optimized at
the d line alone reach 3.9 µm. Optimizing each choice of glasses at the d line before the color polish was tried too,
and changed nothing. The limit at f/4 is that the sharpest layouts at the d line (2.6 µm, S CC AC AC AC CA) are not the
ones that take color: those start at 3–5 µm.

The limits are least-squares penalties the size of the spot's errors, so the optimizer at first ends a few hundredths
of a millimeter outside them. While it does, the penalties are made ten times heavier, up to four times. Damping also
has a floor, so a variable that has stopped mattering (an index at its bound) cannot freeze the optimizer. With both,
96% of the colored candidates end within the limits, up from 21%.

## Shafer's figures so far

All at f = 150 mm, f/5.6, ±8°, F, d and C, searched over SCHOTT, OHARA, HOYA, SUMITA and CDGM.

| Figure | Surface order | Best RMS spot, 0 / 0.7 / 1 field | Combinations, time |
|---|---|---|---|
| 1 | C A@ | the rules give equal radii at n = 1.618, the golden ratio (Shafer's "1.62") | single build |
| 2 | C C S A | 31 / 41 / 52 µm (lateral color from the last surface uncorrected) | 948,676 in about 100 s |
| 3 | C A S C C | 104 / 111 / 118 µm (color uncorrected) | 948,676 in about 160 s |
| 5 | C B A S C B C | 39 / 39 / 44 µm, axial and lateral color zero | 652,864 + 23,012 in about 250 s |

