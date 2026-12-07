using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Yohuke.DanmuPanel.Models.Messages;
using Yohuke.DanmuPanel.Models.Translation;
using Yohuke.DanmuPanel.Services;
using Yohuke.DanmuPanel.Tests.Messages;
using Yohuke.DanmuPanel.ViewModels;
using Yohuke.DanmuPanel.Views;
using Yohuke.DanmuPanel.Views.Components;
using Xunit;

namespace Yohuke.DanmuPanel.Tests.Integration;

/// <summary>通过真实消息行验证四类面板的文字缩放与显示对象复用。</summary>
public sealed class MessageTextScaleTests
{
    /// <summary>普通和紧凑消息均在原有行上同步缩放正文、身份、金额及注音，恢复原比例时不累积误差。</summary>
    [AvaloniaTheory]
    [InlineData(MessageKind.Danmu, false, PinyinLayoutMode.Ruby)]
    [InlineData(MessageKind.Danmu, true, PinyinLayoutMode.Ruby)]
    [InlineData(MessageKind.Danmu, false, PinyinLayoutMode.SeparateLine)]
    [InlineData(MessageKind.Danmu, true, PinyinLayoutMode.SeparateLine)]
    [InlineData(MessageKind.SuperChat, false, PinyinLayoutMode.Ruby)]
    [InlineData(MessageKind.SuperChat, true, PinyinLayoutMode.Ruby)]
    [InlineData(MessageKind.SuperChat, false, PinyinLayoutMode.SeparateLine)]
    [InlineData(MessageKind.SuperChat, true, PinyinLayoutMode.SeparateLine)]
    [InlineData(MessageKind.Gift, false, PinyinLayoutMode.Ruby)]
    [InlineData(MessageKind.Gift, true, PinyinLayoutMode.Ruby)]
    [InlineData(MessageKind.Guard, false, PinyinLayoutMode.Ruby)]
    [InlineData(MessageKind.Guard, true, PinyinLayoutMode.Ruby)]
    public async Task ExistingRowsScaleAllMessageTextAndRestoreTheOriginalSizes(MessageKind kind, bool compact,
        PinyinLayoutMode pinyinLayout)
    {
        using var directory = new MessageStoreTestDirectory();
        await using var runtime = new PanelRuntime(new(directory.Path), new());
        var settings = runtime.Configuration.Settings;
        Assert.Equal(1, settings.MessageTextScale);
        Assert.Equal(1, settings.PinyinTextScale);
        settings.CompactDanmuDisplay = compact;
        settings.CompactDanmuWrap = false;
        settings.CompactSuperChatWrap = false;
        settings.AutoScrollLongMessages = false;
        settings.ShowUserPinyin = true;
        settings.ShowGiftPinyin = true;
        settings.ShowDanmuPinyin = true;
        settings.ShowSuperChatPinyin = true;
        settings.PinyinLayout = pinyinLayout;
        var message = new MessageRecord
        {
            RoomTabId = "scale-room", RoomId = "123", Kind = kind, UserName = "中文观众",
            Content = "你好，世界", GiftName = "鲜花", GuardLevel = 3, Quantity = 2,
            TotalPrice = 30, UnitPrice = 15, MedalName = "粉丝牌", MedalLevel = 12, MedalGuardLevel = 2
        };
        await runtime.Messages.AppendAsync(message, settings.Reading);
        var errors = new List<Exception>();
        var view = new MessageFeedView(runtime, kind, errors.Add);
        var workbenchText = new TextBlock { Text = "工作区标题" };
        var host = new DockPanel { Children = { workbenchText, view } };
        DockPanel.SetDock(workbenchText, Avalonia.Controls.Dock.Top);
        var window = new Window { Width = 900, Height = 420, Content = host };
        try
        {
            await view.Model.SelectRoomAsync(new() { Id = "scale-room", RoomId = "123" });
            await view.Model.WaitForPresentationAsync();
            window.Show();
            Pump(window);
            var item = Assert.Single(view.Model.Items);
            var row = FindRow(view, message.Id);
            var name = FindName(row);
            var body = FindBody(row, compact);
            var nameAnnotations = item.NameAnnotations;
            var contentAnnotations = item.ContentPinyin;
            var workbenchFontSize = workbenchText.FontSize;
            Assert.Equal(message.UserName, name.ContentText);
            Assert.Equal(item.Detail, body.ContentText);
            Assert.True(row.Bounds.Height > 0);
            AssertScaledTypography(row, name, body, kind, compact, 1, 1);

            foreach (var (scale, pinyinScale) in new[] { (1.5, 1.0), (5.0, 1.0), (5.0, 2.0), (1.0, 1.0) })
            {
                settings.MessageTextScale = scale;
                settings.PinyinTextScale = pinyinScale;
                window.Width = scale == 5 ? 1800 : 900;
                await view.Model.RefreshAsync();
                await view.Model.WaitForPresentationAsync();
                Pump(window);

                Assert.Equal(scale, view.Model.MessageTextScale);
                Assert.Equal(pinyinScale, view.Model.PinyinTextScale);
                Assert.Same(item, Assert.Single(view.Model.Items));
                Assert.Same(row, FindRow(view, message.Id));
                Assert.Same(name, FindName(row));
                Assert.Same(body, FindBody(row, compact));
                Assert.Same(nameAnnotations, item.NameAnnotations);
                Assert.Same(contentAnnotations, item.ContentPinyin);
                Assert.Equal(workbenchFontSize, workbenchText.FontSize);
                AssertScaledTypography(row, name, body, kind, compact, scale, pinyinScale);
                if (scale == 1.5 && pinyinLayout == PinyinLayoutMode.Ruby)
                {
                    CaptureScaledPanel(window, kind, compact);
                }
            }
            Assert.Empty(errors);
        }
        finally
        {
            view.Model.Dispose();
            window.Close();
        }
    }

