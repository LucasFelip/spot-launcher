using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Spot.Core;

namespace Spot.App;

public sealed partial class ResultItem : ObservableObject
{
    public Result Result { get; }

    [ObservableProperty] private string _subtitle;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IconVisibility), nameof(GlyphVisibility))]
    private ImageSource? _icon;

    public ResultItem(Result r)
    {
        Result = r;
        _subtitle = r.Subtitle ?? "";
        if (r.IconHint is "app" or "file" or "folder") _ = LoadIconAsync();
    }

    public string Title => Result.Title;
    public double RowHeight => Result.IsInline ? 72 : 44;
    public double TitleSize => Result.IsInline ? 28 : 14;
    public Visibility SubtitleVisibility => string.IsNullOrEmpty(Subtitle) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility IconVisibility => Icon is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility GlyphVisibility => Icon is null ? Visibility.Visible : Visibility.Collapsed;

    // Segoe Fluent Icons
    public string Glyph => Result.IconHint switch
    {
        "settings" => "",
        "calc" => "",
        "web" => "",
        "power" => "",
        "file" => "",
        "folder" => "",
        "clip" => "",
        "terminal" => "",
        "star" => "",
        "cloudfile" => "",
        "account" => "",
        "history" => "",
        "open" => "\uE8A7",
        "shield" => "\uEA18",
        "reveal" => "\uE838",
        "openwith" => "\uE7AC",
        "copy" => "\uE8C8",
        "pin" => "\uE718",
        "url" => "\uE774",
        _ => "",
    };

    partial void OnSubtitleChanged(string value) => OnPropertyChanged(nameof(SubtitleVisibility));

    private async Task LoadIconAsync() => Icon = await IconService.GetAsync(Result.IconHint == "app" ? @"shell:AppsFolder\" + Result.Target : Result.Target);
}
