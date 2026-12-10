using Spot.Core;
using Spot.Core.Providers;
using Spot.Core.Storage;
using Spot.Core.Terminal;

namespace Spot.Core.Tests;

public class TerminalBufferTests
{
    private static string Text(string input) { var b = new TerminalBuffer(); b.Write(input); return b.PlainText(); }

    [Fact] public void PlainLines() => Assert.Equal("a\nb", Text("a\r\nb"));
    [Fact] public void CarriageReturnOverwrites() => Assert.Equal("100%", Text("10%\r100%").Replace("100%", "100%"));
    [Fact] public void CarriageReturnKeepsLongerTail() => Assert.Equal("XYcde", Text("abcde\rXY"));
    [Fact] public void EraseLineToEnd() => Assert.Equal("ab", Text("abcde\b\b\b\x1b[K"));
    [Fact] public void ClearScreenDropsPrevious() => Assert.Equal("novo", Text("velho\r\n\x1b[2J\x1b[Hnovo"));
    [Fact] public void StripsOscTitleAndPrivateModes() => Assert.Equal("ok", Text("\x1b]0;titulo\a\x1b[?25l\x1b[?9001hok"));
    [Fact] public void StripsOscWithStTerminator() => Assert.Equal("ok", Text("\x1b]0;t\x1b\\ok"));

    [Fact]
    public void SgrColorsAndReset()
    {
        var b = new TerminalBuffer();
        b.Write("\x1b[31mred\x1b[0m plain \x1b[1;32mgreen\x1b[m");
        var runs = b.Snapshot()[0];
        Assert.Equal(new[] { "red", " plain ", "green" }, runs.Select(r => r.Text));
        Assert.NotNull(runs[0].Style.Fg);
        Assert.Null(runs[1].Style.Fg);
        Assert.True(runs[2].Style.Bold);
    }

    [Fact]
    public void ExtendedColors()
    {
        var b = new TerminalBuffer();
        b.Write("\x1b[38;2;10;20;30mA\x1b[38;5;196mB");
        var runs = b.Snapshot()[0];
        Assert.Equal(new Rgb(10, 20, 30), runs[0].Style.Fg);
        Assert.Equal(new Rgb(255, 0, 0), runs[1].Style.Fg);
    }

    [Fact]
    public void SequenceSplitAcrossWrites()
    {
        var b = new TerminalBuffer();
        b.Write("\x1b[3"); b.Write("1mhi");
        Assert.Equal("hi", b.PlainText());
        Assert.NotNull(b.Snapshot()[0][0].Style.Fg);
    }

    [Fact]
    public void KeepsOnlyMaxLines()
    {
        var b = new TerminalBuffer(maxLines: 100);
        for (var i = 0; i < 500; i++) b.Write($"l{i}\r\n");
        Assert.Equal(100, b.LineCount);
        Assert.Contains("l499", b.PlainText());
        Assert.DoesNotContain("l0\n", b.PlainText());
    }
}

public class StoreTests : IDisposable
{
    private readonly LocalStore _s = new(":memory:");

    [Fact]
    public void ClipsDedupeConsecutiveAndCapAt200()
    {
        _s.AddClip("a", DateTime.UtcNow); _s.AddClip("a", DateTime.UtcNow);
        Assert.Single(_s.SearchClips(""));
        for (var i = 0; i < 300; i++) _s.AddClip("item " + i, DateTime.UtcNow);
        Assert.Equal(LocalStore.MaxClips, _s.SearchClips("", 1000).Count);
        Assert.Equal("item 299", _s.SearchClips("")[0].Text);
    }

    [Fact]
    public void ClipSearchAndClear()
    {
        _s.AddClip("hello world", DateTime.UtcNow); _s.AddClip("100% sure_thing", DateTime.UtcNow);
        Assert.Single(_s.SearchClips("world"));
        Assert.Single(_s.SearchClips("100%"));
        _s.ClearClips();
        Assert.Empty(_s.SearchClips(""));
    }

    [Fact]
    public void HistoryIsDistinctNewestFirst()
    {
        foreach (var c in new[] { "dir", "git status", "dir" }) _s.AddHistory(c, DateTime.UtcNow, 0, 5);
        Assert.Equal(new[] { "dir", "git status" }, _s.History());
        Assert.Equal(new[] { "git status" }, _s.History("git"));
    }

    [Fact]
    public void FavoritesUpsertAndRemove()
    {
        _s.SetFavorite("gs", "git status"); _s.SetFavorite("GS", "git status -sb");
        Assert.Equal(("gs", "git status -sb"), Assert.Single(_s.Favorites()));
        _s.RemoveFavorite("gs");
        Assert.Empty(_s.Favorites());
    }

    [Fact]
    public async Task ClipboardProviderListsAndOffersPrivacyCommands()
    {
        _s.AddClip("segredo123", DateTime.UtcNow);
        var l = new List<Result>();
        await foreach (var r in new ClipboardProvider(_s).QueryAsync(new Query("cb ", "", "cb "), default)) l.Add(r);
        Assert.Contains(l, r => r.Target == "clipboard:clear");
        Assert.Contains(l, r => r.Target == "segredo123" && r.Action == ActionKind.CopyText);
    }

