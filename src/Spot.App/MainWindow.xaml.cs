using System.Collections.ObjectModel;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Spot.Core;
using Spot.Core.Providers;
using Spot.Core.Storage;
using Spot.Core.Terminal;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;
using static Spot.App.Native;

namespace Spot.App;

public sealed partial class MainWindow : Window
{
    private const int WidthDip = 640, SearchRowDip = 78, HintDip = 28;

    public ObservableCollection<ResultItem> Items { get; } = new();

    private readonly SearchEngine _engine;
    private readonly AppsProvider _apps;
    private readonly IntPtr _hwnd;
    private CancellationTokenSource? _cts;
    private IntPtr _previousForeground;
    private DateTime _shownAt;
    private string? _confirmId;
    private string _lastQuery = "";

    // terminal (RF-20..22)
    private readonly LocalStore _store;
    private readonly TerminalBuffer _term = new();
    private ConPtyProcess? _pty;
    private bool _termActive;
    private string _termCommand = "";
    private TerminalShell _termShell = TerminalShell.PowerShell;
    private string _cwd = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private long _termRenderedVersion = -1;
    private long _lastOutputTick;
    private bool _inputWaitShown;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _termTimer;
    private IReadOnlyList<Result> _recents = Array.Empty<Result>();

    // acoes por item (RF-08 / RF-11)
    private readonly PinStore _pins;
    private Result? _actionsFor;

    internal MainWindow(SearchEngine engine, AppsProvider apps, LocalStore store)
    {
        _engine = engine;
        _apps = apps;
        _store = store;
        _pins = new PinStore(store);
        _cwd = store.GetSetting("terminal.cwd") is { } saved && Directory.Exists(saved) ? saved : _cwd;
        InitializeComponent();
        _hwnd = WindowNative.GetWindowHandle(this);

        // Janela sem barra de titulo, fixa, sempre no topo, fora do Alt+Tab
        var p = (OverlappedPresenter)AppWindow.Presenter;
        p.SetBorderAndTitleBar(false, false);
        p.IsResizable = false; p.IsMaximizable = false; p.IsMinimizable = false; p.IsAlwaysOnTop = true;
        var ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64() | WS_EX_TOOLWINDOW;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (IntPtr)ex);

