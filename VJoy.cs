// i6 Link - SPDX-License-Identifier: GPL-3.0-or-later - authors: AUTHORS.txt
// vJoy driver interface (vJoyInterface.dll from the vJoy install).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class VJoy
{
    const string Dll = @"C:\Program Files\vJoy\x64\vJoyInterface.dll";
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool vJoyEnabled();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int GetVJDStatus(uint id);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool AcquireVJD(uint id);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void RelinquishVJD(uint id);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool GetVJDAxisExist(uint id, uint axis);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool GetVJDAxisMax(uint id, uint axis, ref int max);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool GetVJDAxisMin(uint id, uint axis, ref int min);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool SetAxis(int value, uint id, uint axis);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool SetBtn(bool value, uint id, byte nBtn);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int GetVJDButtonNumber(uint id);
    public const int STAT_OWN = 0, STAT_FREE = 1, STAT_BUSY = 2, STAT_MISS = 3;
}

