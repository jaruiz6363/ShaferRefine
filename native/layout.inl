// The layout search's evaluation and optimizer. Each function mirrors the C# method named in its
// comment; keep them in step. The functions are templates on their scalar T: double for the evaluation, Dual<N> for
// the evaluation with its exact derivatives in N = 3 k variables (dual.h), which takes the same branches and computes
// the same values.
#include <math.h>
#include <new>
#include <limits>
#include <type_traits>
#include "sfkernel.h"
#include "dual.h"

namespace sf {

constexpr double Infinity = std::numeric_limits<double>::infinity();

template <class T>
struct LensT {
    int m, lens, stop;             // surfaces with the cover glass, without it, and the stop's surface
    int role[MaxSurfaces];
    bool glass[MaxSurfaces];       // glass (not air) after the surface
    T c[MaxSurfaces], t[MaxSurfaces], n[MaxSurfaces + 1];   // curvature, thickness after, index after (n[0]: object space)
    T backFocus;                   // the paraxial back focal distance before any cover glass, mm
    T efl;                         // the focal length, mm (with a finite object scaled to its object-to-image distance, not the spec's)
    T distance;                    // from the object to the first vertex, mm; with an object at infinity, unused
    bool finite;
};
using Lens = LensT<double>;

template <class T>
struct JudgementT {
    int count;                     // residuals
    T residuals[MaxResiduals];
    double rms, fieldRms[Fields], distortion, length, violation, backFocus, chiefAngle;
    double norm() const {
        double s = 0;
        for (int i = 0; i < count; i++) s += value(residuals[i]) * value(residuals[i]);
        return s;
    }
};
using Judgement = JudgementT<double>;

// The spot's rays, kept for the centroids and the best focus.
template <class T>
struct SpotRays { T X[Fields][PupilRays], Y[Fields][PupilRays], DX[Fields][PupilRays], DY[Fields][PupilRays]; };

// Linear.Solve: Gaussian elimination with partial pivoting on an n x n system (row-major, stride Stride), for nrhs
// right-hand sides in x (row-major, stride XStride); false if singular. Works in place.
template <int Stride, int XStride = 1>
bool solve(double* a, double* x, int n, int nrhs = 1) {
    double norm = 0;
    for (int r = 0; r < n; r++)
        for (int k = 0; k < n; k++) norm = fmax(norm, fabs(a[r * Stride + k]));
    for (int col = 0; col < n; col++) {
        int piv = col;
        for (int r = col + 1; r < n; r++)
            if (fabs(a[r * Stride + col]) > fabs(a[piv * Stride + col])) piv = r;
        if (fabs(a[piv * Stride + col]) <= 1e-14 * norm) return false;
        if (piv != col) {
            for (int k = 0; k < n; k++) {
                double s = a[col * Stride + k]; a[col * Stride + k] = a[piv * Stride + k]; a[piv * Stride + k] = s;
            }
            for (int j = 0; j < nrhs; j++) {
                double s = x[col * XStride + j]; x[col * XStride + j] = x[piv * XStride + j]; x[piv * XStride + j] = s;
            }
        }
        for (int r = col + 1; r < n; r++) {
            double f = a[r * Stride + col] / a[col * Stride + col];
            for (int k = col; k < n; k++) a[r * Stride + k] -= f * a[col * Stride + k];
            for (int j = 0; j < nrhs; j++) x[r * XStride + j] -= f * x[col * XStride + j];
        }
    }
    for (int j = 0; j < nrhs; j++)
        for (int r = n - 1; r >= 0; r--) {
            double s = x[r * XStride + j];
            for (int k = r + 1; k < n; k++) s -= a[r * Stride + k] * x[k * XStride + j];
            x[r * XStride + j] = s / a[r * Stride + r];
        }
    return true;
}

// Builder.ChiefRay: the paraxial chief ray at unit incident slope through the center of the stop; its height at, and
// slope incident on, each surface. False if the stop is not imaged into object space.
template <class T>
bool chief(const T* n, int stop, const T* t, const T* c, int count, T* ys, T* us) {
    T a = 0, b = 0;
    for (int pass = 0; pass < 3; pass++) {
        T y0 = pass == 0 ? T(0) : pass == 1 ? T(1) : -a / (b - a);
        T y = y0, u = 1;
        for (int k = 0; k < count; k++) {
            if (pass == 2) { ys[k] = y; us[k] = u; }
            else if (k == stop) { if (pass == 0) a = y; else b = y; }
            u = (n[k] * u - y * (n[k + 1] - n[k]) * c[k]) / n[k + 1];
            if (k < count - 1) y += t[k] * u;
        }
        if (pass == 1 && fabs(b - a) < 1e-300) return false;
    }
    return true;
}

// Builder.MarginalHeights: the paraxial marginal ray, y = 1 at the first surface with slope u0 into it (0: from infinity).
template <class T>
void marginalHeights(const T* n, const T* c, const T* t, int count, T* ys, const T& u0 = T(0)) {
    T y = 1, u = u0;
    for (int k = 0; k < count; k++) {
        ys[k] = y;
        u = (n[k] * u - y * (n[k + 1] - n[k]) * c[k]) / n[k + 1];
        if (k < count - 1) y += t[k] * u;
    }
}

// Builder.Marginal: the same ray's height at, and slope after, the last surface.
template <class T>
void marginalOut(const T* n, const T* c, const T* t, int count, const T& u0, T& y, T& u) {
    y = 1; u = u0;
    for (int k = 0; k < count; k++) {
        u = (n[k] * u - y * (n[k + 1] - n[k]) * c[k]) / n[k + 1];
        if (k < count - 1) y += t[k] * u;
    }
}

// Builder.Rules: the curvature each rule asks for, given the rays the curvatures c produce, the marginal ray entering at
// height 1 with slope u0.
template <class T>
bool rules(const int* role, const T* n, int stop, const T* t, const T* c, int count, T* next, const T& u0) {
    T yb[MaxSurfaces], ub[MaxSurfaces];
    if (!chief(n, stop, t, c, count, yb, ub)) return false;
    T y = 1, u = u0;
    for (int k = 0; k < count; k++) {
        if (role[k] == Aplanatic) next[k] = fabs(u) < 1e-300 ? T(0) : -(n[k] + n[k + 1]) * u / (n[k] * y);
        else if (role[k] == Concentric) {
            if (fabs(yb[k]) < 1e-12 * fmax(1.0, value(fabs(ub[k])))) return false;
            next[k] = -ub[k] / yb[k];
        }
        else next[k] = 0;      // the stop plane
        u = (n[k] * u - y * (n[k + 1] - n[k]) * c[k]) / n[k + 1];
        if (k < count - 1) y += t[k] * u;
    }
    return true;
}

inline double scaleOf(const double* c, int count) {
    double s = 0;
    for (int k = 0; k < count; k++) s = fmax(s, fabs(c[k]));
    return fmax(1e-300, s);
}

constexpr int MaxUnknowns = MaxSurfaces + 1;   // the curvatures and, with a finite object, its slope

// Builder.Newton: Newton's method on residual(x, g) in size unknowns, from x, in place, with difference Jacobians.
// 1: converged; 0: it does not (the C# code's null); -1: a residual cannot be evaluated (the C# code throws).
template <class F>
int newton(F residual, double* x, int size) {
    double previous = Infinity;
    int stalled = 0;
    double g[MaxUnknowns], gj[MaxUnknowns], xj[MaxUnknowns], jac[MaxUnknowns * MaxUnknowns];
    for (int it = 0; it < 30; it++) {
        if (!residual(x, g)) return -1;
        double s = 0;
        for (int k = 0; k < size; k++) s = fmax(s, fabs(g[k]));
        double sc = scaleOf(x, size);
        if (s < 1e-13 * sc && s >= 0.5 * previous) return 1;
        if (s < 1e-15 * sc) return 1;
        if (s >= 0.5 * previous && ++stalled >= 4) break;
        previous = s;
        for (int j = 0; j < size; j++) {
            double h = 1e-7 * fmax(fabs(x[j]), sc);
            for (int k = 0; k < size; k++) xj[k] = x[k];
            xj[j] += h;
            if (!residual(xj, gj)) return -1;
            for (int i = 0; i < size; i++) jac[i * MaxUnknowns + j] = (gj[i] - g[i]) / h;
        }
        if (!solve<MaxUnknowns>(jac, g, size)) return 0;
        for (int k = 0; k < size; k++) if (!isfinite(g[k])) return 0;
        for (int k = 0; k < size; k++) x[k] -= g[k];
    }
    if (!residual(x, g)) return -1;
    double s = 0;
    for (int k = 0; k < size; k++) s = fmax(s, fabs(g[k]));
    return s < 1e-10 * scaleOf(x, size) ? 1 : 0;
}

// Builder.Curvatures: the fixed point of the rules, by a few passes of the rules and then Newton's method; with a finite
// object (mag not 0), then the curvatures and the object slope u0 together, so that the magnification u0/u' is mag,
// from the lens at infinity, the object brought in over 1, 4 or 16 steps of magnification.
inline bool curvatures(const int* role, const double* n, int stop, const double* t, int count, double* c, double mag, double& u0) {
    double next[MaxSurfaces];
    for (int k = 0; k < count; k++) c[k] = 0;
    for (int pass = 0; pass < 3; pass++) {
        if (!rules(role, n, stop, t, c, count, next, 0.0)) return false;
        for (int k = 0; k < count; k++) c[k] = next[k];
    }
    auto atInfinity = [&](const double* x, double* g) {
        if (!rules(role, n, stop, t, x, count, g, 0.0)) return false;
        for (int k = 0; k < count; k++) g[k] = x[k] - g[k];
        return true;
    };
    if (newton(atInfinity, c, count) != 1) return false;
    u0 = 0;
    if (mag == 0) return true;

    double y, u;
    marginalOut(n, c, t, count, 0.0, y, u);
    double efl = -1 / u;
    if (!(efl > 0)) return false;
    const int stepsOf[3] = { 1, 4, 16 };
    double z[MaxUnknowns], zt[MaxUnknowns];
    for (int si = 0; si < 3; si++) {
        int steps = stepsOf[si];
        for (int k = 0; k < count; k++) z[k] = c[k];
        z[count] = 0;
        bool ok = true;
        for (int i = 1; i <= steps && ok; i++) {
            double m = mag * i / steps;
            if (i == 1) z[count] = 1 / (efl * (1 - 1 / m));
            auto finite = [&](const double* x, double* g) {
                if (!rules(role, n, stop, t, x, count, g, x[count])) return false;
                for (int k = 0; k < count; k++) g[k] = x[k] - g[k];
                double yy, uu;
                marginalOut(n, x, t, count, x[count], yy, uu);
                g[count] = x[count] - m * uu;
                return true;
            };
            for (int k = 0; k <= count; k++) zt[k] = z[k];
            int rc = newton(finite, zt, count + 1);
            if (rc < 0) return false;
            if (rc == 0 || !(zt[count] > 0)) ok = false;
            else for (int k = 0; k <= count; k++) z[k] = zt[k];
        }
        if (ok) {
            for (int k = 0; k < count; k++) c[k] = z[k];
            u0 = z[count];
            return true;
        }
    }
    return false;
}

// The derivatives of the rules' curvatures: at the fixed point c = R(c, x), dc/dx = (I - dR/dc)^-1 dR/dx, the
// implicit function theorem, rather than derivatives through Newton's iterations. t and n carry their derivatives in x.
// dR/dc takes the lanes for the curvatures: there are 2 k + 1 surfaces, and N = 3 k lanes.
template <int N>
bool curvatureDerivatives(const int* role, const Dual<N>* n, int stop, const Dual<N>* t, const double* cv, int count,
                                Dual<N>* c) {
    if (count > N) return false;
    Dual<N> cd[MaxSurfaces], nc[MaxSurfaces + 1], tc[MaxSurfaces], next[MaxSurfaces];
    // dR/dc: the curvatures as variables, the thicknesses and indices held.
    for (int k = 0; k < count; k++) { cd[k] = variable<N>(cv[k], k); tc[k] = Dual<N>(t[k].v); }
    for (int k = 0; k <= count; k++) nc[k] = Dual<N>(n[k].v);
    if (!rules(role, nc, stop, tc, cd, count, next, Dual<N>(0))) return false;
    double a[MaxSurfaces * MaxSurfaces], b[MaxSurfaces * N];
    for (int i = 0; i < count; i++)
        for (int j = 0; j < count; j++) a[i * MaxSurfaces + j] = (i == j ? 1.0 : 0.0) - next[i][j];
    // dR/dx: the curvatures held.
    for (int k = 0; k < count; k++) cd[k] = Dual<N>(cv[k]);
    if (!rules(role, n, stop, t, cd, count, next, Dual<N>(0))) return false;
    for (int i = 0; i < count; i++)
        for (int j = 0; j < N; j++) b[i * N + j] = next[i][j];
    if (!solve<MaxSurfaces, N>(a, b, count, N)) return false;
    for (int k = 0; k < count; k++) {
        c[k] = Dual<N>(cv[k]);
        c[k].live = true;
        for (int j = 0; j < N; j++) c[k].d[j] = b[k * N + j];
    }
    return true;
}

// The same with a finite object: the unknowns are the curvatures and the object slope u0, the residuals
// G = (c - R(c, u0, x), u0 - mag u'(c, u0, x)), and dz/dx = -(dG/dz)^-1 dG/dx. dG/dz takes lanes of its own, one per
// unknown, as there may be more unknowns than variables.
template <int N>
bool curvatureDerivativesFinite(const int* role, const Dual<N>* n, int stop, const Dual<N>* t, const double* cv, double u0v,
                                int count, double mag, Dual<N>* c, Dual<N>& u0) {
    using DZ = Dual<MaxUnknowns>;
    DZ cd[MaxSurfaces], nc[MaxSurfaces + 1], tc[MaxSurfaces], next[MaxSurfaces], uz = variable<MaxUnknowns>(u0v, count), y, u;
    for (int k = 0; k < count; k++) { cd[k] = variable<MaxUnknowns>(cv[k], k); tc[k] = DZ(t[k].v); }
    for (int k = 0; k <= count; k++) nc[k] = DZ(n[k].v);
    if (!rules(role, nc, stop, tc, cd, count, next, uz)) return false;
    marginalOut(nc, cd, tc, count, uz, y, u);
    int size = count + 1;
    double a[MaxUnknowns * MaxUnknowns], b[MaxUnknowns * N];
    for (int i = 0; i < count; i++)
        for (int j = 0; j < size; j++) a[i * MaxUnknowns + j] = (i == j ? 1.0 : 0.0) - next[i][j];
    for (int j = 0; j < size; j++) a[count * MaxUnknowns + j] = (j == count ? 1.0 : 0.0) - mag * u[j];
    // -dG/dx: the unknowns held.
    Dual<N> ch[MaxSurfaces], nx[MaxSurfaces], ux = Dual<N>(u0v), yx, uo;
    for (int k = 0; k < count; k++) ch[k] = Dual<N>(cv[k]);
    if (!rules(role, n, stop, t, ch, count, nx, ux)) return false;
    marginalOut(n, ch, t, count, ux, yx, uo);
    for (int i = 0; i < count; i++)
        for (int j = 0; j < N; j++) b[i * N + j] = nx[i][j];
    for (int j = 0; j < N; j++) b[count * N + j] = mag * uo[j];
    if (!solve<MaxUnknowns, N>(a, b, size, N)) return false;
    for (int k = 0; k < count; k++) {
        c[k] = Dual<N>(cv[k]);
        c[k].live = true;
        for (int j = 0; j < N; j++) c[k].d[j] = b[k * N + j];
    }
    u0 = Dual<N>(u0v);
    u0.live = true;
    for (int j = 0; j < N; j++) u0.d[j] = b[count * N + j];
    return true;
}

template <class T>
T modelIndex(const Problem& p, const T& v) {
    return p.p[IndexMin] + (p.p[IndexMax] - p.p[IndexMin]) / (1 + exp(-v));
}

// A variable of the lens: x[i] itself, or with T = Dual, x[i] with derivative 1 in its lane.
template <class T> struct Lane { static T of(const double* x, int i) { return variable<T::Lanes>(x[i], i); } };
template <> struct Lane<double> { static double of(const double* x, int i) { return x[i]; } };
template <class T> T lane(const double* x, int i, int) { return Lane<T>::of(x, i); }

// Layouts.Lens, Builder.Build and Layouts.WithSlab: the lens of the variables x (log element thicknesses, log air
// spaces, logit model indices), its radii from the rules, scaled to the focal length, the cover glass behind it.
template <class T>
bool build(const Problem& p, const double* x, LensT<T>& L) {
    int k = p.elements, air = 0, q = 0, nv = 3 * k;
    L.n[0] = 1;
    for (int i = 0; i <= k; i++) {
        if (i == p.stop) {
            L.role[q] = Stop; L.glass[q] = false; L.n[q + 1] = 1;
            L.t[q] = air < k ? exp(lane<T>(x, k + air++, nv)) : T(0);
            L.stop = q++;
        }
        if (i == k) break;
        // As GlassSet.Model gives it: the Schott formula with n squared constant, so sqrt(nd * nd).
        T idx = modelIndex(p, lane<T>(x, 2 * k + i, nv));
        idx = sqrt(idx * idx);
        L.role[q] = p.kinds[2 * i]; L.glass[q] = true; L.n[q + 1] = idx; L.t[q] = exp(lane<T>(x, i, nv)); q++;
        L.role[q] = p.kinds[2 * i + 1]; L.glass[q] = false; L.n[q + 1] = 1;
        L.t[q] = air < k ? exp(lane<T>(x, k + air++, nv)) : T(0); q++;
    }
    int count = q;
    L.lens = count;
    double tv[MaxSurfaces] = {}, nvv[MaxSurfaces + 1] = {}, cv[MaxSurfaces] = {};
    for (int j = 0; j < count; j++) tv[j] = value(L.t[j]);
    for (int j = 0; j <= count; j++) nvv[j] = value(L.n[j]);
    double mag = p.p[Magnification], u0v = 0;
    L.finite = mag != 0;
    if (L.finite && !(mag < 0)) return false;
    if (!curvatures(L.role, nvv, L.stop, tv, count, cv, mag, u0v)) return false;
    T u0 = 0;
    if constexpr (std::is_same<T, double>::value) {
        for (int j = 0; j < count; j++) L.c[j] = cv[j];
        u0 = u0v;
    } else if (!L.finite) {
        if (!curvatureDerivatives(L.role, L.n, L.stop, L.t, cv, count, L.c)) return false;
    } else if (!curvatureDerivativesFinite(L.role, L.n, L.stop, L.t, cv, u0v, count, mag, L.c, u0)) return false;

    // Builder.Build's scale: the focal length is -1/u' for y = 1 and u = 0 in; with a finite object the image is where the
    // ray from the axial object point crosses the axis, and the lens is scaled to the object-to-image distance if given.
    T y, u;
    marginalOut(L.n, L.c, L.t, count, T(0), y, u);
    T efl = -1 / u;
    if (!(efl > 0)) return false;
    marginalOut(L.n, L.c, L.t, count, u0, y, u);
    T image = -y / u, s;
    if (!L.finite) s = p.p[Efl] / efl;
    else {
        // An image inside the lens is built, as at infinity; only a distance to scale to needs a track that is there.
        T sum = 0;
        for (int j = 0; j < count - 1; j++) sum += L.t[j];
        T track = 1 / u0 + sum + image;
        if (p.p[ObjectToImage] > 0 && !(track > 0)) return false;
        s = p.p[ObjectToImage] > 0 ? p.p[ObjectToImage] / track : p.p[Efl] / efl;
    }
    for (int j = 0; j < count; j++) { L.t[j] *= s; L.c[j] /= s; }
    L.t[count - 1] = image * s;
    L.efl = efl * s;
    L.distance = L.finite ? s / u0 : T(Infinity);
    L.backFocus = L.t[count - 1];

    L.m = count;
    if (p.p[SlabThickness] > 0) {
        double ts = p.p[SlabThickness], ns = p.p[SlabIndex];
        L.t[count - 1] = L.t[count - 1] - ts / ns - p.p[SlabGap];
        L.role[count] = Fixed; L.glass[count] = true; L.c[count] = 0; L.t[count] = ts; L.n[count + 1] = ns;
        L.role[count + 1] = Fixed; L.glass[count + 1] = false; L.c[count + 1] = 0; L.t[count + 1] = p.p[SlabGap]; L.n[count + 2] = 1;
        L.m = count + 2;
    }
    return true;
}

// SkewTrace.Hit: the distance along the unit direction (l, m, n) from (x, y, z), in the surface's frame, to the sphere of
// curvature c through its vertex, at the intersection nearer the vertex plane; false if the ray misses it. Both roots
// are taken without 1/c, so it stays accurate, and its derivatives finite, as c goes to zero.
template <class T>
bool hit(const T& c, const T& x, const T& y, const T& z, const T& l, const T& m, const T& n, T& s) {
    T b = n - c * (x * l + y * m + z * n), cc = c * (x * x + y * y + z * z) - 2 * z;
    T disc = b * b - c * cc;
    if (disc < 0) return false;
    T q = b + (b < 0 ? -sqrt(disc) : sqrt(disc));
    if (q == 0) return false;
    s = cc / q;
    if (c != 0) {
        T far = q / c;
        if (fabs(z + far * n) < fabs(z + s * n)) s = far;
    }
    return true;
}

template <class T>
struct LandingT { T x, y, l, m, n; bool ok; };

// SkewTrace.Trace: a ray from (x, y, z), z from the first vertex, in object space, along the unit direction (l, m, nn);
// to the image plane after the last thickness.
template <class T>
LandingT<T> skewRay(const LensT<T>& L, T x, T y, T z, T l, T m, T nn) {
    const T* n = L.n; const T* t = L.t; const T* c = L.c;
    LandingT<T> fail = { T(0), T(0), T(0), T(0), T(0), false };
    for (int k = 0; k < L.m; k++) {
        T s, gx, gy, gz;
        if (c[k] == 0) {
            if (nn <= 0) return fail;
            s = -z / nn;
            gx = 0; gy = 0; gz = 1;
        } else {
            if (!hit(c[k], x, y, z, l, m, nn, s)) return fail;
            T xh = x + s * l, yh = y + s * m, zh = z + s * nn;
            gx = -xh * c[k]; gy = -yh * c[k]; gz = 1 - zh * c[k];
        }
        x += s * l; y += s * m; z += s * nn;
        T mu = n[k] / n[k + 1];
        T cos1 = l * gx + m * gy + nn * gz;
        if (cos1 < 0) { gx = -gx; gy = -gy; gz = -gz; cos1 = -cos1; }
        T cos2sq = 1 - mu * mu * (1 - cos1 * cos1);
        if (cos2sq < 0) return fail;
        T g = sqrt(cos2sq) - mu * cos1;
        l = mu * l + g * gx; m = mu * m + g * gy; nn = mu * nn + g * gz;
        z -= t[k];
    }
    if (nn <= 0) return fail;
    T toImage = -z / nn;
    LandingT<T> out = { x + toImage * l, y + toImage * m, l, m, nn, true };
    return out;
}

constexpr double Pi = 3.14159265358979323846;

// Conjugates.Pupil: the entrance pupil's distance from the first vertex and its radius. False if the stop is not imaged
// into object space.
template <class T>
bool pupil(const Problem& p, const LensT<T>& L, T& z, T& radius, T* yb, T* ub) {
    if (!chief(L.n, L.stop, L.t, L.c, L.m, yb, ub)) return false;
    T ys[MaxSurfaces];
    marginalHeights(L.n, L.c, L.t, L.m, ys);
    T stopHeight = ys[L.stop];
    T stopEdge = L.efl / (2 * p.p[FNumber]) * stopHeight;
    z = -yb[0]; radius = stopEdge / stopHeight;
    return true;
}

// Conjugates.ObjectHeight: the object's height at fraction of the field, below the axis; pupilZ the entrance pupil's.
template <class T>
T objectHeight(const Problem& p, const LensT<T>& L, double fraction, const T& pupilZ) {
    if (p.p[FieldIsHeight] != 0) return T(fraction * p.p[HalfField]);
    return tan(fraction * p.p[HalfField] * Pi / 180) * (L.distance + pupilZ);
}

// Conjugates.Ray then SkewTrace.Trace: the ray at fraction of the field through the pupil point (px, py), fractions of
// its radius; height, with a finite object, the object's at that fraction.
template <class T>
LandingT<T> fieldRay(const Problem& p, const LensT<T>& L, double fraction, double px, double py, const T& pupilZ,
                     const T& pupilR, const T& height) {
    T x = px * pupilR, y = py * pupilR;
    if (!L.finite) {
        double th = fraction * p.p[HalfField] * Pi / 180;
        return skewRay(L, x, y, pupilZ, T(0), T(sin(th)), T(cos(th)));
    }
    T dx = x, dy = y + height, dz = pupilZ + L.distance;
    T norm = sqrt(dx * dx + dy * dy + dz * dz);
    return skewRay(L, x, y, pupilZ, dx / norm, dy / norm, dz / norm);
}

// SpotMerit's pupil: six Gauss-Legendre rings in rho squared, eight points each, weighted.
inline void pupilPoint(int i, double& px, double& py, double& w) {
    const double gx[6] = { -0.9324695142031521, -0.6612093864662645, -0.2386191860831969, 0.2386191860831969, 0.6612093864662645, 0.9324695142031521 };
    const double gw[6] = { 0.1713244923791704, 0.3607615730481386, 0.4679139345726910, 0.4679139345726910, 0.3607615730481386, 0.1713244923791704 };
    int r = i / 8, a = i % 8;
    double rho = sqrt((gx[r] + 1) / 2);
    double th = 2 * 3.14159265358979323846 * (a + 0.5) / 8;
    px = rho * sin(th); py = rho * cos(th); w = gw[r] / 2 / 8;
}

// SpotMerit.Residuals at one wavelength: each ray's error from its field's centroid on the best-focus plane.
template <class T>
bool spot(const Problem& p, const LensT<T>& L, JudgementT<T>& J, SpotRays<T>& R) {
    T yb[MaxSurfaces], ub[MaxSurfaces], pupilZ, pupilR;
    if (!pupil(p, L, pupilZ, pupilR, yb, ub)) return false;
    const double fields[Fields] = { 0.0, 0.7, 1.0 };
    double W[PupilRays], PX[PupilRays], PY[PupilRays], wsum = 0;
    T e2[Fields], ef[Fields], f2[Fields], cx[Fields], cy[Fields], cdx[Fields], cdy[Fields];
    for (int i = 0; i < PupilRays; i++) { pupilPoint(i, PX[i], PY[i], W[i]); wsum += W[i]; }
    for (int f = 0; f < Fields; f++) {
        // The lens is rotationally symmetric. On axis, each ring's eight points are one ray, (0, rho), turned; off axis,
        // the ray at (-px, py) is the mirror image, in the meridional plane, of the one at (px, py): points 7 - a and a of
        // a ring. So 6 + 24 + 24 rays stand for 144; the C# code traces them all, and agrees to rounding.
        T height = L.finite ? objectHeight(p, L, fields[f], pupilZ) : T(0);
        for (int r = 0; r < PupilRays / 8; r++) {
            if (f == 0) {
                double rho = sqrt(PX[8 * r] * PX[8 * r] + PY[8 * r] * PY[8 * r]);
                LandingT<T> g = fieldRay(p, L, fields[f], 0, rho, pupilZ, pupilR, height);
                if (!g.ok) return false;
                T radial = g.y / rho, slope = g.m / g.n / rho;
                for (int a = 0; a < 8; a++) {
                    int i = 8 * r + a;
                    R.X[f][i] = PX[i] * radial; R.Y[f][i] = PY[i] * radial; R.DX[f][i] = PX[i] * slope; R.DY[f][i] = PY[i] * slope;
                }
                continue;
            }
            for (int a = 0; a < 4; a++) {
                int i = 8 * r + a, mirror = 8 * r + 7 - a;
                LandingT<T> g = fieldRay(p, L, fields[f], PX[i], PY[i], pupilZ, pupilR, height);
                if (!g.ok) return false;
                R.X[f][i] = g.x; R.Y[f][i] = g.y; R.DX[f][i] = g.l / g.n; R.DY[f][i] = g.m / g.n;
                R.X[f][mirror] = -g.x; R.Y[f][mirror] = g.y; R.DX[f][mirror] = -R.DX[f][i]; R.DY[f][mirror] = R.DY[f][i];
            }
        }
        T mx = 0, my = 0, mdx = 0, mdy = 0;
        for (int i = 0; i < PupilRays; i++) {
            double w = W[i];
            mx += w * R.X[f][i]; my += w * R.Y[f][i]; mdx += w * R.DX[f][i]; mdy += w * R.DY[f][i];
        }
        mx /= wsum; my /= wsum; mdx /= wsum; mdy /= wsum;
        cx[f] = mx; cy[f] = my; cdx[f] = mdx; cdy[f] = mdy;
        T a = 0, b = 0, d = 0;
        for (int i = 0; i < PupilRays; i++) {
            T ex = R.X[f][i] - mx, ey = R.Y[f][i] - my, fx = R.DX[f][i] - mdx, fy = R.DY[f][i] - mdy;
            a += W[i] * (ex * ex + ey * ey); b += W[i] * (ex * fx + ey * fy); d += W[i] * (fx * fx + fy * fy);
        }
        e2[f] = a / wsum; ef[f] = b / wsum; f2[f] = d / wsum;
    }
    T num = 0, den = 0;
    for (int f = 0; f < Fields; f++) { num += ef[f]; den += f2[f]; }
    T z = den > 0 ? -num / den : T(0);
    double total = 0;
    for (int f = 0; f < Fields; f++) {
        J.fieldRms[f] = sqrt(fmax(0.0, value(e2[f] + 2 * z * ef[f] + z * z * f2[f])));
        total += J.fieldRms[f] * J.fieldRms[f];
    }
    J.rms = sqrt(total / Fields);
    int k = 0;
    for (int f = 0; f < Fields; f++)
        for (int i = 0; i < PupilRays; i++) {
            double s = sqrt(W[i] / wsum / Fields);
            J.residuals[k++] = s * (R.X[f][i] + z * R.DX[f][i] - cx[f] - z * cdx[f]);
            J.residuals[k++] = s * (R.Y[f][i] + z * R.DY[f][i] - cy[f] - z * cdy[f]);
        }
    J.count = k;
    return true;
}

// LensDrawing.Rim's meridional trace: the ray's height at each surface; false if it fails.
template <class T>
bool meridional(const LensT<T>& L, const T* vertex, const T& start, const T& y0, const T& tan, T* heights) {
    T norm = sqrt(1 + tan * tan);
    T m = tan / norm, nn = 1 / norm;
    T y = y0, z = start;
    for (int k = 0; k < L.m; k++) {
        T zl = z - vertex[k];
        T s, ny, nz;
        if (L.c[k] == 0) { s = -zl / nn; ny = 0; nz = 1; }
        else {
            if (!hit(L.c[k], T(0), y, zl, T(0), m, nn, s)) return false;
            ny = -(y + s * m) * L.c[k]; nz = 1 - (zl + s * nn) * L.c[k];
        }
        y += s * m; z += s * nn;
        heights[k] = y;
        T mu = L.n[k] / L.n[k + 1], cos1 = m * ny + nn * nz;
        if (cos1 < 0) { ny = -ny; nz = -nz; cos1 = -cos1; }
        T cos2 = 1 - mu * mu * (1 - cos1 * cos1);
        if (cos2 < 0) return false;
        T g = sqrt(cos2) - mu * cos1;
        m = mu * m + g * ny; nn = mu * nn + g * nz;
    }
    return true;
}

// LensDrawing.SemiDiameters, or the paraxial fallback (Conjugates.MarginalHeights and ChiefHeights), then
// LensDrawing.Rims: each surface's semi-diameter as drawn.
template <class T>
void rims(const Problem& p, const LensT<T>& L, T* h) {
    T vertex[MaxSurfaces + 1];
    vertex[0] = 0;
    for (int q = 0; q < L.m; q++) vertex[q + 1] = vertex[q] + L.t[q];
    T yb[MaxSurfaces], ub[MaxSurfaces], ym[MaxSurfaces], pupilZ = 0, pupilR = 0;
    bool chiefOk = pupil(p, L, pupilZ, pupilR, yb, ub);
    T start = fmin(T(0.0), pupilZ) - 0.12 * vertex[L.m];
    if (L.finite) start = fmax(start, -L.distance);
    T semi[MaxSurfaces], heights[MaxSurfaces];
    for (int q = 0; q < L.m; q++) semi[q] = 0;
    int traced = 0;
    const double fields[3] = { 0.0, 0.7, 1.0 };
    const double rhos[3] = { -1.0, 0.0, 1.0 };
    for (int fi = 0; fi < 3 && chiefOk; fi++)
        for (int ri = 0; ri < 3; ri++) {
            // Conjugates.Ray's direction in the meridional plane, as a slope.
            T yp = rhos[ri] * pupilR, tn;
            if (!L.finite) {
                double th = fields[fi] * p.p[HalfField] * Pi / 180;
                tn = T(sin(th)) / T(cos(th));
            } else {
                T dy = yp + objectHeight(p, L, fields[fi], pupilZ), dz = pupilZ + L.distance;
                T norm = sqrt(T(0) * T(0) + dy * dy + dz * dz);
                tn = (dy / norm) / (dz / norm);
            }
            T y0 = yp + (start - pupilZ) * tn;
            if (!meridional(L, vertex, start, y0, tn, heights)) continue;
            for (int q = 0; q < L.m; q++) semi[q] = fmax(semi[q], fabs(heights[q]));
            traced++;
        }
    if (traced == 9) for (int q = 0; q < L.m; q++) semi[q] *= 1.04;
    else {
        T u0 = L.finite ? 1 / L.distance : T(0);
        T y1 = L.finite ? pupilR * L.distance / (L.distance + pupilZ) : pupilR;
        T tanField = L.finite ? objectHeight(p, L, 1, pupilZ) / (L.distance - yb[0]) : T(tan(p.p[HalfField] * Pi / 180));
        marginalHeights(L.n, L.c, L.t, L.m, ym, u0);
        for (int q = 0; q < L.m; q++) semi[q] = fabs(ym[q] * y1) + fabs(yb[q] * tanField);
    }
    for (int q = 0; q < L.m; q++) h[q] = semi[q];
    for (int q = 0; q < L.m - 1; q++) {
        if (!L.glass[q]) continue;
        int end = q;
        while (end + 1 < L.m - 1 && L.glass[end + 1]) end++;
        T hh = 0;
        for (int s = q; s <= end + 1; s++) hh = fmax(hh, semi[s]);
        for (int s = q; s <= end + 1; s++) h[s] = hh;
        q = end;
    }
}

template <class T>
bool sagOf(const T& c, const T& r, T& sag) {
    T s = 1 - c * c * r * r;
    if (s <= 0) return false;
    sag = c * r * r / (1 + sqrt(s));
    return true;
}

// Layouts.Judge: the spot's residuals, then each limit's shortfall, mm, times weight.
template <class T>
int judge(const Problem& p, const LensT<T>& L, double weight, JudgementT<T>& J, SpotRays<T>& R) {
    if (!spot(p, L, J, R)) return RayFails;
    T h[MaxSurfaces];
    rims(p, L, h);
    double f = p.p[Efl];          // the limits' unit (Layouts.Judge)
    T limits[MaxLimits];
    int nl = 0;
    for (int q = 0; q < L.lens - 1; q++) {
        T s0, s1;
        if (!sagOf(L.c[q], h[q], s0) || !sagOf(L.c[q + 1], h[q + 1], s1)) return EdgeFails;
        if (L.glass[q]) {
            T a = T(0.0), b = T(0.0);
            sagOf(L.c[q], h[q], a); sagOf(L.c[q + 1], h[q], b);
            limits[nl++] = fmax(T(0.0), p.p[MinCenter] * f - L.t[q]);
            limits[nl++] = fmax(T(0.0), p.p[MinEdge] * f - (L.t[q] - a + b));
        } else {
            T reach = fmin(h[q], h[q + 1]), edge = Infinity;
            for (int i = 1; i <= 8; i++) {
                T y = reach * i / 8, a = T(0.0), b = T(0.0);
                sagOf(L.c[q], y, a); sagOf(L.c[q + 1], y, b);
                edge = fmin(edge, L.t[q] - a + b);
            }
            limits[nl++] = fmax(T(0.0), p.p[MinAirEdge] * f - edge);
            limits[nl++] = fmax(T(0.0), p.p[MinAirCenter] * f - L.t[q]);
        }
    }
    // Distortion: the full-field chief ray from the center of the entrance pupil, against the paraxial image height (f
    // tan(field), or the magnification times the object's height).
    T yb[MaxSurfaces], ub[MaxSurfaces], pupilZ, pupilR;
    if (!pupil(p, L, pupilZ, pupilR, yb, ub)) return ChiefFails;
    T height = L.finite ? objectHeight(p, L, 1, pupilZ) : T(0);
    LandingT<T> ch = fieldRay(p, L, 1, 0, 0, pupilZ, pupilR, height);
    if (!ch.ok) return ChiefFails;
    T ideal = L.finite ? -p.p[Magnification] * height : L.efl * tan(1 * p.p[HalfField] * Pi / 180);
    T distortion = ch.y / ideal - 1;
    J.distortion = value(distortion);
    limits[nl++] = fmax(T(0.0), fabs(distortion) - p.p[MaxDistortion]) * fabs(ideal);
    T angle = atan2(sqrt(ch.l * ch.l + ch.m * ch.m), fabs(ch.n)) * 180 / Pi * (ch.m * ch.y < 0 ? -1 : 1);
    J.chiefAngle = value(angle);
    if (p.p[MaxChiefAngle] != 0) {
        double d2r = Pi / 180;
        limits[nl++] = fmax(T(0.0), tan(fabs(angle) * d2r) - tan(fabs(p.p[MaxChiefAngle]) * d2r)) * p.p[MinBackFocus] * f;
    }
    // The working f-number (Conjugates.WorkingFNumber), with a finite object: the slope the image-side cone lacks, over
    // a focal length.
    if (L.finite && p.p[MaxWorkingFNumberRatio] > 0) {
        double most = p.p[MaxWorkingFNumberRatio] * p.p[FNumber] * (1 - p.p[Magnification]);
        T u0 = 1 / L.distance, y1 = pupilR * L.distance / (L.distance + pupilZ), ym, um;
        marginalOut(L.n, L.c, L.t, L.m, u0, ym, um);
        T working = 1 / (2 * fabs(y1 * um));
        limits[nl++] = fmax(T(0.0), 1 / (2 * most) - 1 / (2 * working)) * f;
    }
    T backFocus = L.backFocus;
    if (L.lens < L.m) {
        backFocus -= L.t[L.lens] / L.n[L.lens + 1];
        limits[nl++] = fmax(T(0.0), p.p[MinAirCenter] * f - L.t[L.lens - 1]);
    }
    J.backFocus = value(backFocus);
    limits[nl++] = fmax(T(0.0), p.p[MinBackFocus] * f - backFocus);
    T length = 0;
    for (int q = 0; q < L.m; q++) length += L.t[q];
    J.length = value(length);
    limits[nl++] = fmax(T(0.0), length - p.p[MaxLength] * f);
    double total = 0;
    for (int i = 0; i < nl; i++) { total += value(limits[i]); J.residuals[J.count + i] = weight * limits[i]; }
    J.count += nl;
    J.violation = total;
    return Ok;
}

#ifdef SF_PROFILE
struct Counts { long evals, duals, iterations, minimizes; };
inline Counts counts;
#define SF_COUNT(x) (counts.x++)
#else
#define SF_COUNT(x) ((void)0)
#endif

// Layouts.Evaluate.
template <class T>
int evaluate(const Problem& p, const double* x, double weight, LensT<T>& L, JudgementT<T>& J, SpotRays<T>& R) {
    if constexpr (IsDual<T>::value) SF_COUNT(duals); else SF_COUNT(evals);
    if (!build(p, x, L)) return NotBuilt;
    return judge(p, L, weight, J, R);
}

// The dual-number evaluation's lens, judgement and rays, for N lanes.
template <int N>
struct DualWork {
    LensT<Dual<N>> lens;
    JudgementT<Dual<N>> e;
    SpotRays<Dual<N>> rays;
};

// Layouts.Minimize's workspace: the current, trial and column judgements, the Jacobian and normal equations, and room
// for the dual-number evaluation of any number of elements.
struct Work {
    Lens lens;
    Judgement e, et, ej;
    SpotRays<double> rays;
    double jac[MaxVariables][MaxResiduals];
    double a[MaxVariables * MaxVariables], b[MaxVariables * MaxVariables], g[MaxVariables], step[MaxVariables];
    double x[MaxVariables], xt[MaxVariables], xj[MaxVariables];
    alignas(alignof(DualWork<MaxVariables>)) unsigned char dual[sizeof(DualWork<MaxVariables>)];
};

// The exact Jacobian of the residuals at x into w.jac, by one evaluation in dual numbers of N = 3 k lanes; count gets
// the number of residuals. The status of the evaluation.
template <int N>
int exactJacobian(const Problem& p, const double* x, double weight, Work& w, int& count) {
    DualWork<N>* d = new (w.dual) DualWork<N>;
    int rc = evaluate(p, x, weight, d->lens, d->e, d->rays);
    if (rc != Ok) return rc;
    count = d->e.count;
    for (int i = 0; i < count; i++) {
        const Dual<N>& r = d->e.residuals[i];
        for (int j = 0; j < N; j++) w.jac[j][i] = r[j];
    }
    return Ok;
}

inline int exactJacobian(const Problem& p, const double* x, double weight, Work& w, int& count) {
    switch (p.elements) {
    case 1: return exactJacobian<3>(p, x, weight, w, count);
    case 2: return exactJacobian<6>(p, x, weight, w, count);
    case 3: return exactJacobian<9>(p, x, weight, w, count);
    case 4: return exactJacobian<12>(p, x, weight, w, count);
    case 5: return exactJacobian<15>(p, x, weight, w, count);
    case 6: return exactJacobian<18>(p, x, weight, w, count);
    case 7: return exactJacobian<21>(p, x, weight, w, count);
    case 8: return exactJacobian<24>(p, x, weight, w, count);
    default: return BadInput;
    }
}

// The Jacobian of the residuals at w.x, m of them, into w.jac: exactly, by one dual-number evaluation, or by forward
// differences as the C# code takes them (a column whose evaluation fails, zero). False if the exact evaluation does not
// follow the double one, which it always should.
inline bool jacobian(const Problem& p, int nv, int m, double weight, Work& w) {
    if (p.p[Derivatives] != 0) {
        int count = 0;
        return exactJacobian(p, w.x, weight, w, count) == Ok && count == m;
    }
    for (int j = 0; j < nv; j++) {
        const double h = 1e-5;
        for (int v = 0; v < nv; v++) w.xj[v] = w.x[v];
        w.xj[j] += h;
        bool ok = evaluate(p, w.xj, weight, w.lens, w.ej, w.rays) == Ok && w.ej.count == m;
        for (int i = 0; i < m; i++) w.jac[j][i] = ok ? (w.ej.residuals[i] - w.e.residuals[i]) / h : 0;
    }
    return true;
}

// Layouts.Levenberg: Levenberg-Marquardt from x (in place) at one weight of the limits; false if x cannot be judged.
inline bool levenberg(const Problem& p, int nv, int iterations, double weight, Work& w) {
    if (evaluate(p, w.x, weight, w.lens, w.e, w.rays) != Ok) return false;
    double norm = w.e.norm();
    double mu = 1e-3;
    int slow = 0;
    for (int it = 0; it < iterations && slow < 3; it++) {
        int m = w.e.count;
        SF_COUNT(iterations);
        if (!jacobian(p, nv, m, weight, w)) break;
        double diagMax = 0;
        for (int r = 0; r < nv; r++) {
            for (int c = r; c < nv; c++) {
                double s = 0;
                for (int i = 0; i < m; i++) s += w.jac[r][i] * w.jac[c][i];
                w.a[r * MaxVariables + c] = w.a[c * MaxVariables + r] = s;
            }
            double t = 0;
            for (int i = 0; i < m; i++) t += w.jac[r][i] * w.e.residuals[i];
            w.g[r] = -t;
        }
        for (int r = 0; r < nv; r++) diagMax = fmax(diagMax, w.a[r * MaxVariables + r]);
        double floor = 1e-6 * diagMax + 1e-300;
        bool moved = false;
        while (mu < 1e10) {
            for (int i = 0; i < nv * MaxVariables; i++) w.b[i] = w.a[i];
            for (int r = 0; r < nv; r++) { w.b[r * MaxVariables + r] += mu * (w.a[r * MaxVariables + r] + floor); w.step[r] = w.g[r]; }
            if (!solve<MaxVariables>(w.b, w.step, nv)) { mu *= 4; continue; }
            for (int v = 0; v < nv; v++) w.xt[v] = fmin(12.0, fmax(-12.0, w.x[v] + w.step[v]));
            if (evaluate(p, w.xt, weight, w.lens, w.et, w.rays) == Ok) {
                double nt = w.et.norm();
                if (nt < norm) {
                    slow = nt > (1 - 1e-4) * norm ? slow + 1 : 0;
                    for (int v = 0; v < nv; v++) w.x[v] = w.xt[v];
                    w.e = w.et;
                    norm = nt;
                    mu = fmax(mu / 3, 1e-9);
                    moved = true;
                    break;
                }
            }
            mu *= 4;
        }
        if (!moved) break;
    }
    return true;
}

// Layouts.Minimize: the limits' weight raised tenfold, up to four times, while the result is outside them. The result
// (at the last weight) is left in w.x and w.e.
inline bool minimize(const Problem& p, int iterations, Work& w) {
    SF_COUNT(minimizes);
    int nv = 3 * p.elements;
    bool any = false;
    for (double weight = 1; weight <= 1e4; weight *= 10) {
        if (!levenberg(p, nv, iterations, weight, w)) return false;
        any = true;
        if (w.e.violation <= 1e-4) break;
    }
    return any;
}

} // namespace sf
