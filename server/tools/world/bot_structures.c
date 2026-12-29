/* Clips static mesh triangles against 0.25 m columns; see bot_structures.py.
   gcc -O2 -shared -fPIC -o bot_structures.so bot_structures.c -lm */
#include <math.h>
#include <stdlib.h>
#include <string.h>

typedef struct { int col; float lo, hi; } Rec;
static Rec *recs; static long count, room;
static void push(int col, float lo, float hi) {
    if (count == room) { room = room ? room * 2 : 1 << 16; recs = realloc(recs, room * sizeof(Rec)); }
    recs[count++] = (Rec){col, lo, hi};
}
static int clip(const double *in, int n, double *out, int axis, double at, int keepAbove) {
    int m = 0;
    for (int i = 0; i < n; i++) {
        const double *a = in + i * 3, *b = in + ((i + 1) % n) * 3;
        double da = keepAbove ? a[axis] - at : at - a[axis], db = keepAbove ? b[axis] - at : at - b[axis];
        if (da >= 0) { memcpy(out + 3 * m++, a, 24); }
        if ((da >= 0) != (db >= 0)) {
            double t = da / (da - db);
            for (int k = 0; k < 3; k++) out[3 * m + k] = a[k] + (b[k] - a[k]) * t;
            m++;
        }
    }
    return m;
}
static int order(const void *l, const void *r) {
    const Rec *a = l, *b = r;
    if (a->col != b->col) return a->col < b->col ? -1 : 1;
    return a->lo < b->lo ? -1 : a->lo > b->lo;
}
/* tri: 9 floats each. Returns the number of merged spans; read them with take(). */
long columns(const float *tri, long triangles, double cell, double x0, double z0, int width, int depth, double join) {
    count = 0;
    double a[64 * 3], b[64 * 3], s[64 * 3], c[64 * 3];
    for (long t = 0; t < triangles; t++) {
        const float *p = tri + t * 9;
        double lx = 1e30, hx = -1e30;
        for (int i = 0; i < 3; i++) {
            a[i * 3] = (p[i * 3] - x0) / cell; a[i * 3 + 1] = p[i * 3 + 1]; a[i * 3 + 2] = (p[i * 3 + 2] - z0) / cell;
            lx = fmin(lx, a[i * 3]); hx = fmax(hx, a[i * 3]);
        }
        for (int x = (int)fmax(0, floor(lx)); x <= (int)fmin(width - 1, floor(hx)); x++) {
            int n = clip(a, 3, b, 0, x + 0.002, 1); if (n < 1) continue;
            n = clip(b, n, s, 0, x + 0.998, 0); if (n < 1) continue;
            double lz = 1e30, hz = -1e30;
            for (int i = 0; i < n; i++) { lz = fmin(lz, s[i * 3 + 2]); hz = fmax(hz, s[i * 3 + 2]); }
            for (int z = (int)fmax(0, floor(lz)); z <= (int)fmin(depth - 1, floor(hz)); z++) {
                int m = clip(s, n, c, 2, z + 0.002, 1); if (m < 1) continue;
                m = clip(c, m, b, 2, z + 0.998, 0); if (m < 1) continue;
                double lo = 1e30, hi = -1e30;
                for (int i = 0; i < m; i++) { lo = fmin(lo, b[i * 3 + 1]); hi = fmax(hi, b[i * 3 + 1]); }
                push(z * width + x, (float)lo, (float)hi);
            }
        }
    }
    qsort(recs, count, sizeof(Rec), order);
    long out = 0;
    for (long i = 0; i < count; i++) {
        if (out && recs[out - 1].col == recs[i].col && recs[i].lo <= recs[out - 1].hi + join) {
            if (recs[i].hi > recs[out - 1].hi) recs[out - 1].hi = recs[i].hi;
        } else recs[out++] = recs[i];
    }
    return count = out;
}
void take(int *col, float *lo, float *hi) {
    for (long i = 0; i < count; i++) { col[i] = recs[i].col; lo[i] = recs[i].lo; hi[i] = recs[i].hi; }
}
