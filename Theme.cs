// i6 Link - SPDX-License-Identifier: GPL-3.0-or-later - authors: AUTHORS.txt
// Colors and helpers for the WinForms calibration window (GDI+).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

static class Theme
{
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
    // dark mode title bar, plus an explicit caption color (Windows 11) matching the window background
    public static void DarkTitleBar(IntPtr h)
    {
        int on = 1, cap = 0x00221109 /* Bg, 0x00BBGGRR */, text = 0x00F7EAE4 /* Fg */;
        try { DwmSetWindowAttribute(h, 20, ref on, 4); DwmSetWindowAttribute(h, 35, ref cap, 4); DwmSetWindowAttribute(h, 36, ref text, 4); } catch { }
    }

    public static readonly Color Bg = Color.FromArgb(13, 17, 34), Bg2 = Color.FromArgb(18, 23, 46);
    public static readonly Color Panel = Color.FromArgb(24, 30, 56), PanelHi = Color.FromArgb(30, 38, 70), Edge = Color.FromArgb(44, 54, 92);
    public static readonly Color Grid = Color.FromArgb(36, 46, 80), Fg = Color.FromArgb(228, 234, 247), Dim = Color.FromArgb(128, 140, 175), Faint = Color.FromArgb(80, 92, 128);
    public static readonly Color Cyan = Color.FromArgb(0, 225, 255), Orange = Color.FromArgb(255, 140, 30);
    public static readonly Color Good = Color.FromArgb(60, 220, 130), Bad = Color.FromArgb(255, 85, 95), Warn = Color.FromArgb(255, 190, 60);
    public const string FontName = "Segoe UI";
    public static Font F(float px, bool semibold = false) { return new Font(semibold ? FontName + " Semibold" : FontName, px, GraphicsUnit.Pixel); }

    public static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
        return p;
    }
    public static void FillRound(Graphics g, Brush b, RectangleF r, float rad) { using (var p = Round(r, rad)) g.FillPath(b, p); }
    public static void DrawRound(Graphics g, Pen pen, RectangleF r, float rad) { using (var p = Round(r, rad)) g.DrawPath(pen, p); }
    public static Color Mix(Color a, Color b, double t) { t = Math.Max(0, Math.Min(1, t)); return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }

    // dark button used in both windows
    public static void StyleButton(Button b, bool accent)
    {
        b.FlatStyle = FlatStyle.Flat; b.UseVisualStyleBackColor = false; b.Cursor = Cursors.Hand;
        b.FlatAppearance.BorderColor = accent ? Color.FromArgb(0, 150, 180) : Edge;
        b.FlatAppearance.MouseOverBackColor = accent ? Color.FromArgb(0, 105, 132) : Color.FromArgb(38, 48, 86);
        b.FlatAppearance.MouseDownBackColor = accent ? Color.FromArgb(0, 80, 100) : Color.FromArgb(30, 38, 70);
        b.BackColor = accent ? Color.FromArgb(0, 86, 110) : Panel; b.ForeColor = Fg;
    }
}
