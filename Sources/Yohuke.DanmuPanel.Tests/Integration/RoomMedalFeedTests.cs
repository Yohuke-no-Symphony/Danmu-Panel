using Avalonia.Headless.XUnit;
using Xunit;
using Yohuke.DanmuPanel.Models.Messages;
using Yohuke.DanmuPanel.Models.State;
using Yohuke.DanmuPanel.Models.Workspace;
using Yohuke.DanmuPanel.Services;
using Yohuke.DanmuPanel.Services.Translation;
using Yohuke.DanmuPanel.Tests.Messages;
using Yohuke.DanmuPanel.ViewModels;

namespace Yohuke.DanmuPanel.Tests.Integration;

/// <summary>验证本房粉丝牌等级的归属、旧记录回退及资料异步更新。</summary>
public sealed class RoomMedalFeedTests
{
    /// <summary>所属主播优先，只有缺少归属的消息才按完整牌名匹配。</summary>
    [Theory]
    [InlineData(42, "曾用名", 25, 25)]
    [InlineData(73, "本房完整牌", 25, 0)]
    [InlineData(0, "本房完整牌", 25, 25)]
    [InlineData(0, "本房完", 25, 0)]
    [InlineData(0, "本房完整牌二", 25, 0)]
    [InlineData(0, "", 0, 0)]
    public void LevelAndBadgeUseVerifiedRoomIdentity(long ownerUid, string name, int level, int expected)
    {
        var settings = new PanelSettings { HideFanMedalName = true };
        var display = MessageDisplaySettings.Capture(settings, roomMedal: new(123, 0, 42, "本房完整牌"));
        var record = new MessageRecord
        {
            Kind = MessageKind.Danmu, RoomId = "123", MedalOwnerUid = ownerUid, MedalName = name,
            MedalLevel = level, MedalGuardLevel = level > 0 ? 3 : 0
        };
        var row = MessageItemViewModel.Create(record, display, new PinyinService());

        Assert.Equal(expected, row.MedalLevel);
        Assert.Equal(expected > 0, row.HasMedal);
        Assert.Equal(expected > 0, row.HasGuardMedal);
        Assert.Empty(row.MedalName);
        Assert.Empty(row.Medal);

        settings.HideFanMedalName = false;
        row.Update(record, settings);
        Assert.Equal(level, row.MedalLevel);
        Assert.Equal(level > 0, row.HasMedal);
        Assert.Equal(name, row.Record.MedalName);
    }

    /// <summary>默认显示无需房间查询，资料暂缺后再次刷新能原位显示本房等级。</summary>
    [AvaloniaFact]
    public async Task FailedLookupCanRecoverOnTheNextRoomRefresh()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var directory = new MessageStoreTestDirectory();
        var service = new ControlledRoomMedalService();
        await using var runtime = new PanelRuntime(new(directory.Path), new(), roomMedals: service);
        var settings = runtime.Configuration.Settings;
        var room = new RoomTabState { RoomId = "101" };
        var record = new MessageRecord
        {
            Kind = MessageKind.Danmu, RoomId = room.RoomId, RoomTabId = room.Id, MedalOwnerUid = 42,
            MedalName = "牌名", MedalLevel = 12
        };
        await runtime.Messages.AppendAsync(record, settings.Reading, cancellationToken: cancellationToken);
        using var model = new FeedViewModel(runtime, MessageKind.Danmu);
        await model.SelectRoomAsync(room, cancellationToken);
        var row = Assert.Single(model.Items);
        Assert.Equal(12, row.MedalLevel);
        Assert.Empty(service.Requests);

        settings.HideFanMedalName = true;
        await model.RefreshAsync();
        Assert.Equal(0, row.MedalLevel);
        Assert.Single(service.Requests);
        service.Cached[room.RoomId] = new(101, 0, 42, "牌名");
        await model.RefreshAsync();
        Assert.Same(row, Assert.Single(model.Items));
        Assert.Equal(12, row.MedalLevel);
    }

    /// <summary>房间资料异步修正当前旧记录，快速切房及后续实时消息使用同一房间资料。</summary>
    [AvaloniaFact]
    public async Task SelectedShortRoomUpdatesExistingAndLiveRowsWithoutAcceptingPreviousRoomResult()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var directory = new MessageStoreTestDirectory();
        var service = new ControlledRoomMedalService();
        var first = new RoomTabState { RoomId = "101" };
        var second = new RoomTabState { RoomId = "22", OwnerUid = "999" };
        service.Pending[first.RoomId] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Pending[second.RoomId] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Cached[second.RoomId] = new(202, 22, 42, "曾用名");
        await using var runtime = new PanelRuntime(new(directory.Path),
            new() { Settings = new() { HideFanMedalName = true } }, roomMedals: service);
        var legacy = new MessageRecord
        {
            Kind = MessageKind.Danmu, RoomTabId = second.Id, RoomId = second.RoomId, IsHistory = true,
            MedalName = "新牌名", MedalLevel = 25, Content = "已有弹幕"
        };
        await runtime.Messages.AppendAsync(legacy, runtime.Configuration.Settings.Reading, cancellationToken: cancellationToken);
        using var model = new FeedViewModel(runtime, MessageKind.Danmu);
        await model.SelectRoomAsync(first, cancellationToken);
        await model.SelectRoomAsync(second, cancellationToken);
        var existing = Assert.Single(model.Items);
        Assert.Equal(0, existing.MedalLevel);
        var corrected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        existing.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(existing.MedalLevel) && existing.MedalLevel == 25)
            {
                corrected.TrySetResult();
            }
        };

        service.Pending[second.RoomId].SetResult(new(202, 22, 42, "新牌名"));
        await corrected.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        service.Pending[first.RoomId].SetResult(new(101, 0, 999, "另一个房间"));
        await model.WaitForPresentationAsync().WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        await model.RefreshAsync();
        Assert.Same(existing, Assert.Single(model.Items));
        Assert.Equal(25, existing.MedalLevel);

        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.ScrollingItems.CollectionChanged += (_, _) =>
        {
            if (model.ScrollingItems.Count == 2)
            {
                arrived.TrySetResult();
            }
        };
        var live = legacy with
        {
            Id = "live", IsHistory = false, MedalOwnerUid = 999, MedalLevel = 30, Content = "实时弹幕",
            Time = legacy.Time.AddSeconds(1)
        };
        var persisted = await runtime.Messages.AppendReceivedBatchAsync([live], cancellationToken: cancellationToken);
        runtime.PublishCommittedMessage(Assert.IsType<MessageRecord>(Assert.Single(persisted).Record));
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        Assert.Equal(0, model.ScrollingItems.Single(item => item.Record.Id == live.Id).MedalLevel);
        Assert.Equal([first.RoomId, second.RoomId], service.Requests);
    }
}
