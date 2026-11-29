using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Yohuke.DanmuPanel.I18n;
using Yohuke.DanmuPanel.Models.Messages;
using Yohuke.DanmuPanel.Services;
using Yohuke.DanmuPanel.Tests.Messages;
using Yohuke.DanmuPanel.Views.Settings;
using Xunit;

namespace Yohuke.DanmuPanel.Tests.Settings;

/// <summary>验证刷屏折叠的缺省值、配置恢复和阅读页草稿。</summary>
public sealed class DanmuFoldingSettingsTests
{
    /// <summary>新配置和缺少折叠字段的旧配置使用相同默认值。</summary>
    [Fact]
    public void NewAndLegacyConfigurationsDefaultToFolding()
    {
        using var directory = new MessageStoreTestDirectory();
        var store = new ConfigurationService(directory.Path);
        var expected = new DanmuFoldingSettings { Enabled = true, WindowSeconds = 5, MinimumCount = 3 };
        Assert.Equal(expected, store.Load().Settings.DanmuFolding);

        File.WriteAllText(Path.Combine(directory.Path, "settings.json"), """{"Language":"ja-JP"}""");

        var settings = store.Load().Settings;
        Assert.Equal(expected, settings.DanmuFolding);
        Assert.Equal("ja-JP", settings.Language);
    }

    /// <summary>本地设置中的非法折叠字段按现有规则恢复备份。</summary>
    [Theory]
    [InlineData("null")]
    [InlineData("""{"WindowSeconds":0}""")]
    [InlineData("""{"MinimumCount":1}""")]
    public async Task InvalidLocalSettingsRestoreBackup(string value)
    {
        using var directory = new MessageStoreTestDirectory();
        var store = new ConfigurationService(directory.Path);
        var expected = new DanmuFoldingSettings { Enabled = false, WindowSeconds = 18, MinimumCount = 9 };
        await store.SaveAsync(new() { Settings = new() { DanmuFolding = expected } });
        await store.SaveAsync(new());
        File.WriteAllText(Path.Combine(directory.Path, "settings.json"), $$"""{"DanmuFolding":{{value}}}""");

        Assert.Equal(expected, store.Load().Settings.DanmuFolding);
        Assert.Single(Directory.GetFiles(Path.Combine(directory.Path, "Corrupt")));
    }

    /// <summary>阅读页保存前仅更新草稿，保存后设置及时生效并可从磁盘重载。</summary>
    [AvaloniaFact]
    public async Task ReadingControlsApplyFoldingOnlyAfterSaving()
    {
        using var directory = new MessageStoreTestDirectory();
        await using var runtime = new PanelRuntime(new(directory.Path), new());
        var view = new SettingsView(runtime, new TextBlock());
        var window = new Window { Content = view, Width = 1020, Height = 900 };
        try
        {
            window.Show();
            SelectReading(view);
            var checkBox = Find<CheckBox>(view, "DanmuFoldingCheckBox");
            var seconds = Find<NumericUpDown>(view, "DanmuFoldingWindowInput");
            var count = Find<NumericUpDown>(view, "DanmuFoldingCountInput");
            Assert.True(checkBox.IsChecked);
            Assert.Equal(5m, seconds.Value);
            Assert.Equal(3m, count.Value);

            checkBox.IsChecked = false;
            seconds.Value = 12;
            count.Value = 2;

            Assert.Equal(new DanmuFoldingSettings(), runtime.Configuration.Settings.DanmuFolding);
            Assert.True(await view.SaveAsync());
            var expected = new DanmuFoldingSettings { Enabled = false, WindowSeconds = 12, MinimumCount = 2 };
            Assert.Equal(expected, runtime.Configuration.Settings.DanmuFolding);
            Assert.Equal(expected, runtime.ConfigurationStore.Load().Settings.DanmuFolding);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>空值及小数不能保存，并提示对应字段。</summary>
    [AvaloniaTheory]
    [InlineData("DanmuFoldingWindowInput", null, "Settings.InvalidDanmuFoldingWindow")]
    [InlineData("DanmuFoldingWindowInput", 2.5, "Settings.InvalidDanmuFoldingWindow")]
    [InlineData("DanmuFoldingCountInput", null, "Settings.InvalidDanmuFoldingCount")]
    [InlineData("DanmuFoldingCountInput", 4.5, "Settings.InvalidDanmuFoldingCount")]
    public async Task InvalidDraftDoesNotPublishSettings(string controlName, double? value, string statusKey)
    {
        using var directory = new MessageStoreTestDirectory();
        await using var runtime = new PanelRuntime(new(directory.Path), new());
        var view = new SettingsView(runtime, new TextBlock());
        var window = new Window { Content = view, Width = 1020, Height = 900 };
        try
        {
            window.Show();
            SelectReading(view);
            Find<NumericUpDown>(view, controlName).Value = (decimal?)value;

            Assert.False(await view.SaveAsync());
            Assert.Equal(Localization.Get(statusKey), view.Model.Status);
            Assert.Equal(new DanmuFoldingSettings(), runtime.Configuration.Settings.DanmuFolding);
            Assert.False(File.Exists(Path.Combine(directory.Path, "settings.json")));
        }
        finally
        {
            window.Close();
        }
    }

    private static void SelectReading(SettingsView view)
    {
        Find<Button>(view, "SettingsSectionReading").ExecuteBoundCommand();
        Dispatcher.UIThread.RunJobs();
    }

    private static T Find<T>(SettingsView view, string name) where T : Control
    {
        return view.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);
    }
}