        // O estilo da janela ainda traz WS_DLGFRAME (o contorno claro de ~2 px): sem moldura, so o conteudo.
        var style = GetWindowLongPtr(_hwnd, GWL_STYLE).ToInt64() & ~(WS_DLGFRAME | WS_BORDER | WS_THICKFRAME | WS_SYSMENU);
        SetWindowLongPtr(_hwnd, GWL_STYLE, (IntPtr)style);
        SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);

        // Cantos arredondados do sistema (DWMWCP_ROUND = 2)
        var round = 2;
        DwmSetWindowAttribute(_hwnd, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref round, sizeof(int));

        var none = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
        DwmSetWindowAttribute(_hwnd, 34 /* DWMWA_BORDER_COLOR */, ref none, sizeof(int));

        // Acrylic; Mica se a transparencia estiver desligada
        SystemBackdrop = new Windows.UI.ViewManagement.UISettings().AdvancedEffectsEnabled
            ? new DesktopAcrylicBackdrop()
            : new MicaBackdrop();

        // O Windows as vezes devolve o foco Win32 ao frame da janela (e nao ao InputSite do XAML) logo apos
        // os resultados aparecerem; sem isso o teclado para de chegar na caixa de busca. Recupera o foco.
        SearchBox.LostFocus += (_, _) => DispatcherQueue.TryEnqueue(RestoreKeyboardFocus);
        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated && AppWindow.IsVisible)
                RestoreKeyboardFocus();   // garante o foco Win32 no InputSite do XAML e a caixa de busca focada
            if (e.WindowActivationState == WindowActivationState.Deactivated
                && AppWindow.IsVisible && (DateTime.UtcNow - _shownAt).TotalMilliseconds > 300)
                HideWindow(restoreFocus: false);
        };
    }

    internal void RequestTrim() { if (!AppWindow.IsVisible) ScheduleTrim(); }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _trimTimer;

    // Janela escondida ha 3 s: devolve as paginas ociosas ao sistema; reaparecer cancela.
    private void ScheduleTrim()
    {
        _trimTimer ??= DispatcherQueue.CreateTimer();
        _trimTimer.Interval = TimeSpan.FromSeconds(3);
        _trimTimer.IsRepeating = false;
        _trimTimer.Tick -= OnTrimTick; _trimTimer.Tick += OnTrimTick;
        _trimTimer.Start();
    }

    private void OnTrimTick(Microsoft.UI.Dispatching.DispatcherQueueTimer s, object e)
    {
        if (!AppWindow.IsVisible) TrimWorkingSet();
    }

    private void RestoreKeyboardFocus()
    {
        if (!AppWindow.IsVisible || GetForegroundWindow() != _hwnd) return;
        var site = FindInputSite(_hwnd);
        if (site != IntPtr.Zero && GetFocus() != site) SetFocus(site);
        SearchBox.Focus(FocusState.Programmatic);
    }

    // ---- Recomendacoes (RF-10) ----

    private void ShowRecommendations()
    {
        _cts?.Cancel();
        var pinned = _pins.All();
        var ids = pinned.Select(p => p.Id).ToHashSet();
        SetItems(pinned.Reverse().Concat(_recents.Where(r => !ids.Contains(r.Id))).Take(Math.Max(6, pinned.Count)), header: "Recomendações");
        // atualiza em segundo plano (thread STA para o COM do shell) para a proxima abertura
        _ = RecentsService.RefreshM365Async();
        var t = new Thread(() => { try { _recents = RecentsService.Load(); } catch { } }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    private void SetItems(IEnumerable<Result> results, string? header = null)
    {
        Items.Clear();
        foreach (var r in results) Items.Add(new ResultItem(r));
        SectionHeader.Text = header ?? "";
        SectionHeader.Visibility = header is not null && Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ResultsList.Visibility = Hint.Visibility = Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Items.Count > 0) ResultsList.SelectedIndex = 0;
        Resize(Items.Sum(i => i.RowHeight) + (header is not null && Items.Count > 0 ? 22 : 0));
    }

    /// <summary>A janela e criada no login e so escondida/mostrada.</summary>
    internal void PrepareHidden()
    {
        Resize(0);
        Activate();
        AppWindow.Hide();
        ScheduleTrim();
    }

    internal void Toggle()
    {
        if (AppWindow.IsVisible) HideWindow(restoreFocus: true); else ShowWindow();
    }

    private void ShowWindow()
    {
        _previousForeground = GetForegroundWindow();
        _apps.RefreshIfNeeded();
        CloseTerminalPanel();
        _actionsFor = null;
        SearchBox.Text = "";
        ShowRecommendations();
        PositionOnCursorMonitor();
        _trimTimer?.Stop();
        AppWindow.Show();
        _shownAt = DateTime.UtcNow;
        BringToFront();
        RestoreKeyboardFocus();
        // o Windows ainda pode mover o foco para o frame logo apos a ativacao; confirma de novo em seguida
        DispatcherQueue.TryEnqueue(RestoreKeyboardFocus);
    }

    private void HideWindow(bool restoreFocus)
    {
        _cts?.Cancel();
        AppWindow.Hide();
        if (restoreFocus && _previousForeground != IntPtr.Zero) SetForegroundWindow(_previousForeground);
        ScheduleTrim();
    }

    // SetForegroundWindow logo apos o SendInput; se falhar, AttachThreadInput com a thread em primeiro plano.
    private void BringToFront()
    {
        if (SetForegroundWindow(_hwnd)) return;
        var fg = GetForegroundWindow();
        var fgThread = GetWindowThreadProcessId(fg, out _);
        var me = GetCurrentThreadId();
        if (fgThread != me) AttachThreadInput(me, fgThread, true);
        SetForegroundWindow(_hwnd);
        if (fgThread != me) AttachThreadInput(me, fgThread, false);
    }

    private void PositionOnCursorMonitor()
    {
        GetCursorPos(out var pt);
        var area = DisplayArea.GetFromPoint(new PointInt32(pt.x, pt.y), DisplayAreaFallback.Nearest);
        var b = area.OuterBounds;
        var size = AppWindow.Size;
        AppWindow.Move(new PointInt32(b.X + (b.Width - size.Width) / 2, b.Y + b.Height / 4));
    }

    private void Resize(double itemsDip)
    {
        var scale = (_hwnd == IntPtr.Zero ? 96 : GetDpiForWindow(_hwnd)) / 96.0;
        var dip = SearchRowDip + (itemsDip > 0 ? itemsDip + HintDip : 0);
        AppWindow.Resize(new SizeInt32((int)(WidthDip * scale), (int)(dip * scale)));
    }

    // ---- busca ----

    private async void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _confirmId = null;
        _actionsFor = null;
        var text = SearchBox.Text;
        _lastQuery = text;

        // enquanto um comando roda, digitar nao muda o painel
        if (_termActive && _pty is { IsRunning: true }) return;
        if (_termActive) CloseTerminalPanel();

        _cts?.Cancel();
        if (text.Length == 0) { ShowRecommendations(); return; }

        var cts = _cts = new CancellationTokenSource();
        try
        {
            var results = await _engine.SearchAsync(text, cts.Token);
            if (cts.IsCancellationRequested) return;
            SetItems(results);
            if (FocusManager.GetFocusedElement(Content.XamlRoot) != SearchBox) SearchBox.Focus(FocusState.Programmatic);
        }
        catch (OperationCanceledException) { }
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        switch (e.Key)
        {
            case VirtualKey.Down: Move(+1); e.Handled = true; break;
            case VirtualKey.Up: Move(-1); e.Handled = true; break;
            case VirtualKey.Enter:
                if (_termActive) { if (ctrl) OpenCurrentInWindowsTerminal(); }
                else ActivateSelected(secondary: ctrl);
                e.Handled = true;
                break;
            case VirtualKey.C when ctrl && _pty is { IsRunning: true }:
                _pty.InterruptOrKill();           // RF-22: Ctrl+C interrompe
                e.Handled = true;
                break;
            case VirtualKey.C when ctrl && SearchBox.SelectedText.Length == 0 && !_termActive:
                CopySelectedValue();              // copiar caminho ou resultado
                e.Handled = true;
                break;
            case VirtualKey.K when ctrl && !_termActive:
                if (_actionsFor is not null) ExitActions(); else EnterActions();
                e.Handled = true;
                break;
            case VirtualKey.Escape:
                if (_actionsFor is not null) { ExitActions(); e.Handled = true; break; }
                if (_pty is { IsRunning: true }) _pty.InterruptOrKill();
                else if (_termActive) CloseTerminalPanel(restoreList: true);
                else if (SearchBox.Text.Length > 0) SearchBox.Text = "";
                else HideWindow(restoreFocus: true);
                e.Handled = true;
                break;
        }
    }

    private void CopySelectedValue()
    {
        if (ResultsList.SelectedItem is not ResultItem item) return;
        var r = item.Result;
        if (r.Action is ActionKind.OpenPath or ActionKind.CopyText || r.Address != AddressMatch.None)
        {
            ActionExecutor.CopyText(r.Target);
            item.Subtitle = "Copiado";
        }
    }

    private void Move(int delta)
    {
        if (Items.Count == 0) return;
        _confirmId = null;
        var i = Math.Clamp(ResultsList.SelectedIndex + delta, 0, Items.Count - 1);
        ResultsList.SelectedIndex = i;
        ResultsList.ScrollIntoView(Items[i]);
    }

    private void ResultsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ResultItem item) Run(item, secondary: false);
    }

    private void EnterActions()
    {
        if (ResultsList.SelectedItem is not ResultItem item || !ResultActions.HasActions(item.Result)) return;
        var r = item.Result;
        _actionsFor = r;
        var header = "Ações · " + r.Title;
        SetItems(ResultActions.For(r, _pins.IsPinned(r.Id)), header);
        Hint.Text = "↑↓ navegar · Enter executar · Esc ou Ctrl+K voltar";
    }

    private void ExitActions()
    {
        _actionsFor = null;
        Hint.Text = "↑↓ navegar · Enter abrir · Ctrl+Enter ação secundária · Ctrl+K ações · Ctrl+C copiar · Esc fechar";
        SearchBox_TextChanged(SearchBox, null!);
    }

    private void ActivateSelected(bool secondary)
    {
        if (ResultsList.SelectedItem is ResultItem item) Run(item, secondary);
    }

    private void Run(ResultItem item, bool secondary)
    {
        var r = item.Result;
        // RNF-10 / RF-19: destrutivos pedem um segundo Enter
        if (r.RequiresConfirmation && _confirmId != r.Id)
        {
            _confirmId = r.Id;
            item.Subtitle = "Pressione Enter novamente para confirmar";
            return;
        }
        try
        {
            if (r.Action == ActionKind.AppCommand && ResultActions.ParseCommand(r.Target) is var (verb, _) && verb is "pin" or "unpin")
            {
                if (_actionsFor is { } target) { if (verb == "pin") _pins.Pin(target); else _pins.Unpin(target.Id); }
                ExitActions();
                return;
            }
            if (r.Action == ActionKind.RunCommand)
            {
                var shell = r.Shell ?? TerminalShell.PowerShell;
                if (secondary) { ActionExecutor.OpenInWindowsTerminal(r.Target, _cwd, shell); _store.AddHistory(r.Target, DateTime.UtcNow, null, null, shell); HideWindow(false); }
                else RunInPanel(r.Target, shell);
                return;
            }
            ActionExecutor.Execute(r, secondary);
            if (!r.IsInline && r.Action != ActionKind.AppCommand && _actionsFor is null) _engine.RecordOpened(_lastQuery, r);
            HideWindow(restoreFocus: false);
        }
        catch (Exception ex)
        {
            item.Subtitle = "Não foi possível abrir: " + ex.Message;
        }
    }

    // ---- terminal (RF-20..22) ----

    private void RunInPanel(string command, TerminalShell shell)
    {
        _termShell = shell;
        // "cd" muda o diretorio de trabalho dos proximos comandos
        var newDir = shell == TerminalShell.Wsl ? null : TerminalProvider.TryChangeDirectory(command, _cwd);
        OpenTerminalPanel(command);
        if (newDir is not null)
        {
            _cwd = newDir; _store.SetSetting("terminal.cwd", newDir);
            lock (_term) _term.Write(newDir + "\r\n");
            _store.AddHistory(command, DateTime.UtcNow, 0, 0, shell);
            TermStatus.Text = "Diretório de trabalho alterado";
            RenderTerminal(force: true);
            return;
        }

        try
        {
            _pty?.Dispose();
            _pty = new ConPtyProcess();
            _pty.Output += s => { _lastOutputTick = Environment.TickCount64; lock (_term) _term.Write(s); };
            _pty.Exited += (code, dur) => DispatcherQueue.TryEnqueue(() =>
            {
                _store.AddHistory(command, DateTime.UtcNow, code, (long)dur.TotalMilliseconds, shell);
                TermStatus.Text = $"Código de saída {code} · {FormatDuration(dur)}  ·  Ctrl+Enter abre no Windows Terminal";
                RenderTerminal(force: true);
            });
            _inputWaitShown = false; _lastOutputTick = Environment.TickCount64;
            TermStatus.Text = "Executando…  (Ctrl+C interrompe)";
            _pty.Start(command, _cwd, shell);
        }
        catch (Exception ex)
        {
            lock (_term) _term.Write("Falha ao iniciar: " + ex.Message + "\r\n");
            TermStatus.Text = "Não foi possível executar";
            RenderTerminal(force: true);
        }
    }

    private static string FormatDuration(TimeSpan d) =>
        d.TotalSeconds < 1 ? $"{d.TotalMilliseconds:0} ms" : d.TotalMinutes < 1 ? $"{d.TotalSeconds:0.0} s" : $"{(int)d.TotalMinutes} min {d.Seconds} s";

    private void OpenTerminalPanel(string command)
    {
        _termActive = true;
        _termCommand = command;
        lock (_term) _term.Clear();
        _termRenderedVersion = -1;
        SectionHeader.Visibility = ResultsList.Visibility = Visibility.Collapsed;
        TerminalPanel.Visibility = Hint.Visibility = Visibility.Visible;
        Hint.Text = "Ctrl+C interrompe · Ctrl+Enter abre no Windows Terminal · Esc volta";
        Resize(160);
        _termTimer ??= CreateTermTimer();
        _termTimer.Start();
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer CreateTermTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(60);
        timer.Tick += (_, _) => { RenderTerminal(force: false); CheckInputWait(); };
        return timer;
    }

    private void CloseTerminalPanel(bool restoreList = false)
    {
        if (!_termActive) return;
        _termActive = false;
        _termTimer?.Stop();
        TerminalPanel.Visibility = Visibility.Collapsed;
        Hint.Text = "↑↓ navegar · Enter abrir · Ctrl+Enter ação secundária · Ctrl+K ações · Ctrl+C copiar · Esc fechar";
        if (restoreList) SearchBox_TextChanged(SearchBox, null!);
    }

    // Risco da spec: comando que pede entrada. Avisa e oferece o Windows Terminal em vez de deixar o painel "travado".
    private void CheckInputWait()
    {
        if (_pty is not { IsRunning: true }) return;
        string last;
        lock (_term) last = string.Concat(_term.Snapshot(1).LastOrDefault()?.Select(r => r.Text) ?? Array.Empty<string>());
        var idle = TimeSpan.FromMilliseconds(Environment.TickCount64 - _lastOutputTick);
        var waiting = InputWaitDetector.IsWaiting(last, idle, running: true);
        if (waiting == _inputWaitShown) return;
        _inputWaitShown = waiting;
        TermStatus.Text = waiting
            ? "Parece esperar uma resposta  ·  Ctrl+Enter abre no Windows Terminal  ·  Ctrl+C interrompe"
            : "Executando…  (Ctrl+C interrompe)";
    }

    private void RenderTerminal(bool force)
    {
        IReadOnlyList<IReadOnlyList<StyledRun>> snap; long version;
        lock (_term) { version = _term.Version; if (!force && version == _termRenderedVersion) return; snap = _term.Snapshot(400); }
        _termRenderedVersion = version;

        TermText.Blocks.Clear();
        foreach (var line in snap)
        {
            var para = new Paragraph { Margin = new Thickness(0) };
            if (line.Count == 0) para.Inlines.Add(new Run { Text = " " });
            foreach (var run in line)
            {
                var r = new Run { Text = run.Text };
                if (run.Style.Fg is { } fg) r.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, fg.R, fg.G, fg.B));
                if (run.Style.Bold) r.FontWeight = Microsoft.UI.Text.FontWeights.Bold;
                if (run.Style.Italic) r.FontStyle = Windows.UI.Text.FontStyle.Italic;
                if (run.Style.Underline) r.TextDecorations = Windows.UI.Text.TextDecorations.Underline;
                para.Inlines.Add(r);
            }
            TermText.Blocks.Add(para);
        }
        var h = Math.Clamp(snap.Count * 16 + 8, 80, 300);
        Resize(h + 22);
        TermScroll.ChangeView(null, TermScroll.ScrollableHeight + 1000, null, disableAnimation: true);
    }

    private void OpenCurrentInWindowsTerminal()
    {
        ActionExecutor.OpenInWindowsTerminal(_termCommand, _cwd, _termShell);
        HideWindow(restoreFocus: false);
    }
}
