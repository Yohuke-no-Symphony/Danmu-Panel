using Xunit;
using Yohuke.DanmuPanel.Models.Messages;
using Yohuke.DanmuPanel.ViewModels;

namespace Yohuke.DanmuPanel.Tests.Messages;

public sealed class DanmuFoldingProjectorTests
{
    [Fact]
    public void UsesAnInclusiveWindowFromTheFirstMessageAndGroupsAcrossInterveningMessages()
    {
        var records = new[]
        {
            Danmu("好", 0),
            Danmu("问题", 1),
            Danmu("好", 2) with { UserUid = 2 },
            Danmu("礼物", 3) with { Kind = MessageKind.Gift },
            Danmu("好", 5) with { ReplyUid = 2, ReplyUserName = "观众" },
            Danmu("好", 5.001),
            Danmu("好", 9),
            Danmu("好", 10),
            Danmu("够了", 11),
            Danmu("够了", 12)
        };

        var groups = DanmuFoldingProjector.FindGroups(records, new(), CancellationToken.None);

        Assert.Collection(groups, first => Assert.Equal([0, 2, 4], first),
            second => Assert.Equal([5, 6, 7], second));
    }

    [Fact]
    public void RequiresMatchingOriginalTextAndEmoticonResources()
    {
        var firstEmoticon = new MessageEmoticon { Text = "[花]", Url = "https://example.test/flower-1.png" };
        var secondEmoticon = firstEmoticon with { Url = "https://example.test/flower-2.png" };
        var records = new[]
        {
            Danmu("好[花]", 0) with { Emoticons = [firstEmoticon] },
            Danmu("好[花]", 1) with { Emoticons = [secondEmoticon] },
            Danmu("好[花]", 2),
            Danmu("好[花] ", 3) with { Emoticons = [firstEmoticon] },
            Danmu("好[花]", 4) with { Emoticons = [firstEmoticon] },
            Danmu("好[花]", 5) with { Emoticons = [firstEmoticon], IsPinned = true },
            Danmu("好[花]", 5) with { Emoticons = [firstEmoticon] }
        };

        var group = Assert.Single(DanmuFoldingProjector.FindGroups(records, new(), CancellationToken.None));

        Assert.Equal([0, 4, 6], group);
    }

    [Fact]
    public void HonorsCustomThresholdsAndTheOffSwitch()
    {
        var records = new[] { Danmu("好", 0), Danmu("好", 2), Danmu("好", 3) };
        var settings = new DanmuFoldingSettings { WindowSeconds = 2, MinimumCount = 2 };

        Assert.Equal([0, 1], Assert.Single(DanmuFoldingProjector.FindGroups(records, settings, CancellationToken.None)));
        Assert.Empty(DanmuFoldingProjector.FindGroups(records, settings with { Enabled = false }, CancellationToken.None));
    }

    private static MessageRecord Danmu(string text, double seconds)
    {
        return new() { Kind = MessageKind.Danmu, Content = text, Time = DateTimeOffset.UnixEpoch.AddSeconds(seconds), UserUid = 1 };
    }
}
