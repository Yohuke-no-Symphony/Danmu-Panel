using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Yohuke.DanmuPanel.I18n;
using Yohuke.DanmuPanel.Models.Messages;
using Yohuke.DanmuPanel.Models.State;
using Yohuke.DanmuPanel.Services;
using Yohuke.DanmuPanel.Tests.Messages;
using Yohuke.DanmuPanel.ViewModels;
using Yohuke.DanmuPanel.Views;
using Yohuke.DanmuPanel.Views.Components;

namespace Yohuke.DanmuPanel.Tests.Integration;

/// <summary>验证刷屏折叠在实时列表、历史窗口和消息明细中的行为。</summary>
public sealed class DanmuFoldingFeedTests
{
    private static readonly DateTimeOffset BASE_TIME = DateTimeOffset.FromUnixTimeSeconds(1800000000);
    private static readonly TimeSpan TEST_TIMEOUT = TimeSpan.FromSeconds(8);

    /// <summary>三条同文跨用户和独立事件成组，计数原地更新，回读历史产生相同投影。</summary>
    [AvaloniaFact]
    public async Task LiveFoldingAndReloadAgreeWithoutRebindingOnCountChanges()
    {
        using var directory = new MessageStoreTestDirectory();
        var settings = CreateSettings();
        settings.DanmuRegexFilter.Rules = [new() { Pattern = "^屏蔽", BlockDisplay = true }];
        await using var runtime = new PanelRuntime(new(directory.Path), new() { Settings = settings });
        var first = Message(1, 0);
        var between = Message(2, 500, "独立弹幕");
        var second = Message(3, 1000) with { UserUid = first.UserUid, UserName = "换了昵称" };
        var summary = Message(4, 1500, "醒目留言") with { Kind = MessageKind.SuperChat, UnitPrice = 30, Quantity = 1 };
        var third = Message(5, 5000) with { UserName = first.UserName };
        var fourth = Message(6, 5000);
        var late = Message(7, 5001);
        var hidden = Message(8, 2000, "屏蔽内容");
        await runtime.Messages.AppendBatchAsync([first, between, second, summary, hidden], settings.Reading);
        using var feed = new FeedViewModel(runtime, MessageKind.Danmu);
        await feed.SelectRoomAsync(new() { Id = "room" });
        var originals = feed.ScrollingItems.ToArray();
        Assert.Equal(new[] { first.Id, between.Id, second.Id, summary.Id }, originals.Select(item => item.Record.Id));
        Assert.Equal(originals, feed.ScrollingRows.OfType<MessageItemViewModel>());
        var payloadReads = runtime.Messages.PayloadRowsRead;

        await PublishAsync(runtime, third);
        await WaitUntilAsync(() => feed.ScrollingRows.OfType<FoldedDanmuRowViewModel>().Any());

        var group = Assert.IsType<FoldedDanmuRowViewModel>(feed.ScrollingRows[0]);
        Assert.Equal(3, group.Count);
        Assert.Equal(2, group.SenderCount);
        Assert.Equal(new[] { first.UserUid, third.UserUid }, group.AvatarSenders.Select(item => item.UserUid));
        Assert.Same(originals[0], group.Representative);
        Assert.Equal(new[] { first.Id, second.Id, third.Id }, group.Members.Select(item => item.Record.Id));
        Assert.Same(originals[1], feed.ScrollingRows[1]);
        Assert.Same(originals[3], feed.ScrollingRows[2]);
        Assert.True(originals[3].IsEventSummary);

        var rowChanges = new List<NotifyCollectionChangedAction>();
        feed.ScrollingRows.CollectionChanged += (_, args) => rowChanges.Add(args.Action);
        await PublishAsync(runtime, fourth);
        await WaitUntilAsync(() => group.Count == 4);

        Assert.Same(group, feed.ScrollingRows[0]);
        Assert.Empty(rowChanges);
        Assert.Equal(originals, feed.ScrollingItems.Take(originals.Length));
        Assert.Equal(new[] { first.Id, second.Id, third.Id, fourth.Id }, group.Members.Select(item => item.Record.Id));

        await PublishAsync(runtime, late);
        await WaitUntilAsync(() => feed.ScrollingRows.OfType<MessageItemViewModel>().Any(item => item.Record.Id == late.Id));

        Assert.Equal(payloadReads, runtime.Messages.PayloadRowsRead);
        Assert.Equal(4, group.Count);
        Assert.Equal(3, group.SenderCount);
        Assert.Equal(new[] { first.Id, between.Id, summary.Id, late.Id }, feed.ScrollingRows.Select(RowId));
        using var reloaded = new FeedViewModel(runtime, MessageKind.Danmu);
        await reloaded.SelectRoomAsync(new() { Id = "room" });
        var reloadedGroup = Assert.IsType<FoldedDanmuRowViewModel>(reloaded.ScrollingRows[0]);
        Assert.Equal(feed.ScrollingItems.Select(item => item.Record.Id), reloaded.ScrollingItems.Select(item => item.Record.Id));
        Assert.Equal(feed.ScrollingRows.Select(RowId), reloaded.ScrollingRows.Select(RowId));
        Assert.Equal(group.Members.Select(item => item.Record.Id), reloadedGroup.Members.Select(item => item.Record.Id));
        Assert.Equal(group.SenderCount, reloadedGroup.SenderCount);
    }

