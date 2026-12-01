// i6 Link - SPDX-License-Identifier: GPL-3.0-or-later - authors: AUTHORS.txt
// PPM decoding and signal filters.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// One Euro filter (Casiez et al.): adaptive low-pass, cutoff rises with speed.
class OneEuro
{
    double minCutoff, beta; readonly double dCutoff;
    public void Set(double minCutoff, double beta) { this.minCutoff = minCutoff; this.beta = beta; }   // live tuning from Settings
    double x = double.NaN, dx;
    public double Speed { get { return dx; } } // smoothed speed, units per second
    public OneEuro(double minCutoff, double beta, double dCutoff) { this.minCutoff = minCutoff; this.beta = beta; this.dCutoff = dCutoff; }
    static double Alpha(double cutoff, double dt) { double tau = 1.0 / (2 * Math.PI * cutoff); return 1.0 / (1.0 + tau / dt); }
    public double Filter(double v, double dt)
    {
        if (double.IsNaN(x)) { x = v; dx = 0; return v; }
        double d = (v - x) / dt;
        dx += Alpha(dCutoff, dt) * (d - dx);
        double cutoff = minCutoff + beta * Math.Abs(dx);
        x += Alpha(cutoff, dt) * (v - x);
        return x;
    }
}

// last ~2 s of values, for measuring how much an axis trembles
class JitterWindow
{
    readonly double[] buf = new double[100]; int n, pos;
    public void Add(double v) { buf[pos] = v; pos = (pos + 1) % buf.Length; if (n < buf.Length) n++; }
    public double PeakToPeak() { if (n == 0) return 0; double lo = 9, hi = -9; for (int i = 0; i < n; i++) { if (buf[i] < lo) lo = buf[i]; if (buf[i] > hi) hi = buf[i]; } return hi - lo; }
}

// PPM decoder: adaptive threshold with hysteresis, sub-sample edge timing,
// channel = time between consecutive rising edges, sync gap > 2.4 ms.
// A frame is returned as soon as its last channel is complete (no waiting for the sync gap).
class Decoder
{
    readonly int rate;
    double hi = 1, lo = -1;
    bool state;
    long n;
    double lastEdge = -1;
    short prev;
    List<double> cur = new List<double>();
    bool synced, emitted;
    readonly double[] ring = new double[8]; // last samples, for exact edge timing
    int expected = 0, expectedVotes = 0, lastCount = 0;
    public int Level { get { return (int)(hi - lo); } }

    public Decoder(int rate) { this.rate = rate; }

    public List<double[]> Feed(short[] s, int count)
    {
        var frames = new List<double[]>();
        double rel = 1.0 / (rate * 0.5);
        for (int i = 0; i < count; i++, n++)
        {
            double x = s[i];
            if (x > hi) hi = x; else hi -= (hi - lo) * rel;
            if (x < lo) lo = x; else lo += (hi - lo) * rel;
            double mid = (hi + lo) / 2, hyst = (hi - lo) * 0.15;
            ring[(int)(n & 7)] = x;
            if ((hi - lo) < 2000) { prev = s[i]; continue; }
            if (!state && x > mid + hyst)
            {
                state = true;
                // the edge may span several samples: walk back to the samples that straddle the mid level
                double t = n;
                for (int b = 0; b < 6 && n - b - 1 >= 0; b++)
                {
                    double a1 = ring[(int)((n - b - 1) & 7)], a2 = ring[(int)((n - b) & 7)];
                    if (a1 <= mid && a2 > mid) { t = n - b - 1 + (mid - a1) / (a2 - a1); break; }
                }
                if (lastEdge >= 0)
                {
                    double us = (t - lastEdge) * 1e6 / rate;
                    // 2.4 ms: above any channel (even 150% end points ~2.25 ms), below the shortest sync gap of 8-12 channel radios
                    if (us > 2400)
                    {
                        // sync gap: learn how many channels a frame has
                        if (synced && cur.Count > 0)
                        {
                            if (cur.Count == lastCount) { if (expectedVotes < 10) expectedVotes++; } else expectedVotes = 0;
                            lastCount = cur.Count;
                            if (expectedVotes >= 3) expected = cur.Count;
                            if (!emitted) frames.Add(cur.ToArray()); // channel count unknown/changed: emit at sync
                        }
                        cur.Clear(); synced = true; emitted = false;
                    }
                    else if (synced)
                    {
                        cur.Add(us);
                        if (expected > 0 && cur.Count == expected && !emitted) { frames.Add(cur.ToArray()); emitted = true; }
                    }
                    if (cur.Count > 16) { cur.Clear(); synced = false; }
                }
                lastEdge = t;
            }
            else if (state && x < mid - hyst) state = false;
            prev = s[i];
        }
        return frames;
    }
}
