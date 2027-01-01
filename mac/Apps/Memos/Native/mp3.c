// A small MP3 encoder (macOS has none): MPEG-1 Layer III at 44.1 kHz, one or two channels, a constant bit rate, long
// blocks. Made for speech at a comfortable rate (128 kbit/s and up for one channel), not for squeezing music.
#include "mp3.h"
#include "mp3-tables.h"
#include <math.h>
#include <stdlib.h>
#include <string.h>

struct Mp3 { FILE *f; int ch, rate, pad, failed; float in[2][1152]; int have; double x[2][512]; int off[2]; double band[2][3][18][32]; double c32[32][64], c36[18][36], cs[8], ca[8], step[256]; unsigned char out[2048]; int bits; };

static const int kRates[15] = { 0,32,40,48,56,64,80,96,112,128,160,192,224,256,320 };

Mp3 *mp3_open(FILE *f, int channels, int kbit)
{
    Mp3 *m = calloc(1, sizeof *m); m->f = f; m->ch = channels; for (int i = 1; i < 15; i++) if (kRates[i] <= kbit) m->rate = i;
    for (int i = 0; i < 32; i++) for (int k = 0; k < 64; k++) m->c32[i][k] = cos((2 * i + 1) * (k - 16) * M_PI / 64);
    for (int k = 0; k < 18; k++) for (int n = 0; n < 36; n++) m->c36[k][n] = sin(M_PI / 36 * (n + .5)) * cos(M_PI / 72 * (2 * n + 19) * (2 * k + 1)) / 9;
    static const double c[8] = { -.6, -.535, -.33, -.185, -.095, -.041, -.0142, -.0037 }; for (int i = 0; i < 8; i++) { double q = sqrt(1 + c[i] * c[i]); m->cs[i] = 1 / q; m->ca[i] = c[i] / q; }
    for (int g = 0; g < 256; g++) m->step[g] = pow(2, -3.0 / 16 * (g - 210)); return m;
}

static void put(Mp3 *m, unsigned v, int n) { while (n-- > 0) { if (v >> n & 1) m->out[m->bits >> 3] |= 0x80 >> (m->bits & 7); m->bits++; } }

/// 32 new samples of a channel become one of each of the 32 bands.
static void filter(Mp3 *m, int c, const float *s, double *to)
{
    double y[64]; double *x = m->x[c]; int o = m->off[c] = (m->off[c] - 32) & 511; for (int i = 0; i < 32; i++) x[o + 31 - i] = s[i];
    for (int i = 0; i < 64; i++) { double t = 0; for (int j = 0; j < 8; j++) { int k = i + 64 * j; t += kWindow[k] * x[(o + k) & 511]; } y[i] = t / (65536.0 * 32); }
    for (int i = 0; i < 32; i++) { double t = 0; for (int k = 0; k < 64; k++) t += m->c32[i][k] * y[k]; to[i] = t; }
}

typedef struct { int big, ones, gain, table[3], region[2], fours, bits; int ix[576]; } Part;

static int pairs(const int *ix, int from, int to, int t)
{
    int n = 0, side = kTable[t].side, extra = kTable[t].extra; const unsigned char *l = kLength + kTable[t].at;
    for (int i = from; i < to; i += 2) { int a = abs(ix[i]), b = abs(ix[i + 1]); n += (a > 0) + (b > 0); if (extra) { if (a > 14) { n += extra; a = 15; } if (b > 14) { n += extra; b = 15; } } n += l[a * side + b]; } return n;
}
/// The cheapest table for a stretch.
static int choose(const int *ix, int from, int to, int *t)
{
    int most = 0; *t = 0; for (int i = from; i < to; i++) if (abs(ix[i]) > most) most = abs(ix[i]); if (most == 0) return 0;
    static const signed char tries[16][4] = { {0}, {1,-1}, {2,3,-1}, {5,6,-1}, {7,8,9,-1}, {7,8,9,-1}, {10,11,12,-1}, {10,11,12,-1}, {13,15,-1}, {13,15,-1}, {13,15,-1}, {13,15,-1}, {13,15,-1}, {13,15,-1}, {13,15,-1}, {13,15,-1} }; int best = 1 << 30;
    if (most < 16) for (int i = 0; tries[most][i] > 0; i++) { int n = pairs(ix, from, to, tries[most][i]); if (n < best) { best = n; *t = tries[most][i]; } }
    if (most > 14) for (int g = 16; g < 32; g += 8) for (int k = g; k < g + 8; k++) if (most - 15 < 1 << kTable[k].extra) { int n = pairs(ix, from, to, k); if (n < best) { best = n; *t = k; } break; }
    return best;
}
static int fours(const int *ix, int from, int to, int t) { int n = 0; const unsigned char *l = kLength + kTable[t].at; for (int i = from; i < to; i += 4) { int p = 0; for (int k = 0; k < 4; k++) { p = p * 2 + (ix[i + k] != 0); n += ix[i + k] != 0; } n += l[p]; } return n; }