    /// <summary>实时窗口裁掉组首后沿用原汇总行，代表和成员随保留边界更新。</summary>
    [AvaloniaFact]
    public async Task TrimmingTheGroupStartRetainsTheSummaryAndRecalculatesTheWindow()
    {
        using var directory = new MessageStoreTestDirectory();
        var settings = CreateSettings();
        settings.MessageRetentionCount = 4;
        await using var runtime = new PanelRuntime(new(directory.Path), new() { Settings = settings });
        var first = Message(1, 0);
        var second = Message(2, 1000);
        var third = Message(3, 2000);
        var fourth = Message(4, 4000);
        var fifth = Message(5, 6000);
        var independent = Message(6, 6500, "独立弹幕");
        await runtime.Messages.AppendBatchAsync([first, second, third, fourth], settings.Reading);
        using var feed = new FeedViewModel(runtime, MessageKind.Danmu);
        await feed.SelectRoomAsync(new() { Id = "room" });
        var group = Assert.IsType<FoldedDanmuRowViewModel>(Assert.Single(feed.ScrollingRows));
        var originals = feed.ScrollingItems.ToArray();
        Assert.Same(originals[0], group.Representative);
        var payloadReads = runtime.Messages.PayloadRowsRead;

        await PublishAsync(runtime, fifth);
        await WaitUntilAsync(() => feed.ScrollingItems[^1].Record.Id == fifth.Id);

        Assert.True(feed.HasOlderHistory);
        Assert.Same(group, Assert.Single(feed.ScrollingRows));
        Assert.Same(originals[1], group.Representative);
        Assert.Equal(4, group.Count);
        Assert.Equal(new[] { second.Id, third.Id, fourth.Id, fifth.Id }, group.Members.Select(item => item.Record.Id));
        Assert.Equal(feed.ScrollingItems, group.Members);

        await PublishAsync(runtime, independent);
        await WaitUntilAsync(() => feed.ScrollingItems[^1].Record.Id == independent.Id);

        Assert.Same(group, feed.ScrollingRows[0]);
        Assert.Same(originals[2], group.Representative);
        Assert.Equal(3, group.Count);
        Assert.Equal(new[] { third.Id, fourth.Id, fifth.Id }, group.Members.Select(item => item.Record.Id));
        Assert.Same(feed.ScrollingItems[^1], feed.ScrollingRows[1]);
        Assert.Equal(payloadReads, runtime.Messages.PayloadRowsRead);
    }

