# ShaferRefine: user guide

ShaferRefine designs lenses of air-spaced singlets in about a minute. It starts from David Shafer's "Simple method for
designing lenses" (Proc. SPIE 237, 1980). Every surface is either concentric about the chief ray or aplanatic for
the marginal ray, so every lens it first finds is free of coma and astigmatism by construction. The glasses are then
chosen from the vendor catalogs, and the color is corrected by buried surfaces. Last, the best lenses are **refined**:
their radii are freed from Shafer's rules and the lens is optimized on the real-ray spot. The refined spots are
typically 1.5 to 5 times smaller than the Shafer lenses they started from.

You give the focal length, f-number, field and wavelengths, and the limits the lens must meet. The app tries every
layout of one to six elements, ranks the results, draws them, and writes the ones you choose as lens files for
OpticStudio (ZEMAX), Code V, OSLO, Optalix, Optiland and LensHH-LT.

![The main window after a run](images/main-window.png)

The command line is in [COMMAND_LINE.md](COMMAND_LINE.md). How the layouts are built is in
[method-notes.md](method-notes.md).

---

## 1. Installing and starting

Download the package for your system from the release page. Each package holds the app, the command line
`shafer-refine` ([COMMAND_LINE.md](COMMAND_LINE.md)), the glass catalogs and this documentation. Nothing else needs
installing: the .NET runtime is included, and so is the native kernel that makes the search fast.

### Windows 10 and 11

Run `ShaferRefine-Setup-<version>.exe`. The installer is not code-signed, so Windows may show "Windows protected your
PC". Click **More info**, then **Run anyway**.

- It installs for the current user, so no administrator is needed. You can choose to install for all users instead.
- Its optional tasks are a desktop icon and adding the command line, `shafer-refine.exe`, to PATH. Both are off by
  default.
- The Start menu gets the app, this user guide, the README, the glass catalogs folder and the uninstaller.

### macOS 11 or later, Apple Silicon

Unzip `ShaferRefine-<version>-macOS-arm64.zip` and drag `ShaferRefine.app` into Applications.

- **First launch:** the app is signed but not notarized by Apple, so macOS says it cannot verify the developer.
  Right-click (or Control-click) the app, choose **Open**, then **Open** again. After that a double-click is enough.
- **If macOS says the app "is damaged"**, the download was quarantined. In Terminal:
  `xattr -dr com.apple.quarantine /Applications/ShaferRefine.app`
- **Command line:** `/Applications/ShaferRefine.app/Contents/MacOS/shafer-refine`.

`README-macOS.txt` in the zip repeats these steps.

### Linux x86_64

`ShaferRefine-<version>-x86_64.AppImage` is the whole program in one file. Make it executable and run it:

```
chmod +x ShaferRefine-<version>-x86_64.AppImage
./ShaferRefine-<version>-x86_64.AppImage                  the app
./ShaferRefine-<version>-x86_64.AppImage --cli --help     the command line
```

If it says FUSE is missing, install `libfuse2` (Ubuntu 22.04: `sudo apt install libfuse2`; 24.04: `libfuse2t64`),
or run it with `--appimage-extract-and-run`.

### Starting

Start **ShaferRefine** from the Start menu, Applications or the AppImage. **Help > User Guide** opens this guide.

## 2. A first run

1. Leave every setting at its default: 150 mm, f/5.6, ±8°, the F, d and C lines, one to five elements.
2. Press **Run**. The progress bar at the bottom moves as the layouts are optimized (about half a minute), then as the
   best are given real glasses (about ten seconds), then as the best of those are refined (a few seconds).
3. The **Refined** tab fills, best first, and the best lens is drawn below the table.
4. Click any row to draw that lens and show its prescription under the drawing.
5. Select the rows you want and press **Export Selected**, or press **Export Top N**. Each lens is written to its own
   folder under the output folder. **Open Output Folder** shows them.
6. Open the `.zmx` file in OpticStudio, or the file for your program, and go on from there.

With the defaults, on a six-core desktop, the run takes under a minute. The best refined lens has five elements and is
about 2.6 µm RMS, against an Airy radius of 4 µm. The best Shafer lens with real glasses is 2.9 µm. At four
elements, refinement goes from 4.3 µm to 3.1 µm. The other tabs keep the lenses as Shafer's rules made them.

## 3. The settings

Lengths are in millimeters and angles in degrees. Hover over a field to see what it does.

### Lens