    /// <summary>红包面板的状态与发送者支持最大文字倍率。</summary>
    [AvaloniaFact]
    public async Task RedPocketTextUsesMaximumPanelScale()
    {
        using var directory = new MessageStoreTestDirectory();
        await using var runtime = new PanelRuntime(new(directory.Path), new());
        var settings = runtime.Configuration.Settings;
        settings.MessageTextScale = 5;
        settings.PinyinTextScale = 2;
        settings.ShowUserPinyin = true;
        settings.CompactDanmuDisplay = false;
        var message = new MessageRecord
        {
            RoomTabId = "scale-room", RoomId = "123", Kind = MessageKind.RedPocket, UserName = "中文观众"
        };
        await runtime.Messages.AppendAsync(message, settings.Reading);
        var view = new MessageFeedView(runtime, MessageKind.RedPocket, exception => Assert.Fail(exception.ToString()));
        var window = new Window { Width = 900, Height = 420, Content = view };
        try
        {
            await view.Model.SelectRoomAsync(new() { Id = "scale-room", RoomId = "123" });
            await view.Model.WaitForPresentationAsync();
            window.Show();
            Pump(window);
            var row = FindRow(view, message.Id);
            var name = FindName(row);
            var content = Assert.Single(row.GetVisualDescendants().OfType<RedPocketContentSurface>());
            var status = Assert.Single(content.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == Assert.Single(view.Model.Items).RedPocket!.Status);

            Assert.Equal(65, name.FontSize);
            AssertAnnotatedTextSize(name, 65, 100);
            Assert.Equal(65, status.FontSize);
        }
        finally
        {
            view.Model.Dispose();
            window.Close();
        }
    }