    /// <summary>补入历史记录后在当前窗口找到完整分组，关闭设置会恢复原行和消息对象。</summary>
    [AvaloniaFact]
    public async Task OlderPageCompletesAGroupAndDisablingFoldingRestoresTheOriginalRows()
    {
        using var directory = new MessageStoreTestDirectory();
        var settings = CreateSettings();
        settings.MessageRetentionCount = 3;
        await using var runtime = new PanelRuntime(new(directory.Path), new() { Settings = settings });
        var first = Message(1, 0);
        var second = Message(2, 1000);
        var between = Message(3, 1500, "独立弹幕");
        var third = Message(4, 2000);
        await runtime.Messages.AppendBatchAsync([first, second, between, third], settings.Reading);
        using var feed = new FeedViewModel(runtime, MessageKind.Danmu);
        await feed.SelectRoomAsync(new() { Id = "room" });
        var recent = feed.ScrollingItems.ToArray();
        Assert.Equal(new[] { second.Id, between.Id, third.Id }, recent.Select(item => item.Record.Id));
        Assert.Equal(recent, feed.ScrollingRows.OfType<MessageItemViewModel>());

        await feed.LoadMoreAsync();

        var group = Assert.IsType<FoldedDanmuRowViewModel>(feed.ScrollingRows[0]);
        Assert.Equal(new[] { first.Id, second.Id, third.Id }, group.Members.Select(item => item.Record.Id));
        Assert.Equal(recent, feed.ScrollingItems.Skip(1));
        Assert.Same(recent[1], feed.ScrollingRows[1]);
        var originals = feed.ScrollingItems.ToArray();

        settings.DanmuFolding = settings.DanmuFolding with { Enabled = false };
        await runtime.ApplySettingsAsync();
        await WaitUntilAsync(() => feed.ScrollingRows.Count == originals.Length);

        Assert.Equal(originals, feed.ScrollingRows.OfType<MessageItemViewModel>());
        Assert.Equal(originals, feed.ScrollingItems);
    }

    /// <summary>明细呈现带拼音的身份，实时同步并支持原消息操作。</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DetailsUpdateInPlaceAndKeepOriginalMessageActions(bool hideMedalName)
    {
        using var directory = new MessageStoreTestDirectory();
        var first = Message(1, 0);
        var second = Message(2, 1000) with { ReplyUid = 50, ReplyUserName = "回复对象" };
        var third = Message(3, 2000);
        var fourth = Message(4, 3000);
        var fifth = Message(5, 4000);
        var settings = CreateSettings();
        settings.CompactDanmuDisplay = false;
        settings.ShowUserPinyin = true;
        settings.HideFanMedalName = hideMedalName;
        settings.SpecialAttention.Users.Add(new() { UserUid = fourth.UserUid, DisplayName = fourth.UserName });
        await using var runtime = new PanelRuntime(new(directory.Path), new() { Settings = settings });
        await runtime.Messages.AppendBatchAsync([first, second, third], settings.Reading);
        var errors = new List<Exception>();
        var view = new MessageFeedView(runtime, MessageKind.Danmu, errors.Add);
        var window = new Window { Width = 900, Height = 640, Content = view };
        try
        {
            await view.Model.SelectRoomAsync(new() { Id = "room" });
            await view.Model.WaitForPresentationAsync();
            window.Show();
            Pump(window);
            var row = Assert.Single(view.GetVisualDescendants().OfType<FoldedDanmuRow>());
            var group = Assert.IsType<FoldedDanmuRowViewModel>(row.DataContext);
            Assert.Contains(Localization.Format("Panel.FoldedDanmuCount", 3), AutomationProperties.GetName(row));
            row.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window);
            var details = Assert.IsType<FoldedDanmuDetailsPopup>(view.FoldedDetailsPopup);
            Assert.Same(group, details.Group);
            Assert.True(details.IsOpen);
            Assert.False(group.HasSpecialAttention);
            Assert.Equal(new[] { first.Id, second.Id, third.Id }, DetailIds(details));

            await PublishAsync(runtime, fourth);
            await WaitUntilAsync(() => details.List.ItemCount == 4);
            Pump(window);

            Assert.Same(details, view.FoldedDetailsPopup);
            Assert.True(details.IsOpen);
            Assert.True(group.HasSpecialAttention);
            Assert.Same(row, Assert.Single(view.GetVisualDescendants().OfType<FoldedDanmuRow>()));
            Assert.Contains(Localization.Format("Panel.FoldedDanmuCount", 4), AutomationProperties.GetName(row));
            Assert.Contains(Localization.Get("Panel.FoldedDanmuSpecialAttention"), AutomationProperties.GetName(row));
            Assert.Equal(new[] { first.Id, second.Id, third.Id, fourth.Id }, DetailIds(details));
            var original = FindDetailRow(details, second.Id);
            var originalItem = Assert.IsType<MessageItemViewModel>(original.DataContext);
            Assert.Same(view.Model.ScrollingItems[1], originalItem);
            Assert.Equal(second.ReplyUserName, originalItem.Record.ReplyUserName);
            var identity = Assert.IsType<MessageIdentitySurface>(original.Content);
            var avatar = Assert.Single(identity.GetVisualDescendants().OfType<UserAvatarView>());
            Assert.Equal(second.UserUid, avatar.UserUid);
            var name = Assert.Single(identity.GetVisualDescendants().OfType<EmoticonTextBlock>());
            Assert.Equal(second.UserName, name.ContentText);
            Assert.NotEmpty(name.Annotations!);
            Assert.DoesNotContain(identity.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Classes.Contains("danmuFeedMeta") && text.IsEffectivelyVisible);

            var menu = Assert.IsType<LocalizedContextMenu>(original.ContextMenu);
            menu.Open(original);
            var copy = Assert.Single(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, Localization.Get("Panel.CopyText")));
            copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump(window);