/// Quantizes with a gain and counts the bits. A very large number: values too large to be written.
static int count(const Mp3 *m, const double *p34, Part *p, int gain)
{
    double s = m->step[gain]; int end = 0; for (int i = 0; i < 576; i++) { double v = p34[i] * s + 0.4054; if (v > 8205) return 1 << 29; p->ix[i] = (int)v; if (p->ix[i]) end = i + 1; }
    p->gain = gain; end = (end + 1) & ~1; int big = end, four; while (big > 1 && p->ix[big - 1] < 2 && p->ix[big - 2] < 2) big -= 2; four = (end - big + 3) / 4; while (big + four * 4 > 576) { four--; big += 2; } // (whole fours after the pairs)
    if (big + four * 4 < end) big = end - four * 4; p->big = big / 2; p->ones = four;
    int a = fours(p->ix, big, big + four * 4, 32), b = fours(p->ix, big, big + four * 4, 33); p->fours = b < a; int n = b < a ? b : a;
    const short *band = kBand[0]; int bands = 0; while (bands < 22 && band[bands] < big) bands++; int r0 = bands / 3, r1 = bands / 3; if (r0 < 1) r0 = 1; if (r0 > 16) r0 = 16; if (r1 < 1) r1 = 1; if (r1 > 8) r1 = 8; if (r0 + r1 > 22) r1 = 22 - r0;
    p->region[0] = r0 - 1; p->region[1] = r1 - 1; int e0 = band[r0] < big ? band[r0] : big, e1 = band[r0 + r1] < big ? band[r0 + r1] : big; n += choose(p->ix, 0, e0, &p->table[0]) + choose(p->ix, e0, e1, &p->table[1]) + choose(p->ix, e1, big, &p->table[2]); return p->bits = n;
}

static void code(Mp3 *m, const int *ix, const double *x, int from, int to, int t)
{
    if (t == 0) return; int side = kTable[t].side, extra = kTable[t].extra, at = kTable[t].at;
    for (int i = from; i < to; i += 2)
    {
        int a = ix[i], b = ix[i + 1], la = 0, lb = 0; int ea = extra && a > 14, eb = extra && b > 14; if (ea) { la = a - 15; a = 15; } if (eb) { lb = b - 15; b = 15; }
        int k = at + a * side + b; put(m, kCode[k], kLength[k]); if (ea) put(m, la, extra); if (a) put(m, x[i] < 0, 1); if (eb) put(m, lb, extra); if (b) put(m, x[i + 1] < 0, 1);
    }
}

