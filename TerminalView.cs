using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

using Exclr8.Terminal;
using Exclr8.Terminal.Pty;
using Exclr8.Terminal.Render;
using Porta.Pty;

namespace ducky;

public class TerminalView : TerminalControl
{
    private readonly SemaphoreSlim shellLock = new(1, 1);
    private PtyTerminalAdapter? adapter;
    private Config conf = ConfigReder.GetConfig();
    private ThemeData? activeTheme;
    private bool started;
    private bool shuttingDown;
    private double fontSizeOverride;
    private int? keyboardSelectionAnchorRow;
    private int? keyboardSelectionAnchorCol;
    private int cursorRow;
    private int cursorCol;
    private int keyboardSelectionEndRow;
    private int keyboardSelectionEndCol;
    private bool keyboardSelectionActive;

    public TerminalView(
        string? workingDirectory = null,
        ShellProfile? shellProfile = null)
    {
        Focusable = true;
        IsTabStop = true;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
        ShowHyperlinkUnderline = false;
        ScrollbackLimit = 10000;

        WorkingDirectory =
            NormalizeWorkingDirectory(workingDirectory) ??
            Environment.CurrentDirectory;
        SetShellProfile(shellProfile);
        FontSize = FontSizeEffective;
        ColorScheme = CreateTerminalTheme();
        FontFamily = activeTheme?.FontFamily ?? conf.FontFamily;
        CursorBlinkIntervalMs = 0;

        base.WorkingDirectoryChanged += (_, directory) =>
        {
            string? normalized = NormalizeWorkingDirectory(directory);
            if (normalized is not null)
                WorkingDirectory = normalized;
            WorkingDirectoryChanged?.Invoke(directory);
        };

        CursorMoved += (_, position) =>
        {
            cursorRow = position.Item1;
            cursorCol = position.Item2;
        };

        Resized += (_, size) => _ = StartShellOnceAsync(size.Cols, size.Rows);
        GotFocus += (_, _) =>
        {
            ResetInputState();
            EnsureShellRunning();
        };
        LostFocus += (_, _) => ResetInputState();
    }

    public string? ShellProfileId { get; private set; }
    public new string WorkingDirectory { get; private set; } = "";
    public new event Action<string>? WorkingDirectoryChanged;

    private double FontSizeEffective =>
        fontSizeOverride > 0
            ? fontSizeOverride
            : activeTheme?.FontSize ?? conf.FontSize;

    public void ChangeFontSize(bool increase)
    {
        fontSizeOverride = Math.Clamp(FontSizeEffective + (increase ? 1 : -1), 6, 72);
        FontSize = fontSizeOverride;
    }

    public void ResetInputState()
    {
        Dispatcher.UIThread.Post(InvalidateVisual);
    }

    public void EnsureShellRunning()
    {
        if (!started)
            EnsureStartedFromBounds();
    }

    public async Task ExecuteCustomScriptAsync(
        string script,
        ShellProfile? shellProfile = null)
    {
        if (string.IsNullOrWhiteSpace(script))
            throw new InvalidDataException("Command script is empty.");

        await shellLock.WaitAsync();
        try
        {
            if (shellProfile is not null &&
                !string.Equals(
                    ShellProfileId,
                    shellProfile.Id,
                    StringComparison.OrdinalIgnoreCase))
            {
                await SwitchShellAsync(shellProfile);
            }

            if (adapter?.IsAlive != true)
                throw new InvalidOperationException(
                    "The active terminal shell is not running.");

            string input = script
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .TrimEnd('\n')
                .Replace("\n", "\r", StringComparison.Ordinal);
            adapter.Send(Encoding.UTF8.GetBytes(input + "\r"));
        }
        finally
        {
            shellLock.Release();
        }
    }

    public void SwitchShell(ShellProfile profile)
    {
        _ = SwitchShellAsync(profile);
    }

    private async Task SwitchShellAsync(ShellProfile profile)
    {
        await shellLock.WaitAsync();
        try
        {
            SetShellProfile(profile);
            if (adapter is not null)
            {
                await adapter.DisposeAsync();
                adapter = null;
            }

            started = false;
            ResetInputState();
            await Dispatcher.UIThread.InvokeAsync(() => Focus());
        }
        finally
        {
            shellLock.Release();
        }

        Rect size = Bounds;
        await StartShellOnceAsync(
            Math.Max(1, (int)(size.Width / 8)),
            Math.Max(1, (int)(size.Height / 16)));
    }

