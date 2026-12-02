using System.Net;
using System.Web;
using Yohuke.DanmuPanel.Models.Workspace;
using Yohuke.DanmuPanel.Services;
using Yohuke.DanmuPanel.Tests.Messages;
using Xunit;

namespace Yohuke.DanmuPanel.Tests.Workspace;

/// <summary>验证房间资料的公开查询、归属校验、离线读取和共享请求。</summary>
public sealed class RoomMedalServiceTests
{
    private const string ROOM = """
        {"code":0,"data":{"room_info":{"room_id":9001,"short_id":12,"uid":610},
        "anchor_info":{"medal_info":{"medal_name":"本房粉丝牌"}}}}
        """;

    /// <summary>同房请求合并，一个等候者取消后其他请求仍能完成；重启后按真实或短房号离线读取。</summary>
    [Fact]
    public async Task SharedLookupPersistsBothNumbersAndSurvivesOneCancelledWaiter()
    {
        using var directory = new MessageStoreTestDirectory();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        using var http = CreateClient(async (requested, token) =>
        {
            Assert.Equal("12", requested);
            Interlocked.Increment(ref calls);
            started.SetResult();
            await release.Task.WaitAsync(token);
            return ROOM;
        });
        var expected = new RoomMedalInfo(9001, 12, 610, "本房粉丝牌");
        await using (var service = new RoomMedalService(directory.Path, http))
        {
            using var cancelled = new CancellationTokenSource();
            var first = service.RefreshAsync("12", cancelled.Token);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var second = service.RefreshAsync("0012");
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            release.SetResult();
            Assert.Equal(expected, await second);
            Assert.Equal(expected, await service.RefreshAsync("9001"));
            Assert.Equal(1, calls);
        }

        using var offline = CreateClient((_, _) => throw new HttpRequestException("offline"));
        await using var reopened = new RoomMedalService(directory.Path, offline);
        Assert.Equal(expected, reopened.GetCached("12"));
        Assert.Equal(expected, reopened.GetCached("9001"));
        Assert.Equal(expected, await reopened.RefreshAsync("12"));
        Assert.Null(reopened.GetCached("611"));
    }

    /// <summary>错误房间和缺失勋章字段不会覆盖可用资料，后续成功返回的新牌名重新持久化。</summary>
    [Fact]
    public async Task WrongRoomAndIncompleteResponsesPreserveLastVerifiedProfile()
    {
        using var directory = new MessageStoreTestDirectory();
        var clock = new UserAvatarTestTimeProvider();
        var response = ROOM;
        var requests = 0;
        using var http = CreateClient((_, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(response);
        });
        await using var service = new RoomMedalService(directory.Path, http, clock);
        Assert.Null(await service.RefreshAsync("80"));
        Assert.Null(service.GetCached("9001"));
        var original = Assert.IsType<RoomMedalInfo>(await service.RefreshAsync("9001"));

        clock.Advance(TimeSpan.FromDays(1));
        response = """{"code":0,"data":{"room_info":{"room_id":9100,"uid":611},"anchor_info":{"medal_info":{"medal_name":"外房"}}}}""";
        Assert.Equal(original, await service.RefreshAsync("12"));
        Assert.Null(service.GetCached("9100"));
        Assert.Equal(original, await service.RefreshAsync("9001"));
        Assert.Equal(3, requests);

        clock.Advance(TimeSpan.FromMinutes(1));
        response = """{"code":0,"data":{"room_info":{"room_id":9001,"short_id":12,"uid":610},"anchor_info":{}}}""";
        Assert.Equal(original, await service.RefreshAsync("9001"));

        clock.Advance(TimeSpan.FromMinutes(1));
        response = ROOM.Replace("本房粉丝牌", "新牌名", StringComparison.Ordinal);
        var changed = original with { MedalName = "新牌名" };
        Assert.Equal(changed, await service.RefreshAsync("12"));
        Assert.Equal(changed, service.GetCached("9001"));
        await using var reopened = new RoomMedalService(directory.Path, http);
        Assert.Equal(changed, reopened.GetCached("12"));
    }

    /// <summary>缺少牌名时仍可确认主播 UID，显式空名清除旧名，主播更换后不沿用以前的牌名。</summary>
    [Theory]
    [InlineData("")]
    [InlineData("\"medal_info\":{}")]
    public async Task PartialRoomRetainsVerifiedOwnerAndOnlyInheritsThatOwnersName(string medalField)
    {
        using var directory = new MessageStoreTestDirectory();
        var clock = new UserAvatarTestTimeProvider();
        var partial = ROOM.Replace("\"medal_info\":{\"medal_name\":\"本房粉丝牌\"}", medalField, StringComparison.Ordinal);
        var response = partial;
        using var http = CreateClient((_, _) => Task.FromResult(response));
        await using var service = new RoomMedalService(directory.Path, http, clock);
        var unnamed = new RoomMedalInfo(9001, 12, 610, "");
        Assert.Equal(unnamed, await service.RefreshAsync("12"));
        Assert.Equal(unnamed, service.GetCached("9001"));

        clock.Advance(TimeSpan.FromMinutes(1));
        response = ROOM;
        Assert.Equal(unnamed with { MedalName = "本房粉丝牌" }, await service.RefreshAsync("9001"));

        clock.Advance(TimeSpan.FromDays(1));
        response = ROOM.Replace("本房粉丝牌", "", StringComparison.Ordinal);
        Assert.Equal(unnamed, await service.RefreshAsync("12"));

        clock.Advance(TimeSpan.FromDays(1));
        response = ROOM;
        await service.RefreshAsync("9001");
        clock.Advance(TimeSpan.FromDays(1));
        response = partial.Replace("\"uid\":610", "\"uid\":711", StringComparison.Ordinal);
        Assert.Equal(unnamed with { OwnerUid = 711 }, await service.RefreshAsync("12"));
    }

    /// <summary>销毁服务会取消正在进行的实际请求并拒绝后续刷新。</summary>
    [Fact]
    public async Task DisposalCancelsPendingWork()
    {
        using var directory = new MessageStoreTestDirectory();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = CreateClient(async (_, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return ROOM;
        });
        await using var service = new RoomMedalService(directory.Path, http);
        var refresh = service.RefreshAsync("12");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await service.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => service.RefreshAsync("12"));
    }

    private static HttpClient CreateClient(Func<string, CancellationToken, Task<string>> roomResponse)
    {
        return new(new AvatarHttpHandler(async (request, token) =>
        {
            Assert.False(request.Headers.Contains("Cookie"));
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/x/web-interface/nav")
            {
                return Json("""{"code":0,"data":{"wbi_img":{"img_url":"https://example.org/image.png","sub_url":"https://example.org/sub.png"}}}""");
            }
            Assert.Equal("/xlive/web-room/v1/index/getInfoByRoom", uri.AbsolutePath);
            var roomId = HttpUtility.ParseQueryString(uri.Query)["room_id"];
            return Json(await roomResponse(Assert.IsType<string>(roomId), token));
        }));
    }

    private static HttpResponseMessage Json(string json)
    {
        return new(HttpStatusCode.OK) { Content = new StringContent(json) };
    }
}
