using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Spot.Core;
using Spot.Core.Conversions;
using Spot.Core.Files;
using Spot.Core.M365;
using Spot.Core.Providers;
using Spot.Core.Storage;

namespace Spot.App;

public partial class App : Microsoft.UI.Xaml.Application
{
    private Mutex? _mutex;
    private MainWindow? _window;
    private InputThread? _input;
    private AppsProvider? _apps;
    private LocalStore? _store;
    private FileIndex? _fileIndex;
    private IndexService? _indexer;
    private ExternalDriveService? _drives;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _mutex = new Mutex(true, @"Local\Spot.SingleInstance", out var first);
        if (!first) { Exit(); return; }

        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Spot");
        var configPath = Path.Combine(data, "config.json");
        SpotConfig.WriteTemplateIfMissing(configPath);
        var config = SpotConfig.Load(configPath);
        _store = new LocalStore(Path.Combine(data, "spot.db"));
        ClipboardState.Paused = _store.GetSetting("clipboard.paused") == "1";
        ActionExecutor.Store = _store;

        _apps = new AppsProvider();
        _apps.RefreshIfNeeded();

        // RF-09: perfil do usuario e OneDrive local (pastas configuraveis ficam para a tela de configuracoes)
        _fileIndex = new FileIndex(Path.Combine(data, "index.db"));
        var roots = config.IndexRoots.Count > 0
            ? config.IndexRoots.ToList()
            : new List<string> { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
        foreach (var v in new[] { "OneDrive", "OneDriveCommercial" })
            if (Environment.GetEnvironmentVariable(v) is { Length: > 0 } od && !roots.Any(r => od.StartsWith(r, StringComparison.OrdinalIgnoreCase))) roots.Add(od);
        _indexer = new IndexService(_fileIndex, roots,
            excludes: IndexService.DefaultExcludes.Concat(config.IndexExcludes), shouldPause: Native.OnLowBattery);

        // RF-12: M365 so liga se houver registro de aplicativo (clientId) em config.json
        var auth = new MsalAuth(config.M365.ClientId, config.M365.TenantId);
        ActionExecutor.Auth = auth;
        var graph = new GraphProvider(auth, new GraphApi(), _store);
        RecentsService.Graph = graph;

        var engine = new SearchEngine(
            new IResultProvider[]
            {
                _apps, new SettingsProvider(), new CalculatorProvider(),
                new ConversionProvider(new PtaxRateSource(Path.Combine(data, "ptax-cache.json"))),
                new FilesProvider(_fileIndex, config.ShowOfflineResults), new SystemCommandsProvider(), new WebSearchProvider(config),
                new ClipboardProvider(_store),
                graph,
                new TerminalProvider(_store, TerminalShell.PowerShell, config.TerminalPrefixes.PowerShell),
                new TerminalProvider(_store, TerminalShell.Cmd, config.TerminalPrefixes.Cmd),
                new TerminalProvider(_store, TerminalShell.Wsl, config.TerminalPrefixes.Wsl),
            },
            new JsonUsageStore(Path.Combine(data, "usage.json")));

        _window = new MainWindow(engine, _apps, _store);
        _window.PrepareHidden();

        // --no-hook: so Alt+Space (RF-04), util se o EDR barrar o hook
        var useHook = !Environment.GetCommandLineArgs().Contains("--no-hook");
        var dq = DispatcherQueue.GetForCurrentThread();
        _input = new InputThread(useHook);
        _input.ToggleRequested += () => dq.TryEnqueue(() => _window.Toggle());
        _input.ExitRequested += () => dq.TryEnqueue(Shutdown);
        var clip = new ClipboardMonitor(_store);
        _input.ClipboardUpdated += clip.OnClipboardUpdate;   // roda na thread de entrada (loop de mensagens)
        _input.Start();

        _indexer.ScanCompleted += () => dq.TryEnqueue(() => _window.RequestTrim());
        _indexer.Start();   // varredura inicial em segundo plano, prioridade baixa (RNF-05)
        if (config.IndexExternalDrives)
        {
            var driveOptions = new ExternalDriveOptions(config.IndexRemovableDrives, config.IndexFixedDrives,
                config.IgnoredVolumes, config.OfflineRetentionDays);
            _drives = new ExternalDriveService(new WindowsVolumeSource(), _fileIndex, _indexer, driveOptions);
            _drives.Start();
        }
        else _fileIndex.ForgetAllVolumes();   // desligado na configuracao: nao deixa itens de unidades antigas na busca
    }

    private void Shutdown()
    {
        _input?.Dispose();
        _drives?.Dispose();
        _indexer?.Dispose();
        _apps?.Dispose();
        _fileIndex?.Dispose();
        _store?.Dispose();
        Exit();
    }
}
