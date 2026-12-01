// Version, authorship and description shown in Windows (file properties, Task Manager, Apps list).
// Shared by the program and the installer.
// i6 Link - SPDX-License-Identifier: GPL-3.0-or-later - authors: AUTHORS.txt
using System.Reflection;

[assembly: AssemblyTitle("i6 Link")]
[assembly: AssemblyProduct("i6 Link")]
[assembly: AssemblyCompany(Credits.Author)]
[assembly: AssemblyCopyright(Credits.Copyright + ". License " + Credits.License + ". Code written with Claude (Anthropic).")]
[assembly: AssemblyDescription("FlySky FS-i6 trainer port (PPM) to vJoy game controller")]
[assembly: AssemblyVersion("1.7.0.0")]
[assembly: AssemblyFileVersion("1.7.0.0")]

static class Credits
{
    public const string Author = "Xar0uk1";   // the one place for the author's name
    public const string Year = "2026";
    public const string Copyright = "© " + Year + " " + Author;
    public const string License = "GPL-3.0";
    // who did what: the idea, testing and decisions are the author's; the code was written with Claude
    public static string Text
    {
        get
        {
            return Copyright + ". " + L.T("Идея и тестирование — " + Author + ", код — Claude (ИИ от Anthropic).",
                                          "Idea and testing: " + Author + "; code: Claude (AI by Anthropic).") + "\n" +
                   L.T("Лицензия " + License + ": можно свободно пользоваться и менять, сохраняя авторство и открытый код.",
                       "License " + License + ": free to use and modify, keeping the credits and the code open.");
        }
    }
}