            var copyPopup = Assert.IsType<MessageCopyPopup>(view.CopyPopup);
            var copySurface = Assert.IsType<MessageCopySurface>(copyPopup.Content);
            Assert.Equal(second.Content, copySurface.FindControl<TextBox>("CopyOriginalText")!.Text);
            copyPopup.Hide();
            Pump(window);

            FindDetailRow(details, second.Id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntilAsync(() => view.Model.PinnedItems.Any(item => item.Record.Id == second.Id) && details.List.ItemCount == 3);
            Pump(window);

            Assert.True((await runtime.Messages.GetByIdAsync(second.Id))!.IsPinned);
            Assert.Same(details, view.FoldedDetailsPopup);
            Assert.Equal(new[] { first.Id, third.Id, fourth.Id }, DetailIds(details));

            FindDetailRow(details, third.Id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntilAsync(() => view.Model.PinnedItems.Count == 2 && view.FoldedDetailsPopup is null);
            Assert.False(details.IsOpen);
            Assert.Equal(new[] { first.Id, fourth.Id }, view.Model.ScrollingRows.Select(RowId));

            await PublishAsync(runtime, fifth);
            await WaitUntilAsync(() => view.Model.ScrollingRows.OfType<FoldedDanmuRowViewModel>().Any());
            Pump(window);
            Assert.Single(view.GetVisualDescendants().OfType<FoldedDanmuRow>()).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.NotNull(view.FoldedDetailsPopup);
            await view.Model.SelectRoomAsync(new() { Id = "other-room" });
            Pump(window);

            Assert.Null(view.FoldedDetailsPopup);
            Assert.Empty(view.Model.ScrollingRows);
            Assert.Empty(errors);
        }
        finally
        {
            view.CopyPopup?.Hide();
            view.FoldedDetailsPopup?.Hide();
            view.Model.Dispose();
            window.Close();
        }
    }

