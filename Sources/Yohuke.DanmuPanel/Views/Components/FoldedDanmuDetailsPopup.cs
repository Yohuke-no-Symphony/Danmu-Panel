using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Yohuke.DanmuPanel.ViewModels;

namespace Yohuke.DanmuPanel.Views.Components;

internal sealed class FoldedDanmuDetailsPopup : Flyout
{
    private const double POPUP_WINDOW_MARGIN = 32;
    private const double MAX_POPUP_HEIGHT = 360;
    private readonly FoldedDanmuDetailsSurface surface;
    private readonly FeedViewModel model;
    private DanmuFeedScrollController? scroll;

    internal FoldedDanmuRowViewModel Group { get; }
    internal MessageFeedListBox List { get; }

    internal FoldedDanmuDetailsPopup(FoldedDanmuRowViewModel group, FeedViewModel model, MessageFeedListBox list)
    {
        Group = group;
        List = list;
        this.model = model;
        surface = new() { DataContext = model };
        surface.ListHost.Content = list;
        surface.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble);
        surface.AddHandler(EmoticonTextBlock.AsyncContentUpdatingEvent, (_, _) => BeginViewportUpdate());
        surface.AddHandler(EmoticonTextBlock.AsyncContentUpdatedEvent, (_, _) =>
        {
            scroll?.NotifyLayoutChanged();
            EndViewportUpdate();
        });
        Content = surface;
        FlyoutPresenterTheme = surface.PresenterTheme;
        Placement = PlacementMode.AnchorAndGravity;
        PlacementAnchor = PopupAnchor.BottomLeft;
        PlacementGravity = PopupGravity.BottomRight;
        OverlayDismissEventPassThrough = false;
        Opened += (_, _) =>
        {
            List.Focus();
            Dispatcher.UIThread.Post(AttachScroll, DispatcherPriority.Loaded);
        };
        Closed += (_, _) =>
        {
            List.TemplateApplied -= OnListTemplateApplied;
            scroll?.Dispose();
            scroll = null;
            List.ItemsSource = null;
        };
        List.TemplateApplied += OnListTemplateApplied;
    }

    internal void Show(Control owner, TopLevel topLevel, Rect anchorBounds)
    {
        var rowInsets = Math.Max(0, owner.Bounds.Width - anchorBounds.Width);
        void UpdateAvailableSize()
        {
            var availableWidth = Math.Min(owner.Bounds.Width - rowInsets, topLevel.ClientSize.Width - POPUP_WINDOW_MARGIN);
            Popup.MaxWidth = Math.Max(0, availableWidth);
            Popup.MaxHeight = Math.Min(MAX_POPUP_HEIGHT, Math.Max(0, topLevel.ClientSize.Height - POPUP_WINDOW_MARGIN));
        }

        void OnSizeChanged(object? sender, SizeChangedEventArgs args)
        {
            UpdateAvailableSize();
        }

        void OnClosed(object? sender, EventArgs args)
        {
            owner.SizeChanged -= OnSizeChanged;
            topLevel.SizeChanged -= OnSizeChanged;
            Closed -= OnClosed;
        }

        Popup.PlacementRect = anchorBounds;
        UpdateAvailableSize();
        ShowAt(owner);
        if (IsOpen)
        {
            owner.SizeChanged += OnSizeChanged;
            topLevel.SizeChanged += OnSizeChanged;
            Closed += OnClosed;
        }
    }

    internal void BeginViewportUpdate()
    {
        scroll?.BeginViewportUpdate();
    }

    internal void EndViewportUpdate()
    {
        scroll?.EndViewportUpdate();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Hide();
        }
    }

    private void OnListTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        AttachScroll();
    }

    private void AttachScroll()
    {
        if (!IsOpen || scroll is not null || !List.IsAttachedToVisualTree() || List.Scroll is not ScrollViewer viewer)
        {
            return;
        }
        scroll = new(viewer, List);
        scroll.Attach(Group.Members);
        for (var index = 0; index < model.ViewportUpdateDepth; index++)
        {
            scroll.BeginViewportUpdate();
        }
    }
}
