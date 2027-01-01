// ShaferRefine's native kernel: Shafer's layout search, one lens at a time, with no heap allocation in the
// evaluation, called from C# (NativeKernel.cs); an idea from MapleRay-LensGenerator (see NOTICE.md), in code of its own.
//
// It reproduces, operation for operation, the C# Layouts.Evaluate (Layouts.Lens, Builder.Build, Layouts.WithSlab,
// SpotMerit.Residuals, LensDrawing.SemiDiameters and Rims, the limits) and Layouts.Minimize (Levenberg-Marquardt with
// the limits' weight raised tenfold up to four times), at one wavelength with model glasses. Its Jacobians are exact
// (forward-mode dual numbers, dual.h), or finite differences as the C# code's are.
#pragma once

namespace sf {

constexpr int MaxElements = 8;
constexpr int MaxLens = 2 * MaxElements + 1;   // every element's two faces and the stop plane
constexpr int MaxSurfaces = MaxLens + 2;       // and a cover glass
constexpr int Fields = 3;
constexpr int PupilRays = 48;
constexpr int SpotResiduals = 2 * Fields * PupilRays;
constexpr int MaxLimits = 2 * (MaxLens - 1) + 6;
constexpr int MaxResiduals = SpotResiduals + MaxLimits;
constexpr int MaxVariables = 3 * MaxElements;

enum Role { Concentric = 0, Aplanatic = 1, Stop = 2, Fixed = 3 };

// The parameters, in the order the C# side packs them. Derivatives: 1 for exact Jacobians, 0 for finite differences.
enum Param {
    Efl, FNumber, HalfField, IndexMin, IndexMax, MaxDistortion, MaxLength, MinCenter, MinEdge, MinAirEdge, MinAirCenter,
    MinBackFocus, MaxChiefAngle, SlabIndex, SlabThickness, SlabGap, Derivatives,
    // A finite object (LensSpec.Magnification): 0 for one at infinity; the object-to-image distance to scale to, 0 for the
    // focal length; 1 if the half field is the object's height, not an angle; the largest working f-number, over N(1 - m).
    Magnification, ObjectToImage, FieldIsHeight, MaxWorkingFNumberRatio, ParamCount
};

struct Problem {
    int elements, stop;            // stop: the air space holding it, 0 before the first element to elements after the last
    int kinds[2 * MaxElements];    // each element's two faces: Concentric or Aplanatic
    double p[ParamCount];
};

// Status codes shared with the C# side.
enum Status { Ok = 0, NotBuilt = 1, RayFails = 2, EdgeFails = 3, ChiefFails = 4, BadInput = 9 };

} // namespace sf