    /// <summary>展开的成员在等级模式中共用真实行的徽章、字号和房间归属，切换后保留身份控件。</summary>
    [AvaloniaFact]
    public async Task OpenDetailsSwitchBetweenIdentityAndRoomMedalLevel()
    {
        using var directory = new MessageStoreTestDirectory();
        var settings = CreateSettings();
        settings.MessageTextScale = 1.5;
        var roomMedals = new ControlledRoomMedalService();
        roomMedals.Cached["123"] = new(123, 0, 42, "本房牌");
        await using var runtime = new PanelRuntime(new(directory.Path), new() { Settings = settings }, roomMedals: roomMedals);
        var members = new[]
        {
            Message(1, 0) with { RoomId = "123", MedalName = "本房牌", MedalLevel = 120, MedalOwnerUid = 42 },
            Message(2, 1000) with { RoomId = "123", MedalName = "外房牌", MedalLevel = 35, MedalOwnerUid = 99 },
            Message(3, 2000) with { RoomId = "123" }
        };
        await runtime.Messages.AppendBatchAsync(members, settings.Reading);
        var view = new MessageFeedView(runtime, MessageKind.Danmu, exception => throw exception);
        var window = new Window { Width = 600, Height = 400, Content = view };
        try
        {
            await view.Model.SelectRoomAsync(new() { Id = "room", RoomId = "123", OwnerUid = "42" });
            window.Show();
            Pump(window);
            var folded = Assert.Single(view.GetVisualDescendants().OfType<FoldedDanmuRow>());
            folded.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await SettleAsync(window);
            var details = Assert.IsType<FoldedDanmuDetailsPopup>(view.FoldedDetailsPopup);
            var identities = members.Select(member =>
                Assert.IsType<MessageIdentitySurface>(FindDetailRow(details, member.Id).Content)).ToArray();
            Assert.All(identities, identity => Assert.Empty(identity.GetVisualDescendants().OfType<MessageMedalSurface>()));

            await ApplyModeAsync(true, true);
            var summarySlot = Assert.Single(folded.GetVisualDescendants().OfType<Grid>(), grid => grid.Classes.Contains("danmuMedalSlot"));
            Assert.Equal(40, summarySlot.Bounds.Width);
            for (var index = 0; index < identities.Length; index++)
            {
                var identity = identities[index];
                var medal = Assert.Single(identity.GetVisualDescendants().OfType<MessageMedalSurface>());
                var frame = Assert.Single(medal.GetVisualDescendants().OfType<Border>(), border => border.IsEffectivelyVisible);
                Assert.Contains(index == 0 ? "danmuMedalBadge" : "danmuMedalPlaceholder", frame.Classes);
                var level = Assert.Single(frame.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible);
                Assert.Equal(index == 0 ? "120" : "0", level.Text);
                Assert.Equal(summarySlot.Bounds.Width, medal.Bounds.Width);
                Assert.Equal(11 * settings.MessageTextScale, level.FontSize);
                var name = Assert.Single(identity.GetVisualDescendants().OfType<EmoticonTextBlock>());
                Assert.True(medal.TranslatePoint(new(medal.Bounds.Width, 0), identity)!.Value.X <= name.TranslatePoint(default, identity)!.Value.X);
                Assert.DoesNotContain(identity.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Classes.Contains("danmuFeedMeta") && text.IsEffectivelyVisible);
                Assert.Empty(identity.GetVisualDescendants().OfType<MessageBodyPanel>());
            }

            await ApplyModeAsync(false, true);
            Assert.All(identities, identity => Assert.Empty(identity.GetVisualDescendants().OfType<MessageMedalSurface>()));
            await ApplyModeAsync(true, false);
            Assert.All(identities, identity => Assert.Empty(identity.GetVisualDescendants().OfType<MessageMedalSurface>()));

            async Task ApplyModeAsync(bool show, bool hideName)
            {
                settings.ShowFanMedals = show;
                settings.HideFanMedalName = hideName;
                await runtime.ApplySettingsAsync();
                await view.Model.RefreshAsync();
                await SettleAsync(window);
                Assert.Same(details, view.FoldedDetailsPopup);
                Assert.True(details.IsOpen);
                Assert.Equal(identities, members.Select(member => FindDetailRow(details, member.Id).Content));
            }
        }
        finally
        {
            view.FoldedDetailsPopup?.Hide();
            view.Model.Dispose();
            window.Close();
        }
    }

