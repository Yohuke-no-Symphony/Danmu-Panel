using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Yohuke.DanmuPanel.Models.Messages;
using Yohuke.DanmuPanel.ViewModels;
using Yohuke.DanmuPanel.Views.Components;

namespace Yohuke.DanmuPanel.Views;

public sealed partial class MessageFeedView
{
    internal FoldedDanmuDetailsPopup? FoldedDetailsPopup { get; private set; }

    private FoldedDanmuRow CreateFoldedRow()
    {
        var row = new FoldedDanmuRow(runtime.UserAvatars, EmoticonBitmaps);
        row.Click += (_, args) =>
        {
            if (ReferenceEquals(args.Source, row))
            {
                args.Handled = true;
                ShowFoldedDetails(row);
            }
        };
        return row;
    }

    private void ShowFoldedDetails(FoldedDanmuRow row)
    {
        if (row.DataContext is not FoldedDanmuRowViewModel group || !Model.ScrollingRows.Contains(group) ||
            row.TranslatePoint(default, this) is not { } origin || TopLevel.GetTopLevel(this) is not { } owner)
        {
            return;
        }

        FoldedDetailsPopup?.Hide();
        CopyPopup?.Hide();
        var details = CreateList(group.Members, MessageKind.Danmu, "FoldedDanmuMessages", isFoldedDetails: true);
        var popup = new FoldedDanmuDetailsPopup(group, Model, details);
        FoldedDetailsPopup = popup;
        popup.Closed += (_, _) =>
        {
            if (!ReferenceEquals(popup, FoldedDetailsPopup))
            {
                return;
            }
            FoldedDetailsPopup = null;
            CopyPopup?.Hide();
            var rowButton = (list.ContainerFromItem(group) as FoldedDanmuListBoxItem)?.Row;
            if (list.GetVisualRoot() is not null && rowButton?.Focus() != true)
            {
                list.Focus();
            }
        };
        popup.Show(this, owner, new Rect(origin, row.Bounds.Size));
    }

    private void OnScrollingRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (FoldedDetailsPopup is not { } popup || Model.ScrollingRows.Contains(popup.Group))
        {
            return;
        }
        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(popup, FoldedDetailsPopup) && !Model.ScrollingRows.Contains(popup.Group))
            {
                popup.Hide();
            }
        }, DispatcherPriority.Loaded);
    }
}