| Field | Default | Meaning |
|---|---|---|
| Focal length (mm) | 150 | The effective focal length. Every lens is scaled to it. |
| F-number | 5.6 | The f-number with the object at infinity, as a lens is marked, set by the stop. |
| Half field (deg) | 8 | The half field angle. Spots are judged at 0, 0.7 and 1 of it. With a finite object and **Field as object height**, this is **Object height (mm)**. |
| Finite object | off | An object at a finite distance, imaged at a magnification, instead of at infinity. |
| Magnification | −1 | Negative: a real, inverted image. −1 is 1:1; −0.1 makes the image a tenth the size of the object. |
| Object to image (mm) | off (600) | Scale each lens to this distance from the object to the image, instead of to the focal length. The focal length then follows, and is grayed out. |
| Field as object height | off | The field is the object's height in millimeters instead of an angle. |
| Max working f-number ratio | 1.5 | See below; 0 for no limit. |

#### A finite object

The lens is designed for the object at the distance that gives the magnification. Give the magnification, and then
either the focal length (the object's distance follows) or the object-to-image distance (the focal length follows). The
refinement holds the same two: the magnification, and the focal length or the object-to-image distance.

The **f-number** is still the one at infinity, as a lens is marked: the entrance pupil is the focal length divided by
it, at any object distance. As the object comes in, the cone reaching the image closes: the **working f-number** is
about N(1 − m), f/11.2 at 1:1 for an f/5.6 lens. The Airy radius in the summary and the ÷Airy columns is at N(1 − m).
Each lens's own working f-number is a little different, because its pupils are not where a thin lens's are. It is
given in the description under the drawing, with the magnification, the object's distance, the object-to-image
distance and the focal length.

The drawing shows the object plane, labeled, with the rays starting on it, when the object is within four times the
lens's length from the first vertex to the image. Farther off, a note at the top gives its distance, and an arrow on
the axis points to it.

The **max working f-number ratio** keeps each lens's working f-number within that many times N(1 − m). Without it
the search finds lenses whose entrance pupil is very far away, so the cone from each object point is nearly closed. Such
lenses show tiny spots, but they pass little light.

With an object-to-image distance, the limits in millimeters (back focus, length, thicknesses) are kept as given,
whatever focal length each lens ends with. Max length is from the first vertex to the image; the object's distance is
not counted. Distortion is the real chief ray's height against the magnification times the object height. With a
finite object, a first element that is aplanatic on both faces (AA) is allowed as well, so there are more layouts:
4^N·(N+1) for N elements, 7,736 for one to five.

**Magnifying (|m| > 1).** The image lies about f(1 − m) behind the lens: 900 mm at −5 for a 150 mm lens. Raise **Max
length** to about 1.5 times that, or no lens can meet it; the summary says so when it is too short. The spots are
measured at the image, so they are magnified with it, and so is the Airy radius (at about f/34 for an f/5.6 lens at
−5). Judge them by the **÷Airy** column: at −5, a 12 µm spot is half the Airy radius, a diffraction-limited lens.

### Wavelengths and weights

**Add** puts in a row, **Remove** takes out the selected one, and **Sort** orders them by wavelength. Each row has a
wavelength in micrometers and a weight.

- **Primary (row number)** is the design wavelength. The layouts are found at it with model glasses, the focal length
  is set at it, and the Airy radius is computed at it.
- Color is corrected over all the wavelengths. The spot is weighted by each wavelength's weight.
- **One wavelength** is allowed. Then there is no color to correct: each element takes the single real glass nearest
  its model index, with no buried surfaces, and the Axial and Lateral columns read 0.

### Specifications

| Field | Default | Meaning |
|---|---|---|
| Min back focus (mm) | 15 | The least air path from the last lens vertex to the image. A cover glass's thickness is not counted. |
| Max length (mm) | 300 | The greatest length from the first vertex to the image. |
| Max distortion (%) | 1 | At full field: the real chief ray's height against f·tan(field). |
| Max chief ray angle (deg) | off (10) | Image-side telecentricity: the full-field chief ray must meet the image within this angle of the axis. The sign does not matter: −3 and 3 both mean within ±3°. |
| Cover glass before the image | off | A plane window or filter in front of the sensor. |
| Glass | SCHOTT:N-BK7 | The cover glass, as CATALOG:NAME. |
| Thickness (mm) | 1.1 | Its thickness. |
| Gap to image (mm) | 0.5 | From its back face to the image. |

The refined lenses must meet the same limits. A lens the refinement could not keep within them is still listed, last,
marked "outside".

### Construction

| Field | Default | Meaning |
|---|---|---|
| Fewest elements, Most elements | 1, 5 | The sizes of lens tried. Every layout of air-spaced singlets is tried: 3·4^(N−1)·(N+1) for N elements, 5,802 for one to five. Six elements (21,504 more) take a few minutes. At most 6. |
| Model index, lowest and highest | 1.45, 1.80 | The range of the model glasses (index only, no dispersion) the layouts are optimized with. Above about 1.85 only dense flints remain, and the color cannot be corrected. |
| Min center thickness (mm) | 1.5 | The least thickness of an element on the axis. |
| Min edge thickness (mm) | 0.75 | The least thickness of an element at its rim. |
| Min air space (mm) | 0.75 | The least air space between elements on the axis. |
| Min air edge (mm) | 0.75 | The least air space between two elements anywhere across the height they share, not only at the rim: a steep meniscus can come closest part way out. |
| Random starts per layout | 4 | Each layout is optimized from this many starting points, and the best kept. The starting points are the best of 256 candidates, judged before any is optimized. |

Each element's rim is as wide as real rays at three fields need, with 4% to spare, and every face of an element is
cut to that rim, as the drawing shows. The thickness limits are checked at those rims.

### Color

| Field | Default | Meaning |
|---|---|---|
| Real glasses, color corrected | on | Give the best layouts real glasses and correct their color. Off, only the model glasses are found. |
| Layouts to color | 50 | The best N layouts, and the best of each size, are given real glasses. More layouts take longer but can find better lenses: how sharp a layout is with model glasses does not predict how well it takes color. |
| Common glasses only | off | Only glasses their maker marks preferred, or melts most often (melt frequency 1 or 2). |
| Vendors | all five | SCHOTT, OHARA, HOYA, SUMITA and CDGM. |

### Refinement

| Field | Default | Meaning |
|---|---|---|
| Refine the best lenses | on | Free the radii of the best lenses from Shafer's rules and optimize them again. With real glasses on, the lenses with real glasses are refined, the best glass choice of each layout; off, the layouts with model glasses. |
| Lenses to refine | 100 | The best N, and the best of each number of elements. With real glasses there are at most as many as layouts were colored. How good a Shafer lens is hardly tells how good it gets once refined, so refining many finds more. |
| Radii only | off | Hold the thicknesses, air spaces and model indices as the Shafer lens has them, and move only the radii. |

How it works: every curvature becomes its rule's value plus a change. The optimizer minimizes the real-ray spot within
the limits, plus a penalty on how far each surface's sag at its rim moves from the Shafer lens. The penalty is lowered
in steps (weights 1000, 100, 10, 1, then 0), so each lens leaves its Shafer form gradually instead of jumping to
whatever optimum is nearest. The last surface's curvature is solved at every step to keep the focal length. Refined
lenses are still spheres; they only no longer follow the C and A rules.

### Export

| Field | Default | Meaning |
|---|---|---|
| Export top N | 3 | How many lenses **Export Top N** writes, from the top of the table shown. |
| Output folder | Documents\ShaferRefine\results | Where lenses are written. **...** chooses another. |

## 4. The results

### The summary

Up to three lines above the tables say what the run did:

- **Model glasses:** how many layouts were tried, how many came within the limits, how long it took, and the best RMS
  spot for each number of elements.
- **Real glasses:** how many catalog glasses were usable, how many choices of glasses were screened, how many lenses
  came within the limits, and the best RMS spot for each number of elements.
- **Refined:** how many lenses were refined, how many stayed within the limits, the best refined spot for each number
  of elements, and the **Airy radius**.

### The tables

**Refined** lists the refined lenses, best first. **Real glasses (color corrected)** lists the Shafer lenses with
catalog glasses. **Model glasses (design wavelength)** lists the layouts as found with model glasses at the primary
wavelength. Click a column header to sort.

| Column | Meaning |
|---|---|
| # | Rank. On the real-glass tab, with "Every glass choice" off, the gaps are other glass choices for layouts already shown. |
| Layout | The elements in order, with S at the stop (see below). For a refined lens, the layout it started from. |
| El | Number of elements. |
| Shafer | (Refined tab) The RMS spot of the Shafer lens it started from, µm. |
| RMS | RMS spot radius at best focus, µm, over the field (and, with real glasses, over the wavelengths by weight). |
| 0, 0.7, 1 | The same at the center, 0.7 and the edge of the field. |
| ÷Airy | RMS divided by the Airy radius, 1.22 λ N at the primary wavelength. Below 1, the spot is inside the Airy disk: diffraction limits the lens more than its aberrations. |
| Moved | (Refined tab) How far the refinement moved the surfaces: the largest change of any surface's sag at its rim, µm. The text under the drawing gives every surface's. |
| Axial | Paraxial axial color, µm: the shortest wavelength's focus less the longest's. Negative means blue focuses nearer the lens. |
| Lateral | Paraxial lateral color, µm: at full field, the shortest wavelength's image height less the longest's. |
| Dist % | Distortion at full field. |
| Length | First vertex to image, mm. |
| BFL | Back focus, the air path from the last vertex to the image, mm. |
| CRA° | The full-field chief ray's angle at the image. Positive: going away from the axis (the exit pupil ahead of the image). Negative: toward it. |
| Limits | (Refined tab) Blank if the lens is within every limit; "outside" if not. |
| Glasses | Each element's glass, front to back. `A C~ B` is an element split by a buried surface into glasses A and B. On the refined tab without real glasses, the model indices. |
| Indices | (Model tab) Each element's model index. |

Axial and Lateral are paraxial values. Sign conventions differ between lens design programs, and a lateral color plot
traced with real rays can show more at full field than the paraxial value.

**Every glass choice.** Each layout is tried with many choices of glasses, about 16 each. Unticked, the real-glass
table shows only the best for each layout, so each layout appears once. Ticked, it shows every choice that came within
the limits (the best 500), so you can compare alternatives for one layout.

### Reading a layout

Each element is written as two letters, its front and back surfaces:

- **C**: concentric about the chief ray. It adds no coma, astigmatism or distortion.
- **A**: aplanatic for the marginal ray. It adds no spherical aberration, coma or astigmatism.

So `CA CC S AA AC` is four elements: concentric front and aplanatic back, then concentric both sides, then the stop,
then aplanatic both sides, then aplanatic front and concentric back.

### The drawing and the prescription

The selected lens is drawn in its meridional section, with rays at 0°, 0.7 and 1 of the field through the edges and
center of the pupil, and a 50 mm scale bar. Below it are:

1. a summary of the lens: spot, Airy radius, color, distortion, length, back focus and chief ray angle; for a refined
   lens, the spot it started from and each surface's change of sag;
2. its glasses;
3. its **surface order**: each surface's role, the glass after it and the thickness to the next. `C~` is a buried
   surface concentric about the chief ray (it corrects axial color), `M~` one centered on the marginal ray's axial point
   (lateral color), `F=radius` a fixed radius (every surface of a refined lens, and `F=0` a flat such as a cover glass).
   The command line's `build` rebuilds a lens from this text ([COMMAND_LINE.md](COMMAND_LINE.md)).

## 5. Exporting

- **Export Top N** writes the top N lenses of the table shown. **Export Selected** writes the rows selected (Ctrl-click
  or Shift-click for several).
- Each lens goes in its own folder, named by rank and layout: `refined001_CA-CC-S-AA-AC` for the refined tab,
  `color001_...` for the real-glass tab, `model001_...` for the model tab.
- Each folder holds the lens in six formats: ZEMAX `.zmx`, Code V `.seq`, OSLO `.len`, Optalix `.otx`, Optiland
  `.json` and LensHH-LT `.lhlt`.
- **Save Table as CSV...** saves the table shown. For the refined tab, it has a row for every step of every lens's
  path, from the Shafer lens to the refined one, with each surface's change of sag.

The exported lens has the radii, thicknesses and glasses found, the stop, the aperture, the fields and the wavelengths.
The radii are fixed numbers; Shafer's rules are not carried into the file.

## 6. Tips

- **Look at ÷Airy first.** A lens near 1 is a good start; above about 2, look at the drawing and the Axial and Lateral
  columns to see what is wrong.
- **Look at Moved.** A lens refined by a few tens of micrometers is still a Shafer lens in all but name; one moved by
  millimeters is a different lens that the rules led to.
- **Wide and fast lenses gain the most.** At f/4 ±14° the best refined three-element lens is 8.4 µm, against 28.6 µm
  from Shafer's Simple Lens Design; at f/8 ±20° the best five-element lens is 2.4 µm against 11.5 µm.
- **Color more layouts** when the real-glass results disappoint: with real glasses on, only the colored layouts can be
  refined.
- **Keep the model index at 1.80 or below** unless you have a reason. Higher indices give sharper model lenses that
  cannot be color corrected.
- **Stop** ends a run early. Stopped while the layouts are optimized, it keeps nothing; stopped later, it keeps the
  tables already filled.
- **Run** clears the last results first.

## 7. Troubleshooting

| What you see | What to do |
|---|---|
| The status bar shows a message and nothing runs | A setting is out of range: the message says which. Elements must be 1 to 6. |
| "0 within the limits" | The limits are too tight together. Loosen the chief ray angle, back focus, length or distortion one at a time. |
| No real-glass lenses | Tick at least one vendor; loosen "Common glasses only"; raise "Layouts to color". |
| No Refined tab results | Tick "Refine the best lenses", and check that the real-glass (or, without real glasses, the model) tab has lenses. |
| A drawn lens looks wrong | Export it and check it in your lens design program, and please report it with a screenshot. |
| Help > User Guide does nothing | Open `docs\USER_GUIDE.md` in the install folder with any text editor or Markdown viewer. |