    /// <summary>折叠行共享普通行分栏，窄化时只减少头像，人数和弹幕数保持独立。</summary>
    [AvaloniaFact]
    public async Task FoldedIdentityKeepsColumnAlignmentAndFitsTenAvatarsAtMost()
    {
        using var directory = new MessageStoreTestDirectory();
        var settings = CreateSettings();
        settings.ShowUserAvatars = true;
        await using var runtime = new PanelRuntime(new(directory.Path), new() { Settings = settings });
        var records = Enumerable.Range(1, 14).Select(index => Message(index, index * 100) with { UserUid = 0 }).ToArray();
        var secondFromFirst = Message(15, 1500) with { UserUid = 0, UserName = records[0].UserName };
        var independent = Message(16, 2000, "独立弹幕") with { UserUid = 0 };
        await runtime.Messages.AppendBatchAsync([.. records, secondFromFirst, independent], settings.Reading);
        var errors = new List<Exception>();
        var view = new MessageFeedView(runtime, MessageKind.Danmu, errors.Add);
        var window = new Window { Width = 720, Height = 400, Content = view };
        try
        {
            await view.Model.SelectRoomAsync(new() { Id = "room" });
            window.Show();
            await SettleAsync(window);

            var row = Assert.Single(view.GetVisualDescendants().OfType<FoldedDanmuRow>());
            var group = Assert.IsType<FoldedDanmuRowViewModel>(row.DataContext);
            Assert.Equal(records.Take(10).Select(record => record.Id), group.AvatarSenders.Select(item => item.Record.Id));
            Assert.All(row.GetVisualDescendants().OfType<UserAvatarView>(), avatar => Assert.Same(runtime.UserAvatars, avatar.AvatarService));
            var stack = Assert.Single(row.GetVisualDescendants().OfType<OverlappingAvatarPanel>());
            var avatars = VisibleAvatars(stack);
            Assert.Equal(10, avatars.Length);
            Assert.InRange(avatars[1].Bounds.Left, 1, avatars[0].Bounds.Right - 1);

            window.Width = 190;
            await SettleAsync(window);

            Assert.InRange(VisibleAvatars(stack).Length, 1, 9);
            var senderCount = row.FindControl<TextBlock>("FoldedSenderCount")!;
            Assert.Equal("(14)", senderCount.Text);
            var danmuCount = row.FindControl<TextBlock>("FoldedMessageCount")!;
            Assert.Equal("×15", danmuCount.Text);
            Assert.True(senderCount.Bounds.Width > 0 && danmuCount.Bounds.Width > 0);
            var separator = row.FindControl<Border>("FoldedColumnSeparator")!;
            var normalRow = Assert.Single(view.GetVisualDescendants().OfType<MessageFeedRow>());
            var splitter = Assert.Single(normalRow.GetVisualDescendants().OfType<MessageColumnSplitter>());
            var splitterCenter = splitter.TranslatePoint(new Point(splitter.Bounds.Width / 2, 0), view)!.Value.X;
            var separatorCenter = separator.TranslatePoint(new Point(separator.Bounds.Width / 2, 0), view)!.Value.X;
            Assert.InRange(Math.Abs(splitterCenter - separatorCenter), 0, 1);
            Assert.Empty(errors);
        }
        finally
        {
            view.Model.Dispose();
            window.Close();
        }
    }

