using Spot.Core;

namespace Spot.Core.Tests;

public class ConfigTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spot-cfg-" + Guid.NewGuid().ToString("N"));
    public ConfigTests() => Directory.CreateDirectory(_dir);
    private string Write(string json) { var p = Path.Combine(_dir, "config.json"); File.WriteAllText(p, json); return p; }

    [Fact]
    public void MissingFileGivesDefaults()
    {
        var c = SpotConfig.Load(Path.Combine(_dir, "nao-existe.json"));
        Assert.False(c.M365.IsConfigured);
        Assert.Equal((">", "cmd>", "wsl>"), (c.TerminalPrefixes.PowerShell, c.TerminalPrefixes.Cmd, c.TerminalPrefixes.Wsl));
    }

    [Fact]
    public void ReadsM365AndCustomPrefixesIgnoringCaseAndComments()
    {
        var c = SpotConfig.Load(Write("""
            { // registro do app
              "m365": { "clientId": "abc-123", "tenantId": "contoso.onmicrosoft.com" },
              "terminalPrefixes": { "powershell": "ps>", "wsl": "$" },
              "indexRoots": ["D:\\Docs"], }
            """));
        Assert.True(c.M365.IsConfigured);
        Assert.Equal("abc-123", c.M365.ClientId);
        Assert.Equal("ps>", c.TerminalPrefixes.PowerShell);
        Assert.Equal("cmd>", c.TerminalPrefixes.Cmd);
        Assert.Equal("$", c.TerminalPrefixes.Wsl);
        Assert.Equal(new[] { @"D:\Docs" }, c.IndexRoots);
    }

    [Fact]
    public void DuplicatePrefixesFallBackToDefaults()
    {
        var c = SpotConfig.Load(Write("""{ "terminalPrefixes": { "powershell": ">", "cmd": ">" } }"""));
        Assert.Equal("cmd>", c.TerminalPrefixes.Cmd);
    }

    [Fact]
    public void ExternalDriveSettingsHaveSafeDefaultsAndAreRead()
    {
        var d = SpotConfig.Load(Path.Combine(_dir, "nao-existe.json"));
        Assert.True(d.IndexExternalDrives && d.IndexRemovableDrives && d.IndexFixedDrives && d.ShowOfflineResults);
        Assert.Empty(d.IgnoredVolumes);
        Assert.Equal(0, d.OfflineRetentionDays);

        var c = SpotConfig.Load(Write("""
            { "indexFixedDrives": false, "ignoredVolumes": ["A1B2C3D4", "Backup do Joao"],
              "offlineRetentionDays": -5, "showOfflineResults": false }
            """));
        Assert.False(c.IndexFixedDrives);
        Assert.True(c.IndexRemovableDrives);
        Assert.Equal(new[] { "A1B2C3D4", "Backup do Joao" }, c.IgnoredVolumes);
        Assert.Equal(0, c.OfflineRetentionDays);   // negativo vira "guardar para sempre"
        Assert.False(c.ShowOfflineResults);
    }

    [Fact]
    public void CorruptFileGivesDefaults() => Assert.False(SpotConfig.Load(Write("{ nao e json")).M365.IsConfigured);

    [Fact]
    public void TemplateIsCreatedOnceAndNeverOverwritten()
    {
        var p = Path.Combine(_dir, "novo", "config.json");
        SpotConfig.WriteTemplateIfMissing(p);
        Assert.True(File.Exists(p));
        File.WriteAllText(p, """{"m365":{"clientId":"x"}}""");
        SpotConfig.WriteTemplateIfMissing(p);
        Assert.True(SpotConfig.Load(p).M365.IsConfigured);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }
}
