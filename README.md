# ShaferRefine

Lens design that starts from David Shafer's method and then lets the surfaces go.

Shafer's method ("Simple method for designing lenses", Proc. SPIE 237, 1980 International Lens Design Conference)
makes every surface either **concentric about the chief ray** (C) or **aplanatic for the marginal ray** (A). Coma and
astigmatism are then corrected by construction, and a lens is written down as a layout such as `CC S AC AA`. That is a
very good way to find a starting design, but a Shafer lens is rarely the best lens of its kind. ShaferRefine keeps
the Shafer search for the start and adds a second stage in which each surface may leave its rule.

**Status: in development.** How it builds lenses by Shafer's rules, and what its layout search found before the
refinement was added, is in [docs/method-notes.md](docs/method-notes.md).

**Using it:** the app and the command line are described in [docs/USER_GUIDE.md](docs/USER_GUIDE.md) and
[docs/COMMAND_LINE.md](docs/COMMAND_LINE.md). Packages for Windows, macOS (Apple Silicon) and Linux include the .NET
runtime and the native kernel, so nothing else needs installing.

## Plan

1. **Shafer start.** Every layout of 1 to N air-spaced singlets (CC, CA, AC, AA per element and the stop in any air
   space). Radii come from the rules; thicknesses, air spaces and model indices are optimized on the real-ray spot.
   This is the layout search of [Shafer's Simple Lens Design](https://github.com/jaruiz6363/ShafersSimpleLensDesign).
2. **Refinement.** Each curvature becomes `c = c_rule + δ`. The optimizer minimizes the real-ray spot plus a
   penalty, weighted `w`, on how far each surface's sag at its rim leaves its rule, and lowers `w` in steps to zero
   (1000, 100, 10, 1, 0), so each lens moves smoothly away from its Shafer form. The report gives each surface's sag
   change, so the Shafer structure stays visible.
3. **Speed.** One native C++ kernel builds, traces and optimizes a lens with no heap allocation, with exact
   derivatives. The idea of a compact native evaluator, and of solving the last curvature for the focal length, comes
   from [MapleRay-LensGenerator](https://github.com/XekBao/MapleRay-LensGenerator) (MIT); see [NOTICE.md](NOTICE.md).

## Where it stands

**Refinement (done).** `layouts --refine N` frees the radii of the best N lenses of the last stage. That is the
colored lenses if `--color` ran, otherwise the model-glass layouts. It prints each lens's path, one step per weight,
and exports the freest. At 150 mm, f/6, ±8°, 3–4 elements:

| Lens | Shafer | Refined | AberrationCalculator's trace of the refined lens |
|---|---|---|---|
| Best model-glass lens, `S CC AC AC AA` | 1.51 µm | 0.67 µm | 0.44 / 0.84 / 0.67 µm |
| Best colored lens, F d C | 4.02 µm | 2.81 µm | 2.52 / 2.71 / 3.05 µm |

```
shafer-refine layouts --elements 4 --efl 150 --fno 6 --hfov 8 --color 10 --refine 5
```

**Native kernel (CPU).** `native/` holds the layout search's evaluation and Levenberg–Marquardt in
C++. The build runs CMake (on Windows, Linux and macOS) and falls back to the C# code when the kernel isn't there. The tests check the
kernel against the C# code residual by residual, to 1e-9. It traces 54 rays where the C# code traces 144, using the
lens's symmetry: rotation on axis, mirroring off axis. One evaluation takes 22 µs against 120 µs. The whole 1–5
element search at f/6 (5,802 layouts) takes 25 s against 61 s, on an i5-13400F, with the same best lens at every size.
`--engine managed` runs the C# code for comparison.

**Starting points (done).** 97% of the random thicknesses and indices the search drew could not be built. The
rules' radii gave a negative focal length, or had no fixed point. For 448 of the 960 four-element layouts, not one of
400 draws built, so about half the layouts were never optimized. Now each layout screens 256 candidates, half from
the original range and half from a much wider one. The kernel judges each one as the optimizer will, and the best
4 that differ from each other become the starts (`--screen 0` restores the old starts). Two findings shaped this:

- A start's merit barely predicts where Levenberg–Marquardt ends. Low-merit starts often end in poor minima. Short
  trial optimizations predict better (`--trials 16`), but cost 2.5× the time for a small gain, so they are off.
- How good a Shafer lens is barely predicts how good it gets when refined. The best refined lens at f/4 came from a
  Shafer lens at 45 µm. So `--refine` now draws on every layout within the limits, not only `--top`, and refines 100.

| 150 mm, no color | Start method | Feasible layouts | Best refined lenses | Search time |
|---|---|---|---|---|
| f/6, ±8°, ≤5 elements | old | 1,306 | 0.52 / 0.63 / 0.65 µm | 25 s |
| f/6, ±8°, ≤5 elements | screen | 1,775 | **0.51 / 0.56 / 0.63 µm** | 45 s |
| f/4, ±14°, ≤4 elements | old | 128 | 7.37 / 10.3 / 12.4 µm | 3 s |
| f/4, ±14°, ≤4 elements | screen | 157 | **4.26 / 5.17 / 7.37 µm** | 5 s |

(The table predates the two changes below, which move every number in it a little.)

**Exact derivatives (done).** The kernel's Levenberg–Marquardt takes its Jacobian from one evaluation in forward-mode
dual numbers (`native/dual.h`), 3 lanes per element, instead of one evaluation per variable. The radii come from the
rules' fixed point, so their derivatives come from the implicit function theorem, dc/dx = (I − ∂R/∂c)⁻¹ ∂R/∂x, not from
differentiating Newton's iterations. A test holds the Jacobian to central differences over random lenses. A dual
evaluation costs 4 to 5 plain ones, and the Jacobian is exact, so an optimization of a 5-element layout takes 15 ms
instead of 34 ms. `--differences` restores the finite differences.

Differentiating the trace exposed a bug in the tracer, also fixed in Shafer's Simple Lens Design 0.1.1. An aplanatic
first surface in a parallel beam gets a curvature of about 1e-29, not 0, from the Newton iteration. Written with its
radius 1/c, the ray's intersection with it rounded to the ray's starting point, so the ray was refracted at the
entrance pupil, not at the lens. The tracers (`SkewTrace.Hit`, the kernel's `hit`) now solve for the intersection in
c, which holds as c goes to zero.

| 150 mm, no color, screened starts | Jacobian | Feasible layouts | Best refined lenses | Search time |
|---|---|---|---|---|
| f/6, ±8°, ≤5 elements | differences | 1,787 | 0.51 / 0.69 / 0.73 µm | 48.7 s |
| f/6, ±8°, ≤5 elements | exact | **1,869** | **0.51 / 0.63 / 0.69 µm** | **32.6 s** |
| f/4, ±14°, ≤4 elements | differences | 159 | 3.91 / 8.86 / 10.3 µm | 5.9 s |
| f/4, ±14°, ≤4 elements | exact | **164** | **3.59 / 8.39 / 9.54 µm** | **4.3 s** |

What limits the search now: each optimization still costs some 150 plain evaluations in its line searches, plus the
screen's 256 per layout. The refinement (C#, about 1 s) still takes finite differences.

## Compared with Shafer's Simple Lens Design 0.1.1

Both programs search every layout of air-spaced singlets for a 150 mm lens, on the same computer (i5-13400F), and
ShaferRefine then refines the best lenses.

### Spot size

The RMS spot size at best focus, over 0, 0.7 and 1 of the field, of the best lens with that many elements, with model
glasses (index 1.45 to 1.8); the last row with real glasses and color correction. Smaller is better.

| Specification | Elements | Simple Lens Design | ShaferRefine | ShaferRefine's spot is smaller by |
|---|---|---|---|---|
| f/6, ±8° | 1 | 41.9 µm | 35.1 µm | 1.2× |
| f/6, ±8° | 2 | 10.6 µm | 8.49 µm | 1.3× |
| f/6, ±8° | 3 | 3.33 µm | 2.30 µm | 1.4× |
| f/6, ±8° | 4 | 1.51 µm | 0.73 µm | 2.1× |
| f/6, ±8° | 5 | 0.75 µm | 0.51 µm | 1.5× |
| f/4, ±14° | 2 | 133 µm | 73.7 µm | 1.8× |
| f/4, ±14° | 3 | 28.6 µm | 8.39 µm | 3.4× |
| f/4, ±14° | 4 | 17.7 µm | 3.59 µm | 4.9× |
| f/8, ±20° | 2 | 66.9 µm | 33.3 µm | 2.0× |
| f/8, ±20° | 3 | 13.0 µm | 6.03 µm | 2.2× |
| f/8, ±20° | 4 | 12.3 µm | 4.58 µm | 2.7× |
| f/8, ±20° | 5 | 11.5 µm | 2.40 µm | 4.8× |
| f/6, ±8°, real glasses, color corrected | best of 1 to 4 | 4.02 µm | 2.69 µm | 1.5× |

A size missing from a specification has no lens within the limits there, in either program.

### Run time

A whole run, from start to the last file written, timed the same way for both programs:

| Specification | Simple Lens Design | ShaferRefine | ShaferRefine is faster by |
|---|---|---|---|
| f/6, ±8°, 1 to 5 elements | 67 s | 33 s | 2.1× |
| f/4, ±14°, 1 to 4 elements | 11 s | 6 s | 1.7× |
| f/8, ±20°, 1 to 5 elements | 54 s | 32 s | 1.7× |
| f/6, ±8°, 1 to 4 elements, real glasses and color | 11 s | 7 s | 1.5× |

### Layouts that end within the limits

| Specification | Layouts searched | Simple Lens Design | ShaferRefine |
|---|---|---|---|
| f/6, ±8°, 1 to 5 elements | 5,802 | 1,305 | 1,869 |
| f/4, ±14°, 1 to 4 elements | 1,194 | 133 | 164 |
| f/8, ±20°, 1 to 5 elements | 5,802 | 692 | 973 |

## Projects

| Project | What it is |
|---|---|
| `src/ShaferRefine.Core` | Shafer builder, layouts, color stage, tracer, exporters |
| `src/ShaferRefine.Cli` | Command line (`shafer-refine build`, `search`, `layouts`) |
| `src/ShaferRefine.App` | Avalonia desktop app: the layout search, real glasses and the refinement, each lens drawn and exported |
| `tests/ShaferRefine.Tests` | Tests, including rebuilds of Shafer's figures |
| `native` | The C++ kernel for the layout search (CMake; built with the solution on Windows) |
| `external/AberrationCalculator` | Aberration analysis and lens formats (vendored copy) |

## Building

```
dotnet build ShaferRefine.sln -c Release
dotnet test tests/ShaferRefine.Tests -c Release
dotnet run --project src/ShaferRefine.App -c Release             the app
dotnet run --project src/ShaferRefine.Cli -c Release -- --help   the command line, shafer-refine
```

## License

MIT. See [LICENSE](LICENSE). The paper is cited, not included.