    /// <summary>长明细铺满浮层，回看和跟随时保持滚动位置，可用 Escape 或点击外部关闭。</summary>
    [AvaloniaTheory]
    [InlineData(380, false)]
    [InlineData(920, true)]
    public async Task DetailsPreserveTheReadingAnchorAndResumeFollowing(int width, bool compact)
    {
        const int INITIAL_COUNT = 55;
        using var directory = new MessageStoreTestDirectory();
        var settings = CreateSettings();
        settings.CompactDanmuDisplay = compact;
        settings.AutoScrollLongMessages = false;
        await using var runtime = new PanelRuntime(new(directory.Path), new() { Settings = settings });
        var messages = Enumerable.Range(1, INITIAL_COUNT).Select(index => Message(index, index * 70)).ToArray();
        await runtime.Messages.AppendBatchAsync(messages, settings.Reading);
        var errors = new List<Exception>();
        var view = new MessageFeedView(runtime, MessageKind.Danmu, errors.Add);
        var window = new Window { Width = width, Height = 560, Content = view };
        try
        {
            await view.Model.SelectRoomAsync(new() { Id = "room" });
            window.Show();
            await SettleAsync(window);
            var foldedRow = Assert.Single(view.GetVisualDescendants().OfType<FoldedDanmuRow>());
            foldedRow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await SettleAsync(window);
            var details = Assert.IsType<FoldedDanmuDetailsPopup>(view.FoldedDetailsPopup);
            var list = details.List;
            var viewer = Assert.IsType<ScrollViewer>(list.Scroll);
            var surface = Assert.IsType<FoldedDanmuDetailsSurface>(details.Content);
            Assert.InRange(surface.Bounds.Width, 1, 200);
            Assert.Empty(surface.GetVisualAncestors().OfType<ScrollViewer>());

            window.Width -= 48;
            await SettleAsync(window);

            Assert.InRange(surface.Bounds.Width, 1, Math.Min(200, window.ClientSize.Width - 32));
            Assert.Equal(0, viewer.ScrollBarMaximum.X);
            Assert.Equal(surface.Bounds.Width, surface.ListHost.Bounds.Width);
            var presenter = Assert.Single(viewer.GetVisualDescendants().OfType<ScrollContentPresenter>(),
                control => control.TemplatedParent == viewer);
            Assert.True(viewer.ScrollBarMaximum.Y > viewer.Viewport.Height);
            Assert.InRange(list.GetRealizedContainers().Count(), 1, INITIAL_COUNT - 1);
            Assert.InRange(Math.Abs(viewer.ScrollBarMaximum.Y - viewer.Offset.Y), 0, 1);

            ScrollBy(presenter, -viewer.Viewport.Height * 1.4);
            await SettleAsync(window);
            Assert.True(viewer.ScrollBarMaximum.Y - viewer.Offset.Y > 10);
            var anchor = VisibleDetailRows(list, viewer).MinBy(row => row.Y);
            var duringReading = Message(INITIAL_COUNT + 1, 4000);

            await PublishAsync(runtime, duringReading);
            await WaitUntilAsync(() => list.ItemCount == INITIAL_COUNT + 1);
            await SettleAsync(window);

            var kept = VisibleDetailRows(list, viewer).MinBy(row => row.Y);
            Assert.Same(details, view.FoldedDetailsPopup);
            Assert.Same(anchor.Item, kept.Item);
            Assert.InRange(Math.Abs(anchor.Y - kept.Y), 0, 1);
            Assert.Equal(duringReading.Id, DetailIds(details).Last());

            ScrollBy(presenter, viewer.ScrollBarMaximum.Y - viewer.Offset.Y + 20);
            await SettleAsync(window);
            Assert.InRange(Math.Abs(viewer.ScrollBarMaximum.Y - viewer.Offset.Y), 0, 1);
            var atLatest = Message(INITIAL_COUNT + 2, 4100);

            await PublishAsync(runtime, atLatest);
            await WaitUntilAsync(() => list.ItemCount == INITIAL_COUNT + 2);
            await SettleAsync(window);

            Assert.InRange(Math.Abs(viewer.ScrollBarMaximum.Y - viewer.Offset.Y), 0, 1);
            Assert.Contains(VisibleDetailRows(list, viewer), row => row.Item.Record.Id == atLatest.Id);
            TopLevel.GetTopLevel(surface)!.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await SettleAsync(window);

            Assert.Null(view.FoldedDetailsPopup);
            Assert.False(details.IsOpen);

            foldedRow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await SettleAsync(window);

            var reopened = Assert.IsType<FoldedDanmuDetailsPopup>(view.FoldedDetailsPopup);
            Assert.True(reopened.IsOpen);
            var blank = new Point(window.ClientSize.Width - 8, window.ClientSize.Height - 8);
            window.MouseDown(blank, MouseButton.Left);
            window.MouseUp(blank, MouseButton.Left);
            await SettleAsync(window);

            Assert.Null(view.FoldedDetailsPopup);
            Assert.False(reopened.IsOpen);
            Assert.Empty(errors);
        }
        finally
        {
            view.FoldedDetailsPopup?.Hide();
            view.Model.Dispose();
            window.Close();
        }
    }

