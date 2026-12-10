using Spot.Core;
using Spot.Core.Storage;

namespace Spot.Core.Tests;

public class ActionsTests
{
    private static Result File(string path = @"C:\x\a.docx") => new("file:" + path, "a.docx", @"C:\x", ResultGroup.Files, 80, ActionKind.OpenPath, path);
    private static Result App() => new("app:1", "Bloco de Notas", null, ResultGroup.Apps, 90, ActionKind.OpenApp, @"C:\Windows\notepad.exe");
    private static Result Cloud() => new("m365:1", "x.xlsx", null, ResultGroup.M365, 70, ActionKind.OpenM365, "https://c.sharepoint.com/x.xlsx");

    [Fact]
    public void FileHasOpenWithRevealCopyAndPin()
    {
        var t = ResultActions.For(File(), false).Select(a => a.Title).ToArray();
        Assert.Equal(new[] { "Abrir", "Abrir com…", "Mostrar no Explorer", "Copiar caminho", "Fixar" }, t);
    }

    [Fact]
    public void AppHasAdminAndRevealOnlyWhenPathIsReal()
    {
        Assert.Contains(ResultActions.For(App(), false), a => a.Title == "Abrir como administrador");
        Assert.Contains(ResultActions.For(App(), false), a => a.Title == "Abrir local do arquivo");
        var store = App() with { Target = "Microsoft.WindowsStore_8wekyb3d8bbwe!App" };
        Assert.DoesNotContain(ResultActions.For(store, false), a => a.Title == "Abrir local do arquivo");
    }

    [Fact]
    public void CloudFileCanOpenInBrowserAndCopyLink() =>
        Assert.Equal(new[] { "Abrir", "Abrir no navegador", "Copiar link", "Fixar" }, ResultActions.For(Cloud(), false).Select(a => a.Title));

    [Fact]
    public void PinnedItemOffersUnpin() => Assert.Equal("Desafixar", ResultActions.For(File(), true).Last().Title);

    [Fact]
    public void ResultsWithoutActionsGiveNone()
    {
        var calc = new Result("c", "4", null, ResultGroup.Actions, 100, ActionKind.CopyText, "4");
        Assert.False(ResultActions.HasActions(calc));
        Assert.Empty(ResultActions.For(calc, false));
    }

    [Fact]
    public void ActionOrderIsPreservedByScore()
    {
        var s = ResultActions.For(File(), false).Select(a => a.MatchScore).ToArray();
        Assert.Equal(s.OrderByDescending(x => x), s);
    }

    [Theory]
    [InlineData("item:reveal:C:\\a b\\c.txt", "reveal", "C:\\a b\\c.txt")]
    [InlineData("item:pin:file:C:\\x", "pin", "file:C:\\x")]
    public void ParsesItemCommands(string target, string verb, string payload) =>
        Assert.Equal((verb, payload), ResultActions.ParseCommand(target));

    [Fact]
    public void NonItemTargetsAreNotCommands() => Assert.Null(ResultActions.ParseCommand("clipboard:clear"));

    [Fact]
    public void PinsPersistAndUnpinAndKeepOrder()
    {
        using var db = new LocalStore(":memory:");
        var pins = new PinStore(db);
        pins.Pin(File(@"C:\1.txt")); pins.Pin(Cloud()); pins.Pin(File(@"C:\1.txt"));   // repetir nao duplica
        Assert.Equal(new[] { "m365:1", @"file:C:\1.txt" }, pins.All().Select(p => p.Id));
        Assert.True(pins.IsPinned("m365:1"));
        pins.Unpin("m365:1");
        Assert.False(pins.IsPinned("m365:1"));
        Assert.Equal(ActionKind.OpenPath, Assert.Single(pins.All()).Action);
    }

    [Fact]
    public void PinStoreCapsAt12AndSurvivesCorruptJson()
    {
        using var db = new LocalStore(":memory:");
        var pins = new PinStore(db);
        for (int i = 0; i < 15; i++) pins.Pin(File($@"C:\{i}.txt"));
        Assert.Equal(12, pins.All().Count);
        db.SetSetting("pins", "{lixo");
        Assert.Empty(pins.All());
    }
}
