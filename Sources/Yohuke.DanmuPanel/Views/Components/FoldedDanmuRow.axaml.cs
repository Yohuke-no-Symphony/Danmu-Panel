using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using Yohuke.DanmuPanel.I18n;
using Yohuke.DanmuPanel.Services;
using Yohuke.DanmuPanel.ViewModels;

namespace Yohuke.DanmuPanel.Views.Components;

internal sealed partial class FoldedDanmuRow : Button
{
    private FoldedDanmuRowViewModel? group;

    public IUserAvatarService AvatarService { get; }

    internal event Action? RepresentativeChanged;

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(Button);

    internal FoldedDanmuRow(IUserAvatarService avatarService, EmoticonBitmapCache bitmapCache)
    {
        AvatarService = avatarService;
        AvaloniaXamlLoader.Load(this);
        this.FindControl<EmoticonTextBlock>("FoldedOriginal")!.BitmapCache = bitmapCache;
    }

    internal void UpdateAlternatingBackground(int index)
    {
        PseudoClasses.Set(":alternate", (index & 1) != 0);
    }

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.GetVisualRoot() is not null)
        {
            ObserveGroup(DataContext as FoldedDanmuRowViewModel);
        }
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Localization.LanguageChanged += OnLanguageChanged;
        ObserveGroup(DataContext as FoldedDanmuRowViewModel);
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Localization.LanguageChanged -= OnLanguageChanged;
        ObserveGroup(null);
        base.OnDetachedFromVisualTree(e);
    }

    private void ObserveGroup(FoldedDanmuRowViewModel? value)
    {
        if (ReferenceEquals(group, value))
        {
            return;
        }
        if (group is not null)
        {
            group.PropertyChanged -= OnGroupChanged;
        }
        group = value;
        if (group is not null)
        {
            group.PropertyChanged += OnGroupChanged;
        }
        UpdateDescription();
        RepresentativeChanged?.Invoke();
    }

    private void OnGroupChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FoldedDanmuRowViewModel.Representative))
        {
            RepresentativeChanged?.Invoke();
        }
        if (e.PropertyName is nameof(FoldedDanmuRowViewModel.Representative) or nameof(FoldedDanmuRowViewModel.Count) or
            nameof(FoldedDanmuRowViewModel.SenderCount) or nameof(FoldedDanmuRowViewModel.HasSpecialAttention))
        {
            UpdateDescription();
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        UpdateDescription();
    }

    private void UpdateDescription()
    {
        if (group is null)
        {
            ClearValue(AutomationProperties.NameProperty);
            ClearValue(ToolTip.TipProperty);
            return;
        }
        var count = Localization.Format("Panel.FoldedDanmuCount", group.Count);
        var senders = Localization.Format("Panel.FoldedDanmuSenderCount", group.SenderCount);
        var attention = group.HasSpecialAttention ? " · " + Localization.Get("Panel.FoldedDanmuSpecialAttention") : "";
        AutomationProperties.SetName(this, $"{group.Representative.Record.Content} · {senders} · {count}{attention}");
        ToolTip.SetTip(this, $"{Localization.Get("Panel.FoldedDanmuDetails")} · {senders} · {count}");
    }
}