    private void SetShellProfile(ShellProfile? profile)
    {
        if (profile is null)
        {
            ShellProfileId = null;
            conf = ConfigReder.GetConfig();
            return;
        }

        ShellProfileId = profile.Id;
        conf.Shell = profile.Executable;
        conf.ShellPath = profile.ExecutablePath;
        conf.ShellArgs = profile.Arguments;
    }

    public string GetAllText()
    {
        try
        {
            if (Buffer is null)
                return "";
            StringBuilder output = new();
            for (int row = 0; row < Buffer.Rows; row++)
            {
                var cells = Buffer.GetVisibleRow(row);
                foreach (var cell in cells)
                    if (cell.Rune > 0)
                        output.Append(char.ConvertFromUtf32((int)cell.Rune));
                    else
                        output.Append(' ');
                output.AppendLine();
            }
            return output.ToString().TrimEnd();
        }
        catch (Exception ex)
        {
            DuckyLog.Log("Could not export terminal text: " + ex.Message);
            return "";
        }
    }

    public bool FindText(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return false;

        try
        {
            Find(query, new Exclr8.Terminal.Buffer.SearchOptions());
            return true;
        }
        catch (Exception ex)
        {
            DuckyLog.Log("Could not find terminal text: " + ex.Message);
            return false;
        }
    }

