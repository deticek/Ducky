using System;
using System.Linq;

namespace ducky;

public class Config
{
    public string BackgroundColor { get; set; } = "#18181F";
    public string TextColor { get; set; } = "#F4F4F7";

    public string FontFamily { get; set; } = "Cascadia Mono";
    public double FontSize { get; set; } = 14;
    public string IncreaseFontSize { get; set; } = "ctrl++";
    public string DecreseFontSize { get; set; } = "ctrl+-";

    public bool ShowNavbar { get; set; } = true;

    public string Shell { get; set; } = GetDefaultShell();
    public string ShellPath { get; set; } = "";
    public string ShellArgs { get; set; } = "";
    public int WorkspaceMax { get; set; } = 20;
    public string Copy  { get; set; } = "ctrl+shift+c";
    public string Paste  { get; set; } = "ctrl+v";
    public string TerminalVerticalSplit  { get; set; } = "ctrl+t";
    public string TerminalHorizontalSplit  { get; set; } = "atl+h";
    public string TerminalNextSplit  { get; set; } = "ctrl+tab";
    public string TerminalCloseSplit { get; set; }= "ctrl+w";
    public string ShellPicker { get; set; } = "alt+s";


    public string TerminalPreviousSplit  { get; set; } = "ctrl+sift+tab";
    public string TerminalNextWorkspace  { get; set; } = "alt++";
    public string TerminalPreviousWorkspace  { get; set; } = "alt+-";
    public string TemporaryTerminal { get; set; } = "ctrl+shift+n";
    public bool AlwaysOpenInTemporaryTerminal { get; set; }

    public string Workspace1 { get; set; } = "alt+1";
    public string Workspace2 { get; set; } = "alt+2";
    public string Workspace3 { get; set; } = "alt+3";
    public string Workspace4 { get; set; } = "alt+4";
    public string Workspace5 { get; set; } = "alt+5";
    public string Workspace6 { get; set; } = "alt+6";
    public string Workspace7 { get; set; } = "alt+7";
    public string Workspace8 { get; set; } = "alt+8";
    public string Workspace9 { get; set; } = "alt+9";
    public string Workspace10 { get; set; } = "alt+0";

    public string DuckyManager { get; set; } = "f2";
    public string FileMenu { get; set; } = "f1";

    public string TimerWindow { get; set; } = "f3";
    public string TimerClose { get; set; } = "ctrl+w";
    public string TimerStart { get; set; } = "ctrl+alt+space";
    public string CountdownStart { get; set; } = "ctrl+alt+c";
    public string TimerPause { get; set; } = "ctrl+alt+p";
    public string TimerReset { get; set; } = "ctrl+alt+r";

    public TimeSpan DefaultCountdownTime { get; set; } = TimeSpan.FromMinutes(10);
    public bool TimerStartCommandEnabled { get; set; } = true;
    public bool TimerCountdownCommandEnabled { get; set; } = true;
    public bool TimerPauseCommandEnabled { get; set; } = true;
    public bool TimerResetCommandEnabled { get; set; } = true;
    public bool TimerCloseCommandEnabled { get; set; } = true;
    public bool DiscordBotIntegration { get; set; } = true;

    // keybinds
    public string LogTest { get; set; } = "Alt+Control+Sift+Y";

    public Config()
    {
    }

    public Config(string bg, string tc)
    {
        BackgroundColor = bg;
        TextColor = tc;
    }

    public Config Clone() => (Config)MemberwiseClone();

    internal static string GetDefaultShell()
    {
        if (OperatingSystem.IsWindows())
            return "cmd.exe";

        string? userShell = Environment.GetEnvironmentVariable("SHELL");
        if (!string.IsNullOrWhiteSpace(userShell) &&
            System.IO.Path.IsPathRooted(userShell) &&
            System.IO.File.Exists(userShell))
            return userShell;

        string[] candidates = OperatingSystem.IsMacOS()
            ? ["/bin/zsh", "/bin/bash", "/bin/sh"]
            : ["/bin/bash", "/bin/sh"];
        return candidates.FirstOrDefault(System.IO.File.Exists) ?? "sh";
    }
}