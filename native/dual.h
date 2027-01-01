// Forward-mode dual numbers: a value and its derivatives with respect to N variables, N fixed when compiled (3 per
// element), so that the loops over the lanes unroll and vectorize. The kernel's functions are templates on their scalar;
// with double they are the plain evaluation, with Dual<N> they carry the derivatives exactly. Every operation computes
// its value exactly as the double operation does, so a Dual evaluation has the same value, bit for bit, as the double
// one, and takes the same branches.
//
// live is false for a constant, whose lanes are not read.
#pragma once
#include <math.h>
#include "sfkernel.h"

namespace sf {

template <int N>
struct Dual {
    static constexpr int Lanes = N;
    double v;
    bool live;
    double d[N];
    Dual() : v(0), live(false) {}
    Dual(double x) : v(x), live(false) {}
    double operator[](int k) const { return live ? d[k] : 0.0; }
};

template <class T> struct IsDual { static constexpr bool value = false; };
template <int N> struct IsDual<Dual<N>> { static constexpr bool value = true; };

// A variable: value x, derivative 1 in lane i.
template <int N>
inline Dual<N> variable(double x, int i) {
    Dual<N> r(x);
    r.live = true;
    for (int k = 0; k < N; k++) r.d[k] = k == i ? 1.0 : 0.0;
    return r;
}

inline double value(double x) { return x; }
template <int N> inline double value(const Dual<N>& x) { return x.v; }

// f(a), its lanes f'(a) times a's.
template <int N>
inline Dual<N> chain(double v, const Dual<N>& a, double slope) {
    Dual<N> r(v);
    r.live = a.live;
    if (a.live) for (int k = 0; k < N; k++) r.d[k] = slope * a.d[k];
    return r;
}

template <int N> inline Dual<N> operator-(const Dual<N>& a) { return chain(-a.v, a, -1.0); }

template <int N>
inline Dual<N> operator+(const Dual<N>& a, const Dual<N>& b) {
    Dual<N> r(a.v + b.v);
    r.live = a.live || b.live;
    if (a.live && b.live) for (int k = 0; k < N; k++) r.d[k] = a.d[k] + b.d[k];
    else if (a.live) for (int k = 0; k < N; k++) r.d[k] = a.d[k];
    else if (b.live) for (int k = 0; k < N; k++) r.d[k] = b.d[k];
    return r;
}

template <int N>
inline Dual<N> operator-(const Dual<N>& a, const Dual<N>& b) {
    Dual<N> r(a.v - b.v);
    r.live = a.live || b.live;
    if (a.live && b.live) for (int k = 0; k < N; k++) r.d[k] = a.d[k] - b.d[k];
    else if (a.live) for (int k = 0; k < N; k++) r.d[k] = a.d[k];
    else if (b.live) for (int k = 0; k < N; k++) r.d[k] = -b.d[k];
    return r;
}

template <int N>
inline Dual<N> operator*(const Dual<N>& a, const Dual<N>& b) {
    Dual<N> r(a.v * b.v);
    r.live = a.live || b.live;
    if (a.live && b.live) for (int k = 0; k < N; k++) r.d[k] = a.d[k] * b.v + a.v * b.d[k];
    else if (a.live) for (int k = 0; k < N; k++) r.d[k] = a.d[k] * b.v;
    else if (b.live) for (int k = 0; k < N; k++) r.d[k] = a.v * b.d[k];
    return r;
}

template <int N>
inline Dual<N> operator/(const Dual<N>& a, const Dual<N>& b) {
    Dual<N> r(a.v / b.v);
    r.live = a.live || b.live;
    double inv = 1.0 / b.v, q = r.v * inv;
    if (a.live && b.live) for (int k = 0; k < N; k++) r.d[k] = a.d[k] * inv - q * b.d[k];
    else if (a.live) for (int k = 0; k < N; k++) r.d[k] = a.d[k] * inv;
    else if (b.live) for (int k = 0; k < N; k++) r.d[k] = -q * b.d[k];
    return r;
}

// With a double on one side: the double is a constant.
#define SF_DUAL_MIXED(op) \
    template <int N> inline Dual<N> operator op(const Dual<N>& a, double b) { return a op Dual<N>(b); } \
    template <int N> inline Dual<N> operator op(double a, const Dual<N>& b) { return Dual<N>(a) op b; }
SF_DUAL_MIXED(+) SF_DUAL_MIXED(-) SF_DUAL_MIXED(*) SF_DUAL_MIXED(/)
#undef SF_DUAL_MIXED

template <int N> inline Dual<N>& operator+=(Dual<N>& a, const Dual<N>& b) { a = a + b; return a; }
template <int N> inline Dual<N>& operator-=(Dual<N>& a, const Dual<N>& b) { a = a - b; return a; }
template <int N> inline Dual<N>& operator*=(Dual<N>& a, const Dual<N>& b) { a = a * b; return a; }
template <int N> inline Dual<N>& operator/=(Dual<N>& a, const Dual<N>& b) { a = a / b; return a; }
template <int N> inline Dual<N>& operator+=(Dual<N>& a, double b) { a.v += b; return a; }
template <int N> inline Dual<N>& operator-=(Dual<N>& a, double b) { a.v -= b; return a; }
template <int N> inline Dual<N>& operator*=(Dual<N>& a, double b) { a = a * b; return a; }
template <int N> inline Dual<N>& operator/=(Dual<N>& a, double b) { a = a / b; return a; }

// Comparisons are of values: the branches a Dual evaluation takes are the double evaluation's.
#define SF_DUAL_COMPARE(op) \
    template <int N> inline bool operator op(const Dual<N>& a, const Dual<N>& b) { return a.v op b.v; } \
    template <int N> inline bool operator op(const Dual<N>& a, double b) { return a.v op b; } \
    template <int N> inline bool operator op(double a, const Dual<N>& b) { return a op b.v; }
SF_DUAL_COMPARE(<) SF_DUAL_COMPARE(>) SF_DUAL_COMPARE(<=) SF_DUAL_COMPARE(>=) SF_DUAL_COMPARE(==) SF_DUAL_COMPARE(!=)
#undef SF_DUAL_COMPARE

using ::sqrt; using ::exp; using ::fabs; using ::fmax; using ::fmin; using ::atan2; using ::tan; using ::sin; using ::cos;

template <int N> inline Dual<N> sqrt(const Dual<N>& a) { double s = ::sqrt(a.v); return chain(s, a, 0.5 / s); }
template <int N> inline Dual<N> exp(const Dual<N>& a) { double e = ::exp(a.v); return chain(e, a, e); }
template <int N> inline Dual<N> fabs(const Dual<N>& a) { return chain(::fabs(a.v), a, a.v < 0 ? -1.0 : 1.0); }
template <int N> inline Dual<N> tan(const Dual<N>& a) { double t = ::tan(a.v); return chain(t, a, 1 + t * t); }
template <int N> inline Dual<N> atan2(const Dual<N>& y, const Dual<N>& x) {
    double r2 = x.v * x.v + y.v * y.v;
    Dual<N> r(::atan2(y.v, x.v));
    r.live = x.live || y.live;
    if (r.live) for (int k = 0; k < N; k++) r.d[k] = (y[k] * x.v - y.v * x[k]) / r2;
    return r;
}

// The larger or smaller, as fmax and fmin choose it (a NaN loses); its derivatives are the chosen one's.
template <int N> inline Dual<N> fmax(const Dual<N>& a, const Dual<N>& b) { return ::fmax(a.v, b.v) == a.v && a.v == a.v ? a : b; }
template <int N> inline Dual<N> fmin(const Dual<N>& a, const Dual<N>& b) { return ::fmin(a.v, b.v) == a.v && a.v == a.v ? a : b; }
template <int N> inline Dual<N> fmax(const Dual<N>& a, double b) { return fmax(a, Dual<N>(b)); }
template <int N> inline Dual<N> fmax(double a, const Dual<N>& b) { return fmax(Dual<N>(a), b); }
template <int N> inline Dual<N> fmin(const Dual<N>& a, double b) { return fmin(a, Dual<N>(b)); }
template <int N> inline Dual<N> fmin(double a, const Dual<N>& b) { return fmin(Dual<N>(a), b); }

} // namespace sf
