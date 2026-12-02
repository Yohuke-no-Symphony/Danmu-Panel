using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Yohuke.DanmuPanel.I18n;
using Yohuke.DanmuPanel.Models.Messages;
using Yohuke.DanmuPanel.Services;
using Yohuke.DanmuPanel.Tests.Messages;
using Yohuke.DanmuPanel.ViewModels;
using Yohuke.DanmuPanel.Views;
using Yohuke.DanmuPanel.Views.Components;
using Xunit;

namespace Yohuke.DanmuPanel.Tests.Integration;

/// <summary>验证粉丝牌偏好原位更新真实消息并回收整列布局空间。</summary>
public sealed class MessageFeedMedalTests
{
    /// <summary>切换两项粉丝牌偏好时，置顶和滚动消息切换列宽并保留原始牌子。</summary>
    [AvaloniaTheory]
    [InlineData(false, 1.0, 760)]
    [InlineData(true, 1.0, 760)]
    [InlineData(false, 1.5, 360)]
    [InlineData(true, 1.5, 360)]
    public async Task PreferenceCollapsesAndRestoresMedalColumn(bool compact, double scale, int width)
    {
        using var directory = new MessageStoreTestDirectory();
        var roomMedals = new ControlledRoomMedalService();
        roomMedals.Cached["123"] = new(123, 0, 42, "本房牌");
        await using var runtime = new PanelRuntime(new(directory.Path), new()
        {
            Settings = new() { CompactDanmuDisplay = compact, MessageTextScale = scale }
        }, roomMedals: roomMedals);
        var settings = runtime.Configuration.Settings;
        var withMedal = new MessageRecord
        {
            RoomTabId = "tab", RoomId = "123", Kind = MessageKind.Danmu,
            UserName = "有粉丝牌", Content = "带牌子的弹幕", MedalName = "本房牌", MedalOwnerUid = 42, MedalLevel = 120
        };
        var withoutMedal = withMedal with
        {
            Id = "without-medal", UserName = "无粉丝牌", Content = "没有牌子的弹幕", MedalName = "", MedalOwnerUid = 0, MedalLevel = 0
        };
        var foreignMedal = withMedal with
        {
            Id = "foreign-medal", UserName = "外房观众", Content = "外房牌子的弹幕", IsHistory = true,
            MedalName = "外房牌", MedalOwnerUid = 99, MedalLevel = 35, MedalGuardLevel = 1
        };
        await runtime.Messages.AppendAsync(withMedal, settings.Reading);
        await runtime.Messages.AppendAsync(withoutMedal, settings.Reading);
        await runtime.Messages.AppendAsync(foreignMedal, settings.Reading);
        await runtime.Messages.TogglePinAsync(withMedal.Id);
        var view = new MessageFeedView(runtime, MessageKind.Danmu, exception => throw exception);
        var window = new Window { Content = view, Width = width, Height = 480 };
        try
        {
            await view.Model.SelectRoomAsync(new() { Id = "tab", RoomId = "123", OwnerUid = "42" });
            window.Show();
            Pump(window);
            var rows = view.GetVisualDescendants().OfType<MessageFeedRow>().ToArray();
            Assert.Equal(3, rows.Length);
            Assert.Single(view.Model.PinnedItems);
            var originalItems = view.Model.Items.ToArray();
            var originalWidths = rows.Select(row => Layout(row).ColumnDefinitions[0].ActualWidth).ToArray();
            var pinnedRow = Assert.Single(rows, row => row.DataContext is MessageItemViewModel { ShowPinBadge: true });
            var pinnedRowIcon = Assert.Single(pinnedRow.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Classes.Contains("messagePinBadge"));
            var originalPinPosition = pinnedRowIcon.TranslatePoint(default, pinnedRow)!.Value;
            Assert.All(rows, row => Assert.True(MedalSlot(row).IsEffectivelyVisible));
            Assert.All(originalWidths, columnWidth => Assert.True(columnWidth >= 66 * scale));
            var noMedal = Assert.Single(rows.SelectMany(row => row.GetVisualDescendants().OfType<Border>()),
                border => border.Classes.Contains("danmuMedalPlaceholder") && border.IsEffectivelyVisible);
            Assert.Equal(Localization.Get("Panel.NoMedal"), Assert.IsType<TextBlock>(noMedal.Child).Text);

            settings.HideFanMedalName = true;
            await runtime.ApplySettingsAsync();
            await view.Model.RefreshAsync();
            Pump(window);

            Assert.True(pinnedRowIcon.IsEffectivelyVisible);
            Assert.Equal(originalPinPosition, pinnedRowIcon.TranslatePoint(default, pinnedRow)!.Value);
            foreach (var row in rows)
            {
                var slot = MedalSlot(row);
                var item = Assert.IsType<MessageItemViewModel>(row.DataContext);
                var isRoomMedal = item.Record.Id == withMedal.Id;
                var frame = Assert.Single(slot.GetVisualDescendants().OfType<Border>(), border => border.IsEffectivelyVisible);
                Assert.Contains(isRoomMedal ? "danmuMedalBadge" : "danmuMedalPlaceholder", frame.Classes);
                Assert.InRange(Math.Abs(slot.Bounds.Width - (20 * scale + 10)), 0, 1);
                var numeral = Assert.Single(frame.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible);
                Assert.Equal(isRoomMedal ? "120" : "0", numeral.Text);
                Assert.False(Assert.Single(numeral.TextLayout.TextLines).HasCollapsed);
                var center = numeral.TranslatePoint(new Point(numeral.Bounds.Width / 2, 0), slot)!.Value;
                Assert.InRange(Math.Abs(center.X - slot.Bounds.Width / 2), 0, 1);
                var badge = Assert.Single(slot.GetVisualDescendants().OfType<Border>(),
                    border => border.Classes.Contains("danmuMedalBadge"));
                Assert.False(ToolTip.GetServiceEnabled(badge));
                Assert.True(string.IsNullOrEmpty(ToolTip.GetTip(badge)?.ToString()));
            }

            settings.ShowFanMedals = false;
            await runtime.ApplySettingsAsync();
            await view.Model.RefreshAsync();
            Pump(window);

            Assert.Equal(originalItems, view.Model.Items);
            Assert.All(rows, row =>
            {
                Assert.Contains(row, view.GetVisualDescendants().OfType<MessageFeedRow>());
                Assert.False(MedalSlot(row).IsVisible);
                Assert.Equal(0, Layout(row).ColumnDefinitions[0].ActualWidth);
                var pin = Assert.Single(row.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Classes.Contains("messagePinBadge"));
                Assert.Equal(Assert.IsType<MessageItemViewModel>(row.DataContext).Record.IsPinned, pin.IsEffectivelyVisible);
                Assert.DoesNotContain(row.GetVisualDescendants().OfType<Border>(), border =>
                    (border.Classes.Contains("danmuMedalBadge") || border.Classes.Contains("danmuMedalPlaceholder")) &&
                    border.IsEffectivelyVisible);
            });
            var stored = (await runtime.Messages.GetByIdAsync(withMedal.Id))!;
            Assert.Equal(withMedal.MedalName, stored.MedalName);
            Assert.Equal(withMedal.MedalLevel, stored.MedalLevel);
            Assert.True(stored.IsPinned);

            await runtime.Messages.AppendAsync(withMedal with { Id = "new-medal-message", Content = "新弹幕" }, settings.Reading);
            await view.Model.RefreshAsync();
            Pump(window);
            var currentRows = view.GetVisualDescendants().OfType<MessageFeedRow>().ToArray();
            Assert.Equal(4, currentRows.Length);
            Assert.All(currentRows, row => Assert.False(MedalSlot(row).IsVisible));

            settings.ShowFanMedals = true;
            await runtime.ApplySettingsAsync();
            await view.Model.RefreshAsync();
            Pump(window);

            Assert.All(currentRows, row => Assert.True(MedalSlot(row).IsEffectivelyVisible));
            Assert.All(currentRows, row => Assert.InRange(Math.Abs(MedalSlot(row).Bounds.Width - (20 * scale + 10)), 0, 1));

            settings.HideFanMedalName = false;
            await runtime.ApplySettingsAsync();
            await view.Model.RefreshAsync();
            Pump(window);

            Assert.Equal(originalWidths, rows.Select(row => Layout(row).ColumnDefinitions[0].ActualWidth));
            var restoredForeignRow = Assert.Single(currentRows, row =>
                Assert.IsType<MessageItemViewModel>(row.DataContext).Record.Id == foreignMedal.Id);
            var restoredBadge = Assert.Single(MedalSlot(restoredForeignRow).GetVisualDescendants().OfType<Border>(),
                border => border.IsEffectivelyVisible);
            Assert.Equal("外房牌 35", ToolTip.GetTip(restoredBadge));
            Assert.True(ToolTip.GetServiceEnabled(restoredBadge));
            Assert.Equal(Localization.Get("Panel.NoMedal"), Assert.IsType<TextBlock>(noMedal.Child).Text);
        }
        finally
        {
            view.Model.Dispose();
            window.Close();
        }
    }

    private static Grid MedalSlot(MessageFeedRow row)
    {
        return Assert.Single(row.GetVisualDescendants().OfType<Grid>(),
            grid => grid.Classes.Contains("danmuMedalSlot"));
    }

    private static Grid Layout(MessageFeedRow row)
    {
        return Assert.Single(row.GetVisualDescendants().OfType<Grid>(),
            grid => grid.Classes.Contains("danmuFeedLayout") && grid.IsEffectivelyVisible);
    }

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