    private static Control[] VisibleAvatars(OverlappingAvatarPanel panel)
    {
        return panel.Children.Where(child => child.Bounds.Width > 0 && child.Bounds.Right <= panel.Bounds.Width).ToArray();
    }

    private static IEnumerable<(MessageItemViewModel Item, double Y)> VisibleDetailRows(ListBox list, ScrollViewer viewer)
    {
        foreach (var container in list.GetRealizedContainers())
        {
            if (container.IsEffectivelyVisible && list.ItemFromContainer(container) is MessageItemViewModel item &&
                container.TranslatePoint(default, viewer) is { } position && position.Y + container.Bounds.Height > 1 &&
                position.Y < viewer.Viewport.Height - 1)
            {
                yield return (item, position.Y);
            }
        }
    }

    private static void ScrollBy(ScrollContentPresenter presenter, double delta)
    {
        var gesture = ScrollGestureEventArgs.GetNextFreeId();
        presenter.RaiseEvent(new ScrollGestureEventArgs(gesture, new(0, delta)));
        presenter.RaiseEvent(new ScrollGestureEndedEventArgs(gesture));
    }

    private static async Task SettleAsync(Window window)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            Pump(window);
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
        }
    }

    private static PanelSettings CreateSettings()
    {
        var settings = new PanelSettings
        {
            ShowUserAvatars = false,
            ShowUserPinyin = false,
            ShowDanmuPinyin = false
        };
        settings.Translation.Enabled = false;
        return settings;
    }

    private static MessageRecord Message(int id, int milliseconds, string content = "同文弹幕")
    {
        return new()
        {
            Id = $"danmu-{id}", RoomTabId = "room", Kind = MessageKind.Danmu,
            UserUid = id, UserName = $"观众 {id}", Content = content, Time = BASE_TIME.AddMilliseconds(milliseconds)
        };
    }

    private static async Task PublishAsync(PanelRuntime runtime, MessageRecord message)
    {
        var commit = await runtime.Messages.AppendAsync(message, runtime.Configuration.Settings.Reading);
        runtime.PublishCommittedMessage(Assert.IsType<MessageRecord>(commit.Record));
    }

    private static string RowId(FeedRowViewModel row)
    {
        return row is FoldedDanmuRowViewModel group ? group.Representative.Record.Id : Assert.IsType<MessageItemViewModel>(row).Record.Id;
    }

    private static IEnumerable<string> DetailIds(FoldedDanmuDetailsPopup details)
    {
        return details.List.Items.Cast<MessageItemViewModel>().Select(item => item.Record.Id);
    }

    private static MessageFeedRow FindDetailRow(FoldedDanmuDetailsPopup details, string id)
    {
        return Assert.Single(details.List.GetVisualDescendants().OfType<MessageFeedRow>(),
            row => row.DataContext is MessageItemViewModel item && item.Record.Id == id);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TEST_TIMEOUT);
        while (!condition())
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