    private static void AssertScaledTypography(Button row, EmoticonTextBlock name, EmoticonTextBlock body,
        MessageKind kind, bool compact, double scale, double pinyinScale)
    {
        var bodySize = (compact ? 12 : 13) * scale;
        var pinyinSize = 10 * scale * pinyinScale;
        Assert.Equal(bodySize, name.FontSize);
        Assert.Equal(bodySize, body.FontSize);
        Assert.True(name.IsEffectivelyVisible);
        Assert.True(body.IsEffectivelyVisible);
        var metadata = Assert.Single(row.GetVisualDescendants().OfType<TextBlock>(),
            text => text.Classes.Contains("danmuFeedMeta") &&
                !text.GetVisualAncestors().OfType<MessageEventSummarySurface>().Any());
        Assert.Equal(11 * scale, metadata.FontSize);
        Assert.Equal(!compact, metadata.IsEffectivelyVisible);
        Assert.False(string.IsNullOrEmpty(metadata.Text));
        var medalText = row.GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.Classes.Contains("danmuMedalText")).ToArray();
        var medalSlots = row.GetVisualDescendants().OfType<Grid>()
            .Where(control => control.Classes.Contains("danmuMedalSlot")).ToArray();
        if (kind != MessageKind.Danmu)
        {
            Assert.Empty(medalText);
            Assert.Empty(medalSlots);
        }
        else
        {
            Assert.NotEmpty(medalText);
            Assert.All(medalText, text => Assert.Equal(11 * scale, text.FontSize));
            var medalLevel = Assert.Single(medalText, text => text.Classes.Contains("danmuMedalLevel"));
            Assert.Equal("12", medalLevel.Text);
            Assert.Equal(20 * scale, medalLevel.Width);
            var medalSlot = Assert.Single(medalSlots);
            Assert.Equal(66 * scale, medalSlot.Width);
            Assert.Equal(66 * scale, medalSlot.Bounds.Width);
        }
        AssertAnnotatedTextSize(name, bodySize, pinyinSize);
        Assert.Equal(pinyinSize, body.PinyinFontSize);
        if (kind == MessageKind.Guard)
        {
            Assert.Empty(body.GetVisualDescendants().OfType<PinyinRubySyllable>());
        }
        else
        {
            AssertAnnotatedTextSize(body, bodySize, pinyinSize);
        }
        if (kind == MessageKind.SuperChat)
        {
            var amount = Assert.Single(row.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Classes.Contains("scFeedPrice"));
            Assert.Equal("￥30", amount.Text);
            Assert.Equal(bodySize, amount.FontSize);
        }
        if (kind == MessageKind.Danmu)
        {
            var pin = Assert.Single(row.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Classes.Contains("messagePinBadge"));
            Assert.Equal(10 * scale, pin.FontSize);
            Assert.Equal(14 * scale, pin.Width);
            Assert.Equal(14 * scale, pin.Height);
        }
    }

    private static void AssertAnnotatedTextSize(EmoticonTextBlock owner, double bodySize, double pinyinSize)
    {
        Assert.Equal(pinyinSize, owner.PinyinFontSize);
        if (owner.PinyinLayout == PinyinLayoutMode.SeparateLine)
        {
            var presenter = Assert.Single(owner.GetVisualDescendants().OfType<PinyinSeparateLinePresenter>());
            Assert.Equal(bodySize, presenter.OriginalText.FontSize);
            Assert.Equal(pinyinSize, presenter.PronunciationText.FontSize);
            return;
        }
        var syllables = owner.GetVisualDescendants().OfType<PinyinRubySyllable>().ToArray();
        Assert.NotEmpty(syllables);
        Assert.All(syllables, syllable =>
        {
            Assert.Equal(bodySize, syllable.OriginalText.FontSize);
            Assert.Equal(pinyinSize, syllable.PronunciationText.FontSize);
        });
    }

    private static Button FindRow(MessageFeedView view, string id)
    {
        return Assert.Single(view.GetVisualDescendants().OfType<Button>(), button =>
            button.DataContext is MessageItemViewModel item && item.Record.Id == id);
    }

    private static EmoticonTextBlock FindName(Button row)
    {
        return Assert.Single(row.GetVisualDescendants().OfType<EmoticonTextBlock>(),
            control => control.Classes.Contains("danmuFeedUser") && control.IsEffectivelyVisible);
    }

    private static EmoticonTextBlock FindBody(Button row, bool compact)
    {
        if (compact)
        {
            var marquee = Assert.Single(row.GetVisualDescendants().OfType<HoverMarqueeTextBlock>(),
                control => control.Classes.Contains("originalText") && control.IsEffectivelyVisible);
            return Assert.Single(marquee.GetVisualDescendants().OfType<EmoticonTextBlock>());
        }
        return Assert.Single(row.GetVisualDescendants().OfType<EmoticonTextBlock>(),
            control => control.Classes.Contains("originalText") && control.IsEffectivelyVisible);
    }

    private static void CaptureScaledPanel(Window window, MessageKind kind, bool compact)
    {
        if (Environment.GetEnvironmentVariable("DANMUPANEL_PINYIN_SCREENSHOTS") is not { Length: > 0 } directory)
        {
            return;
        }
        Directory.CreateDirectory(directory);
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        var mode = compact ? "compact" : "normal";
        frame.Save(Path.Combine(directory, $"text-scale-{kind}-{mode}-150.png"));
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
