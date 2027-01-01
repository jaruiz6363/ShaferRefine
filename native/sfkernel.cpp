// The kernel's C interface. See sfkernel.h.
#include <memory>
#include <new>
#include "layout.inl"

#if defined(_WIN32)
#define SF_API extern "C" __declspec(dllexport)
#else
#define SF_API extern "C" __attribute__((visibility("default")))
#endif

namespace {
bool load(sf::Problem& p, int elements, int stop, const int* kinds, const double* params) {
    if (elements < 1 || elements > sf::MaxElements || stop < 0 || stop > elements || !kinds || !params) return false;
    p.elements = elements;
    p.stop = stop;
    for (int i = 0; i < 2 * elements; i++) {
        if (kinds[i] != sf::Concentric && kinds[i] != sf::Aplanatic) return false;
        p.kinds[i] = kinds[i];
    }
    for (int i = 0; i < sf::ParamCount; i++) p.p[i] = params[i];
    return true;
}

void summary(const sf::Judgement& j, double* out) {
    out[0] = j.rms; out[1] = j.fieldRms[0]; out[2] = j.fieldRms[1]; out[3] = j.fieldRms[2];
    out[4] = j.distortion; out[5] = j.length; out[6] = j.violation; out[7] = j.backFocus; out[8] = j.chiefAngle;
    out[9] = j.norm();
}

// One workspace per thread, kept: it is some 450 KB, and a fresh one per call cost more than the evaluation.
sf::Work* workspace() {
    thread_local std::unique_ptr<sf::Work> w(new (std::nothrow) sf::Work);
    return w.get();
}
} // namespace

// The interface's version: the C# side refuses a kernel of another.
SF_API int sf_version() { return 3; }

SF_API int sf_max_residuals() { return sf::MaxResiduals; }

// Judges the lens of x: out gets [rms, rms at 0, 0.7 and 1 field, distortion, length, violation, back focus, chief-ray
// angle, norm]; residuals, if given (room for sf_max_residuals()), every residual, and count their number.
SF_API int sf_layout_evaluate(int elements, int stop, const int* kinds, const double* params, const double* x, double weight,
                              double* out, double* residuals, int* count) {
    sf::Problem p;
    if (!load(p, elements, stop, kinds, params) || !x || !out) return sf::BadInput;
    sf::Work* w = workspace();
    if (!w) return sf::BadInput;
    int rc = sf::evaluate(p, x, weight, w->lens, w->e, w->rays);
    if (rc != sf::Ok) return rc;
    summary(w->e, out);
    if (residuals) for (int i = 0; i < w->e.count; i++) residuals[i] = w->e.residuals[i];
    if (count) *count = w->e.count;
    return sf::Ok;
}

// The exact Jacobian of the residuals at x: jac[j * count + i] is residual i's derivative in variable j; room for
// 3 * elements * sf_max_residuals().
SF_API int sf_layout_jacobian(int elements, int stop, const int* kinds, const double* params, const double* x, double weight,
                              double* jac, int* count) {
    sf::Problem p;
    if (!load(p, elements, stop, kinds, params) || !x || !jac || !count) return sf::BadInput;
    sf::Work* w = workspace();
    if (!w) return sf::BadInput;
    int m = 0, rc = sf::exactJacobian(p, x, weight, *w, m);
    if (rc != sf::Ok) return rc;
    int nv = 3 * elements;
    for (int j = 0; j < nv; j++)
        for (int i = 0; i < m; i++) jac[j * m + i] = w->jac[j][i];
    *count = m;
    return sf::Ok;
}

// Layouts.Minimize from x0: x gets the result and out its summary, as sf_layout_evaluate's.
SF_API int sf_layout_minimize(int elements, int stop, const int* kinds, const double* params, int iterations,
                              const double* x0, double* x, double* out) {
    sf::Problem p;
    if (!load(p, elements, stop, kinds, params) || !x0 || !x || !out || iterations < 0) return sf::BadInput;
    sf::Work* w = workspace();
    if (!w) return sf::BadInput;
    int nv = 3 * elements;
    for (int v = 0; v < nv; v++) w->x[v] = x0[v];
    if (!sf::minimize(p, iterations, *w)) return sf::NotBuilt;
    for (int v = 0; v < nv; v++) x[v] = w->x[v];
    summary(w->e, out);
    return sf::Ok;
}