    public void ChangeDirectory(string path)
    {
        string? fullPath = NormalizeWorkingDirectory(path);
        if (fullPath is null || !Directory.Exists(fullPath))
            throw new DirectoryNotFoundException(
                $"The folder does not exist: {path}");

        if (adapter?.IsAlive == true)
        {
            string command = conf.Shell is "cmd.exe" or "cmd"
                ? $"cd /d \"{fullPath.Replace("\"", "\"\"")}\"\r"
                : $"cd -- \"{fullPath.Replace("\"", "\\\"")}\"\r";
            adapter.Send(Encoding.UTF8.GetBytes(command));
        }

        WorkingDirectory = fullPath;
        WorkingDirectoryChangedCore(fullPath);
    }

    public void Shutdown()
    {
        shuttingDown = true;
        if (adapter is not null)
            _ = adapter.DisposeAsync();
    }

    public void ApplyConfig(Config updatedConfig)
    {
        string activeShell = conf.Shell;
        string activeShellPath = conf.ShellPath;
        string activeShellArgs = conf.ShellArgs;

        conf = updatedConfig.Clone();
        conf.Shell = activeShell;
        conf.ShellPath = activeShellPath;
        conf.ShellArgs = activeShellArgs;
        FontSize = FontSizeEffective;
        FontFamily = conf.FontFamily;
        ColorScheme = CreateTerminalTheme();
    }

    internal void ApplyTheme(ThemeData? theme)
    {
        activeTheme = theme;
        fontSizeOverride = 0;
        FontSize = FontSizeEffective;
        FontFamily = theme?.FontFamily ?? conf.FontFamily;
        ColorScheme = CreateTerminalTheme();
    }

    public void Preload()
    {
        // Shell is started lazily when this terminal becomes attached and focused.
    }

    protected override void OnAttachedToVisualTree(
        VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Dispatcher.UIThread.Post(() =>
        {
            if (IsEffectivelyVisible)
                EnsureStartedFromBounds();
        }, DispatcherPriority.Loaded);
    }

    private void EnsureStartedFromBounds()
    {
        Rect size = Bounds;
        if (size.Width <= 0 || size.Height <= 0)
        {
            Dispatcher.UIThread.Post(
                () => EnsureStartedFromBounds(),
                DispatcherPriority.Loaded);
            return;
        }

        _ = StartShellOnceAsync(
            Math.Max(1, (int)(size.Width / 8)),
            Math.Max(1, (int)(size.Height / 16)));
    }

    private async Task StartShellOnceAsync(int cols, int rows)
    {
        if (started || shuttingDown)
            return;

        await shellLock.WaitAsync();
        try
        {
            if (started || shuttingDown)
                return;

            adapter?.DisposeAsync().GetAwaiter().GetResult();
            adapter = new PtyTerminalAdapter(this);
            adapter.ProcessExited += (_, _) =>
            {
                if (!shuttingDown)
                    DuckyLog.Log("Terminal shell process exited.");
            };
            started = true;

            string shell = string.IsNullOrWhiteSpace(conf.Shell)
                ? Config.GetDefaultShell()
                : conf.Shell;
            string shellPath = conf.ShellPath?.Trim() ?? "";
            if (!string.IsNullOrWhiteSpace(shellPath) &&
                File.Exists(shellPath))
            {
                shell = shellPath;
            }
            if (shell.EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase))
            {
                shell = Environment.GetEnvironmentVariable("COMSPEC") ??
                        "cmd.exe";
            }

            var environment = new Dictionary<string, string>
            {
                ["TERM"] = "xterm-256color",
                ["COLORTERM"] = "truecolor",
                ["TERM_PROGRAM"] = "Ducky",
                ["TERM_PROGRAM_VERSION"] = "1"
            };
            if (shell.EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase))
            {
                environment["PROMPT"] =
                    @"$E]7;file:///$P$E\" + "$P$G";
            }

            await adapter.StartAsync(new PtyOptions
            {
                Name = "xterm-256color",
                App = shell,
                CommandLine = ParseCommandLine(conf.ShellArgs),
                Cwd = WorkingDirectory,
                Cols = cols,
                Rows = rows,
                Environment = environment
            });
            DuckyLog.Log(
                $"Terminal shell started: App={shell}, Cwd={WorkingDirectory}, Cols={cols}, Rows={rows}");
        }
        catch (Exception ex)
        {
            started = false;
            DuckyLog.Log("Could not start terminal shell: " + ex);
            Write(Encoding.UTF8.GetBytes(
                $"\r\nCould not start shell: {ex.Message}\r\n"));
        }
        finally
        {
            shellLock.Release();
        }
    }

    public void CopyFun()
    {
        keyboardSelectionActive = false;
        if (HasSelection)
            _ = CopySelectionAsync();
        else
            SendInterrupt();
    }

    public void SendInterrupt()
    {
        if (adapter?.IsAlive == true)
            adapter.Send(new byte[] { 0x03 });
    }
    public void CopySelectionFun() => _ = CopySelectionAsync();
    public void PasteFun() => _ = PasteFromClipboardAsync();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);

        if (shift && ctrl && e.Key == Key.C)
        {
            _ = CopySelectionAsync();
            e.Handled = true;
            return;
        }

        if (ctrl &&
            !shift &&
            !e.KeyModifiers.HasFlag(KeyModifiers.Alt) &&
            !e.KeyModifiers.HasFlag(KeyModifiers.Meta) &&
            e.Key == Key.C)
        {
            CopyFun();
            e.Handled = true;
            return;
        }

        if (!shift)
        {
            keyboardSelectionActive = false;
            ClearSelection();
        }

        if (ctrl &&
            !shift &&
            !e.KeyModifiers.HasFlag(KeyModifiers.Alt) &&
            !e.KeyModifiers.HasFlag(KeyModifiers.Meta))
        {
            if (e.Key == Key.Back)
            {
                adapter?.Send(new byte[] { 0x08 });
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Delete)
            {
                adapter?.Send(new byte[] { 0x1B, (byte)'d' });
                e.Handled = true;
                return;
            }
        }

        if (shift && e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            ExtendKeyboardSelection(e.Key);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    private void ExtendKeyboardSelection(Key key)
    {
        if (!keyboardSelectionActive)
        {
            keyboardSelectionAnchorRow = cursorRow;
            keyboardSelectionAnchorCol = cursorCol;
            keyboardSelectionEndRow = cursorRow;
            keyboardSelectionEndCol = cursorCol;
            keyboardSelectionActive = true;
        }

        int nextRow = keyboardSelectionEndRow;
        int nextCol = keyboardSelectionEndCol;

        switch (key)
        {
            case Key.Left:
                if (nextCol > 0)
                    nextCol--;
                else if (nextRow > 0)
                {
                    nextRow--;
                    nextCol = GetVisibleRowLength(nextRow) - 1;
                }
                break;
            case Key.Right:
                if (nextCol < GetVisibleRowLength(nextRow) - 1)
                    nextCol++;
                else if (nextRow <
                    Buffer.ScrollbackCount + Buffer.Rows - 1)
                {
                    nextRow++;
                    nextCol = 0;
                }
                break;
            case Key.Up:
                nextRow = Math.Max(0, nextRow - 1);
                break;
            case Key.Down:
                nextRow = Math.Min(
                    Buffer.ScrollbackCount + Buffer.Rows - 1,
                    nextRow + 1);
                break;
        }

        keyboardSelectionEndRow = nextRow;
        keyboardSelectionEndCol = nextCol;
        Buffer.StartSelection(
            keyboardSelectionAnchorRow!.Value,
            keyboardSelectionAnchorCol!.Value);
        Buffer.ExtendSelection(nextRow, nextCol);
    }

    private int GetVisibleRowLength(int absoluteRow)
    {
        int visibleRow = absoluteRow - Buffer.ScrollbackCount;
        if (visibleRow < 0 || visibleRow >= Buffer.Rows)
            return 1;
        return Math.Max(1, Buffer.GetVisibleRow(visibleRow).Length);
    }

    private TerminalTheme CreateTerminalTheme()
    {
        string foreground = activeTheme?.TextColor ?? conf.TextColor;
        string background = activeTheme?.BackgroundColor ?? conf.BackgroundColor;
        string cursor = activeTheme?.CursorColor ?? foreground;
        Color?[] ansiColors =
        [
            ParseAnsiColor("Black", activeTheme, "#45475A"),
            ParseAnsiColor("Red", activeTheme, "#F38BA8"),
            ParseAnsiColor("Green", activeTheme, "#A6E3A1"),
            ParseAnsiColor("Yellow", activeTheme, "#F9E2AF"),
            ParseAnsiColor("Blue", activeTheme, "#89B4FA"),
            ParseAnsiColor("Magenta", activeTheme, "#F5C2E7"),
            ParseAnsiColor("Cyan", activeTheme, "#94E2D5"),
            ParseAnsiColor("White", activeTheme, "#BAC2DE"),
            ParseAnsiColor("BrightBlack", activeTheme, "#585B70"),
            ParseAnsiColor("BrightRed", activeTheme, "#F38BA8"),
            ParseAnsiColor("BrightGreen", activeTheme, "#A6E3A1"),
            ParseAnsiColor("BrightYellow", activeTheme, "#F9E2AF"),
            ParseAnsiColor("BrightBlue", activeTheme, "#89B4FA"),
            ParseAnsiColor("BrightMagenta", activeTheme, "#F5C2E7"),
            ParseAnsiColor("BrightCyan", activeTheme, "#94E2D5"),
            ParseAnsiColor("BrightWhite", activeTheme, "#A6ADC8")
        ];

        return new TerminalTheme
        {
            Foreground = ParseColor(foreground, Colors.White),
            Background = ParseColor(background, Colors.Black),
            Cursor = ParseColor(cursor, Colors.White),
            AnsiColors = ansiColors
        };
    }

    private static Color? ParseAnsiColor(
        string name,
        ThemeData? theme,
        string fallback)
    {
        string value = theme?.Colors.TryGetValue(name, out string? color) == true
            ? color
            : fallback;
        return ParseColor(value, Color.Parse(fallback));
    }

    private static Color ParseColor(string? value, Color fallback) =>
        !string.IsNullOrWhiteSpace(value) && Color.TryParse(value, out Color color)
            ? color
            : fallback;

    private static string? NormalizeWorkingDirectory(string? path)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out Uri? uri) &&
            uri.IsFile)
        {
            path = uri.LocalPath;
        }

        if (string.IsNullOrWhiteSpace(path))
            return null;
        path = path.Replace('/', '\\');
        if (path.Length >= 3 && path[0] == '\\' && path[2] == ':')
            path = path[1..];

        try
        {
            path = Path.GetFullPath(path);
            return Directory.Exists(path) ? path : null;
        }
        catch
        {
            return null;
        }
    }

    private void WorkingDirectoryChangedCore(string directory)
    {
        WorkingDirectory = directory;
        WorkingDirectoryChanged?.Invoke(directory);
    }

    public void ShowCustomCommandMessage(string message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            Write(Encoding.UTF8.GetBytes($"\r\n{message}\r\n"));
        });
    }

    private static string[] ParseCommandLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Array.Empty<string>();

        return value
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }
}