static void frame(Mp3 *m)
{
    static __thread double xr[2][2][576]; static __thread Part part[2][2]; int ch = m->ch;
    for (int c = 0; c < ch; c++)
    {
        for (int g = 0; g < 2; g++) for (int s = 0; s < 18; s++) { double *b = m->band[c][g + 1][s]; filter(m, c, m->in[c] + (g * 18 + s) * 32, b); if (s & 1) for (int k = 1; k < 32; k += 2) b[k] = -b[k]; }
        for (int g = 0; g < 2; g++)
        {
            double *x = xr[g][c]; for (int k = 0; k < 32; k++) for (int j = 0; j < 18; j++) { double t = 0; for (int n = 0; n < 18; n++) t += m->c36[j][n] * m->band[c][g][n][k] + m->c36[j][n + 18] * m->band[c][g + 1][n][k]; x[k * 18 + j] = t; }
            for (int k = 1; k < 32; k++) for (int i = 0; i < 8; i++) { double u = x[k * 18 - 1 - i], d = x[k * 18 + i]; x[k * 18 - 1 - i] = u * m->cs[i] + d * m->ca[i]; x[k * 18 + i] = d * m->cs[i] - u * m->ca[i]; }
        }
        memcpy(m->band[c][0], m->band[c][2], sizeof m->band[c][0]);
    }
    int kbit = kRates[m->rate], whole = 144000 * kbit / 44100, rest = 144000 * kbit % 44100, padding = 0; m->pad += rest; if (m->pad >= 44100) { m->pad -= 44100; padding = 1; } int size = whole + padding, side = ch == 1 ? 17 : 32;
    int room = (size - 4 - side) * 8, left = 2 * ch; memset(m->out, 0, size); m->bits = 0;
    for (int g = 0; g < 2; g++) for (int c = 0; c < ch; c++, left--)
    {
        Part *p = &part[g][c]; double p34[576], most = 0; for (int i = 0; i < 576; i++) { double a = fabs(xr[g][c][i]); if (a > most) most = a; p34[i] = sqrt(a * sqrt(a)); }
        int may = room / left; if (may > 4095) may = 4095; if (most < 1e-7) { memset(p, 0, sizeof *p); p->gain = 210; continue; }
        // The smallest step that fits (a finer one would only cost bits).
        int lo = 100, hi = 255; while (lo < hi) { int mid = (lo + hi) / 2; if (count(m, p34, p, mid) <= may) hi = mid; else lo = mid + 1; } count(m, p34, p, lo); room -= p->bits;
    }
    put(m, 0xFFFB, 16); put(m, m->rate, 4); put(m, 0, 2); put(m, padding, 1); put(m, 0, 1); put(m, ch == 1 ? 3 : 0, 2); put(m, 0, 2); put(m, 0, 1); put(m, 1, 1); put(m, 0, 2);
    put(m, 0, 9); put(m, 0, ch == 1 ? 5 : 3); put(m, 0, 4 * ch);
    for (int g = 0; g < 2; g++) for (int c = 0; c < ch; c++) { Part *p = &part[g][c]; put(m, p->bits, 12); put(m, p->big, 9); put(m, p->gain, 8); put(m, 0, 4); put(m, 0, 1); for (int i = 0; i < 3; i++) put(m, p->table[i], 5); put(m, p->region[0], 4); put(m, p->region[1], 3); put(m, 0, 2); put(m, p->fours, 1); }
    for (int g = 0; g < 2; g++) for (int c = 0; c < ch; c++)
    {
        Part *p = &part[g][c]; const double *x = xr[g][c]; int big = p->big * 2, r0 = kBand[0][p->region[0] + 1], r1 = kBand[0][p->region[0] + p->region[1] + 2]; if (r0 > big) r0 = big; if (r1 > big) r1 = big;
        code(m, p->ix, x, 0, r0, p->table[0]); code(m, p->ix, x, r0, r1, p->table[1]); code(m, p->ix, x, r1, big, p->table[2]);
        for (int i = big; i < big + p->ones * 4; i += 4) { int k = kTable[32 + p->fours].at + p->ix[i] * 8 + p->ix[i + 1] * 4 + p->ix[i + 2] * 2 + p->ix[i + 3]; put(m, kCode[k], kLength[k]); for (int j = 0; j < 4; j++) if (p->ix[i + j]) put(m, x[i + j] < 0, 1); }
    }
    if (fwrite(m->out, 1, size, m->f) != (size_t)size) m->failed = 1;
}

int mp3_write(Mp3 *m, const float *s, int frames) { for (int i = 0; i < frames; i++) { for (int c = 0; c < m->ch; c++) m->in[c][m->have] = s[i * m->ch + c]; if (++m->have == 1152) { frame(m); m->have = 0; } } return !m->failed; }
int mp3_close(Mp3 *m) { float none[2] = { 0, 0 }; for (int i = 0; i < 1152 + 576 || m->have; i++) mp3_write(m, none, 1); int ok = !m->failed && fflush(m->f) == 0; free(m); return ok; }
