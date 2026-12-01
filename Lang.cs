// i6 Link - SPDX-License-Identifier: GPL-3.0-or-later - authors: AUTHORS.txt
using System;
using System.Globalization;
using System.IO;

// Interface language: Russian or English. Chosen once at start: "lang=ru/en" in settings.txt,
// otherwise from the Windows language (Russian for ru/uk/be/kk, English for everything else).
// Every text in the program is written as L.T("русский", "English").
static class L
{
    public static readonly bool En = Detect();
    public static string T(string ru, string en) { return En ? en : ru; }

    static bool Detect()
    {
        try
        {
            string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"i6 Link\settings.txt");
            if (File.Exists(f))
                foreach (var line in File.ReadAllLines(f))
                    if (line.StartsWith("lang="))
                    {
                        string v = line.Substring(5).Trim();
                        if (v == "en") return true;
                        if (v == "ru") return false;
                    }
        }
        catch { }
        string c = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return !(c == "ru" || c == "uk" || c == "be" || c == "kk");
    }
}