    [Fact]
    public async Task TerminalProviderRunFavHistory()
    {
        _s.SetFavorite("gs", "git status"); _s.AddHistory("dir c:\\", DateTime.UtcNow, 0, 1);
        var p = new TerminalProvider(_s);
        async Task<List<Result>> Q(string t) { var l = new List<Result>(); await foreach (var r in p.QueryAsync(new Query(">" + t, t, ">"), default)) l.Add(r); return l; }

        var run = await Q("gs");
        Assert.Contains(run, r => r.Id == "term:PowerShell:fav:gs" && r.Target == "git status");
        Assert.Contains(run, r => r.Id == "term:PowerShell:run" && r.Target == "gs");

        Assert.Contains(await Q("dir"), r => r.Id.StartsWith("term:PowerShell:hist:"));
        Assert.Equal("terminal:fav:ll=ls -la", (await Q("fav ll = ls -la")).Single().Target);
        Assert.Equal("terminal:unfav:ll", (await Q("unfav ll")).Single().Target);
    }

    [Fact]
    public void HistoryIsSeparatedPerShell()
    {
        _s.AddHistory("dir", DateTime.UtcNow, 0, 1, TerminalShell.Cmd);
        _s.AddHistory("ls -la", DateTime.UtcNow, 0, 1, TerminalShell.Wsl);
        Assert.Equal(new[] { "dir" }, _s.History(shell: TerminalShell.Cmd));
        Assert.Equal(new[] { "ls -la" }, _s.History(shell: TerminalShell.Wsl));
        Assert.Empty(_s.History());
    }

    [Fact]
    public async Task ShellProvidersUseTheirOwnPrefixAndTagResults()
    {
        var cmd = new TerminalProvider(_s, TerminalShell.Cmd);
        var wsl = new TerminalProvider(_s, TerminalShell.Wsl);
        Assert.Equal("cmd>", cmd.Prefix); Assert.Equal("wsl>", wsl.Prefix);
        var l = new List<Result>();
        await foreach (var r in wsl.QueryAsync(new Query("wsl>ls", "ls", "wsl>"), default)) l.Add(r);
        Assert.All(l.Where(r => r.Action == ActionKind.RunCommand), r => Assert.Equal(TerminalShell.Wsl, r.Shell));
        Assert.Contains(l, r => r.Target == "ls");
    }

    [Fact]
    public void EngineRoutesPrefixesToTheRightShell()
    {
        var engine = new SearchEngine(new IResultProvider[]
        {
            new TerminalProvider(_s), new TerminalProvider(_s, TerminalShell.Cmd), new TerminalProvider(_s, TerminalShell.Wsl),
        }, new InMemoryUsageStore());
        Assert.Equal("cmd>", engine.Parse("cmd>dir").Prefix);
        Assert.Equal("wsl>", engine.Parse("wsl>ls").Prefix);
        Assert.Equal(">", engine.Parse(">dir").Prefix);
        Assert.Equal("dir", engine.Parse("cmd>dir").Text);
    }

    [Fact]
    public void ChangeDirectoryResolvesRelativeAndRejectsMissing()
    {
        var root = Path.GetTempPath();
        var dir = Path.Combine(root, "spot-cd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        try
        {
            Assert.Equal(Path.Combine(dir, "sub"), TerminalProvider.TryChangeDirectory("cd sub", dir));
            Assert.Equal(dir, TerminalProvider.TryChangeDirectory("cd ..", Path.Combine(dir, "sub")));
            Assert.Null(TerminalProvider.TryChangeDirectory("cd nada", dir));
            Assert.Null(TerminalProvider.TryChangeDirectory("dir", dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    public void Dispose() => _s.Dispose();
}

public class InputWaitTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(2), Short = TimeSpan.FromMilliseconds(300);

    [Theory]
    [InlineData("Do you want to continue? [Y/n]")]
    [InlineData("Remover o arquivo? (s/n)")]
    [InlineData("Press any key to continue . . .")]
    [InlineData("Password:")]
    [InlineData("Enter your name:")]
    [InlineData("Sobrescrever? ")]
    public void PromptsAreDetectedAfterIdle(string line) =>
        Assert.True(Spot.Core.Terminal.InputWaitDetector.IsWaiting(line, Long, running: true));

    [Fact]
    public void NotWhenRecentOutputOrFinishedOrNotAPrompt()
    {
        Assert.False(Spot.Core.Terminal.InputWaitDetector.IsWaiting("Password:", Short, true));
        Assert.False(Spot.Core.Terminal.InputWaitDetector.IsWaiting("Password:", Long, false));
        Assert.False(Spot.Core.Terminal.InputWaitDetector.IsWaiting("Compilando projeto 45%", Long, true));
        Assert.False(Spot.Core.Terminal.InputWaitDetector.IsWaiting("   ", Long, true));
    }
}
