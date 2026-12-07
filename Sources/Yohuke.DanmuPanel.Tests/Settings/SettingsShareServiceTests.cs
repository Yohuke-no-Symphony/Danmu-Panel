using System.Text;
using System.Text.Json;
using Yohuke.DanmuPanel.Models.Messages;
using Yohuke.DanmuPanel.Models.Settings;
using Yohuke.DanmuPanel.Models.State;
using Yohuke.DanmuPanel.Models.Translation;
using Yohuke.DanmuPanel.Services;
using Yohuke.DanmuPanel.Services.Settings;
using Yohuke.DanmuPanel.Tests.Messages;
using Xunit;

namespace Yohuke.DanmuPanel.Tests.Settings;

/// <summary>验证设置分享格式、凭据保留和外部文件校验。</summary>
public sealed class SettingsShareServiceTests
{
    /// <summary>新版分享仅导出逐条规则结构和版本二，避免旧程序静默丢失独立开关。</summary>
    [Fact]
    public async Task ExportWritesVersionTwoAndOnlyPerRuleSettings()
    {
        var settings = CreateCompleteSettings("shared-key");
        await using var stream = new MemoryStream();

        await new SettingsShareService().ExportAsync(settings, stream);

        using var document = JsonDocument.Parse(stream.ToArray());
        Assert.Equal(2, document.RootElement.GetProperty("Version").GetInt32());
        var filter = document.RootElement.GetProperty("Settings").GetProperty("DanmuRegexFilter");
        Assert.Equal(new[] { "Rules" }, filter.EnumerateObject().Select(property => property.Name));
        var rules = filter.GetProperty("Rules");
        Assert.True(rules[0].GetProperty("BlockDisplay").GetBoolean());
        Assert.False(rules[0].GetProperty("BlockTranslation").GetBoolean());
        Assert.False(rules[1].GetProperty("BlockDisplay").GetBoolean());
        Assert.True(rules[1].GetProperty("BlockTranslation").GetBoolean());
    }

    /// <summary>版本一旧分享的全局开关逐条迁移，应用后规则对象仍相互独立。</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task LegacyPackageMigratesGlobalSwitchesToEachRule(bool blockDisplay, bool blockTranslation)
    {
        var json = JsonSerializer.Serialize(new
        {
            Format = SettingsSharePackage.FORMAT,
            Version = 1,
            Settings = new
            {
                DanmuRegexFilter = new
                {
                    Enabled = blockDisplay,
                    BlockTranslation = blockTranslation,
                    Patterns = new[] { "^广告", "机器人$" }
                }
            }
        });
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var sharing = new SettingsShareService();

        var imported = await sharing.ImportAsync(stream);
        var target = new PanelSettings();
        sharing.ApplyTo(target, imported);

        Assert.Equal(new[] { "^广告", "机器人$" }, target.DanmuRegexFilter.Rules.Select(rule => rule.Pattern));
        Assert.All(target.DanmuRegexFilter.Rules, rule =>
        {
            Assert.Equal(blockDisplay, rule.BlockDisplay);
            Assert.Equal(blockTranslation, rule.BlockTranslation);
        });
        Assert.NotSame(imported.DanmuRegexFilter.Rules[0], target.DanmuRegexFilter.Rules[0]);
        imported.DanmuRegexFilter.Rules[0].BlockDisplay = !blockDisplay;
        Assert.Equal(blockDisplay, target.DanmuRegexFilter.Rules[0].BlockDisplay);
    }

    /// <summary>本地缓存身份不导出，导入配置时也不能覆盖目标缓存身份。</summary>
    [Fact]
    public async Task TranslationCacheIdentityIsLocalAndSurvivesSettingsImport()
    {
        var source = CreateCompleteSettings("shared-key");
        source.Translation.CacheFingerprints.Add("zh-CN", "foreign-cache");
        var target = new PanelSettings();
        target.Translation.CacheFingerprints.Add("zh-CN", "local-cache");
        var service = new SettingsShareService();
        await using var stream = new MemoryStream();

        await service.ExportAsync(source, stream);

        using var document = JsonDocument.Parse(stream.ToArray());
        Assert.False(document.RootElement.GetProperty("Settings").GetProperty("Translation")
            .TryGetProperty(nameof(TranslationSettings.CacheFingerprints), out _));
        stream.Position = 0;
        var imported = await service.ImportAsync(stream);
        Assert.Empty(imported.Translation.CacheFingerprints);
        service.ApplyTo(target, imported);
        Assert.Equal("local-cache", target.Translation.CacheFingerprints["zh-CN"]);
        Assert.Equal("foreign-cache", source.Translation.CacheFingerprints["zh-CN"]);
    }

    /// <summary>全部可迁移设置和 API Key 完整往返，本地身份不进入文件。</summary>
    [Theory]
    [InlineData("")]
    [InlineData("  test-key-测试\n  ")]
    public async Task AllPortableSettingsRoundTripWithoutChangingSource(string apiKey)
    {
        var settings = CreateCompleteSettings(apiKey);
        var original = JsonSerializer.Serialize(settings);
        var service = new SettingsShareService();
        await using var stream = new MemoryStream();

        await service.ExportAsync(settings, stream);

        using var document = JsonDocument.Parse(stream.ToArray());
        Assert.Equal(new[] { "Format", "Version", "Settings" }, document.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal(SettingsSharePackage.FORMAT, document.RootElement.GetProperty("Format").GetString());
        Assert.Equal(SettingsSharePackage.CURRENT_VERSION, document.RootElement.GetProperty("Version").GetInt32());
        var exportedSettings = document.RootElement.GetProperty("Settings");
        Assert.False(exportedSettings.TryGetProperty(nameof(PanelSettings.DefaultAccountId), out _));
        Assert.False(exportedSettings.TryGetProperty(nameof(PanelSettings.SelectedWorkspaceId), out _));
        Assert.Equal(apiKey, exportedSettings.GetProperty("Translation").GetProperty("ApiKey").GetString());
        stream.Position = 0;
        var imported = await service.ImportAsync(stream);

        AssertPortableSettingsEqual(settings, imported);
        Assert.Null(imported.DefaultAccountId);
        Assert.Null(imported.SelectedWorkspaceId);
        Assert.Equal(original, JsonSerializer.Serialize(settings));
        Assert.True(stream.CanRead);
        Assert.True(stream.CanWrite);
    }

    /// <summary>应用配置可双向覆盖全部设置，同时保留现有全局设置对象和本地绑定。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplyToReplacesEveryPortableSettingAndRetainsLocalIdentity(bool applyDefaults)
    {
        var source = applyDefaults ? new PanelSettings() : CreateCompleteSettings("  shared-key-测试  ");
        source.DefaultAccountId = "foreign-account";
        source.SelectedWorkspaceId = "foreign-workspace";
        var target = applyDefaults ? CreateCompleteSettings("old-key") : new PanelSettings();
        target.DefaultAccountId = "target-account";
        target.SelectedWorkspaceId = "target-workspace";
        var configuration = new PanelConfiguration { Settings = target };
        var originalSource = JsonSerializer.Serialize(source);

        new SettingsShareService().ApplyTo(configuration.Settings, source);

        Assert.Same(target, configuration.Settings);
        AssertPortableSettingsEqual(source, target);
        Assert.Equal("target-account", target.DefaultAccountId);
        Assert.Equal("target-workspace", target.SelectedWorkspaceId);
        Assert.Equal(originalSource, JsonSerializer.Serialize(source));
    }

    /// <summary>应用后的配色、术语表和阅读选项与来源完全独立。</summary>
    [Fact]
    public void ApplyToOwnsDetachedNestedSettings()
    {
        var source = CreateCompleteSettings("shared-key");
        var target = new PanelSettings();

        new SettingsShareService().ApplyTo(target, source);

        Assert.NotSame(source.ColorScheme, target.ColorScheme);
        Assert.NotSame(source.ColorScheme.Overrides, target.ColorScheme.Overrides);
        Assert.NotSame(source.ColorScheme.SavedSchemes, target.ColorScheme.SavedSchemes);
        Assert.NotSame(source.ColorScheme.SavedSchemes[0], target.ColorScheme.SavedSchemes[0]);
        Assert.NotSame(source.ColorScheme.SavedSchemes[0].Colors, target.ColorScheme.SavedSchemes[0].Colors);
        Assert.NotSame(source.Translation, target.Translation);
        Assert.NotSame(source.Translation.Glossary, target.Translation.Glossary);
        Assert.NotSame(source.Translation.Glossary[0], target.Translation.Glossary[0]);
        Assert.NotSame(source.Reading, target.Reading);
        Assert.NotSame(source.MessageColumns, target.MessageColumns);
        Assert.NotSame(source.MessageColumns.Danmu, target.MessageColumns.Danmu);
        Assert.NotSame(source.MessageColumns.Gift, target.MessageColumns.Gift);
        Assert.NotSame(source.MessageColumns.Guard, target.MessageColumns.Guard);
        Assert.NotSame(source.DanmuRegexFilter, target.DanmuRegexFilter);
        Assert.NotSame(source.DanmuRegexFilter.Rules, target.DanmuRegexFilter.Rules);
        Assert.NotSame(source.DanmuRegexFilter.Rules[0], target.DanmuRegexFilter.Rules[0]);
        var applied = JsonSerializer.Serialize(target);

        source.ColorScheme.Overrides.Clear();
        source.ColorScheme.SavedSchemes[0].Colors.Clear();
        source.ColorScheme.SavedSchemes[0].Name = "changed";
        source.Translation.ApiKey = "changed-key";
        source.Translation.Glossary[0].Target = "changed";
        source.Translation.Glossary.Clear();
        source.DanmuRegexFilter.Rules[0].Pattern = "changed";
        source.DanmuRegexFilter.Rules[0].BlockDisplay = false;
        source.DanmuRegexFilter.Rules.Clear();
        source.MessageColumns.Danmu.RegularIdentityRatio = 0.7;
        source.MessageColumns.Gift.CompactIdentityRatio = 0.2;
        source.MessageColumns.Guard.RegularIdentityRatio = 0.5;

        Assert.Equal(applied, JsonSerializer.Serialize(target));
    }

    /// <summary>任一配置分组验证失败都不能部分覆盖目标设置或替换其子对象。</summary>
    [Theory]
    [InlineData("appearance")]
    [InlineData("colors")]
    [InlineData("reading")]
    [InlineData("messageColumns")]
    [InlineData("messageRetention")]
    [InlineData("danmuFolding")]
    [InlineData("danmuRegexFilter")]
    [InlineData("translation")]
    public void ApplyToRejectsInvalidSourceBeforeChangingTarget(string invalidSection)
    {
        var source = CreateCompleteSettings("shared-key");
        switch (invalidSection)
        {
            case "appearance":
                source.MessageTextScale = double.NaN;
                break;
            case "colors":
                source.ColorScheme.Overrides["AppPrimaryBrush"] = "invalid";
                break;
            case "reading":
                source.Reading = new() { GiftAutoPinMinimum = -1 };
                break;
            case "messageColumns":
                source.MessageColumns.Gift.CompactIdentityRatio = double.NaN;
                break;
            case "messageRetention":
                source.MessageRetentionCount = 0;
                break;
            case "danmuFolding":
                source.DanmuFolding = new() { MinimumCount = 1 };
                break;
            case "danmuRegexFilter":
                source.DanmuRegexFilter.Rules = [new() { Pattern = "[" }];
                break;
            case "translation":
                source.Translation.Glossary[0].Target = " ";
                break;
        }
        var target = new PanelSettings { DefaultAccountId = "local-account", SelectedWorkspaceId = "local-workspace" };
        var original = JsonSerializer.Serialize(target);
        var colors = target.ColorScheme;
        var reading = target.Reading;
        var translation = target.Translation;

        Assert.Throws<InvalidDataException>(() => new SettingsShareService().ApplyTo(target, source));

        Assert.Equal(original, JsonSerializer.Serialize(target));
        Assert.Same(colors, target.ColorScheme);
        Assert.Same(reading, target.Reading);
        Assert.Same(translation, target.Translation);
    }

    /// <summary>分享配置应用后，本地保存仍保留当前账号和工作区绑定及导入的 API Key。</summary>
    [Fact]
    public async Task AppliedSettingsKeepLocalBindingsInPersistentConfiguration()
    {
        using var directory = new MessageStoreTestDirectory();
        var store = new ConfigurationService(directory.Path);
        var configuration = new PanelConfiguration
        {
            Settings = new() { DefaultAccountId = "local-account", SelectedWorkspaceId = "local-workspace" }
        };
        var source = CreateCompleteSettings("  imported-key-测试  ");

        new SettingsShareService().ApplyTo(configuration.Settings, source);
        await store.SaveAsync(configuration);

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(directory.Path, "settings.json")));
        Assert.Equal("local-account", document.RootElement.GetProperty(nameof(PanelSettings.DefaultAccountId)).GetString());
        Assert.Equal("local-workspace", document.RootElement.GetProperty(nameof(PanelSettings.SelectedWorkspaceId)).GetString());
        var restored = store.Load().Settings;
        Assert.Equal("local-account", restored.DefaultAccountId);
        Assert.Equal("local-workspace", restored.SelectedWorkspaceId);
        Assert.Equal(source.Translation.ApiKey, restored.Translation.ApiKey);
        AssertPortableSettingsEqual(source, restored);
    }

    /// <summary>分享包拥有独立的配色和术语表，编辑分享包不会修改当前设置。</summary>
    [Fact]
    public void PackageOwnsDetachedCopiesOfNestedSettings()
    {
        var settings = new PanelSettings
        {
            ColorScheme = new()
            {
                Overrides = new() { ["AppPrimaryBrush"] = "#123456" },
                SavedSchemes = [new() { Name = "个人", Colors = new() { ["AppPrimaryBrush"] = "#123456" } }]
            },
            Translation = new() { Glossary = [new() { Source = "主播", Target = "streamer" }] }
        };
        var original = JsonSerializer.Serialize(settings);

        var package = new SettingsShareService().CreatePackage(settings);
        package.Settings.ColorScheme.Overrides["AppPrimaryBrush"] = "#654321";
        package.Settings.ColorScheme.SavedSchemes[0].Colors.Clear();
        package.Settings.Translation.Glossary[0].Target = "changed";

        Assert.Equal(original, JsonSerializer.Serialize(settings));
    }

    /// <summary>较少字段的有效文件使用当前默认值，并忽略非身份类的扩展字段。</summary>
    [Theory]
    [InlineData("{}", 1)]
    [InlineData("{}", 2)]
    [InlineData("{\"FutureOption\":true,\"DefaultAccountId\":\"foreign-account\",\"SelectedWorkspaceId\":\"foreign-workspace\"}", 1)]
    public async Task OmittedSettingsKeepDefaultsAndLocalBindingsAreIgnored(string settingsJson, int version)
    {
        await using var stream = OpenPackage(settingsJson, version);

        var imported = await new SettingsShareService().ImportAsync(stream);

        Assert.Equal(JsonSerializer.Serialize(new PanelSettings()), JsonSerializer.Serialize(imported));
    }

    /// <summary>错误类型、缺少身份字段、损坏内容及不支持的版本都不能变成默认设置导入。</summary>
    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"Version\":1,\"WorkspaceName\":\"Neo\",\"Rooms\":[]}")]
    [InlineData("{\"Version\":1,\"Settings\":{}}")]
    [InlineData("{\"Format\":\"Yohuke.DanmuPanel.Settings\",\"Settings\":{}}")]
    [InlineData("{\"Format\":\"Yohuke.DanmuPanel.Settings\",\"Version\":1}")]
    [InlineData("{\"Format\":\"other\",\"Version\":1,\"Settings\":{}}")]
    [InlineData("{\"Format\":null,\"Version\":1,\"Settings\":{}}")]
    [InlineData("{\"Format\":\"Yohuke.DanmuPanel.Settings\",\"Version\":0,\"Settings\":{}}")]
    [InlineData("{\"Format\":\"Yohuke.DanmuPanel.Settings\",\"Version\":3,\"Settings\":{}}")]
    [InlineData("{\"Format\":\"Yohuke.DanmuPanel.Settings\",\"Version\":\"1\",\"Settings\":{}}")]
    [InlineData("{\"Format\":\"Yohuke.DanmuPanel.Settings\",\"Version\":1,\"Settings\":[]}")]
    [InlineData("{\"Format\":\"Yohuke.DanmuPanel.Settings\",\"Version\":1,\"Settings\":null}")]
    public async Task InvalidPackagesAreRejected(string json)
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));

        await Assert.ThrowsAsync<InvalidDataException>(() => new SettingsShareService().ImportAsync(stream));
        Assert.True(stream.CanRead);
    }

    /// <summary>显式空对象、非法枚举及超出控件范围的数值在导入边界拒绝。</summary>
    [Theory]
    [InlineData("\"Language\":null")]
    [InlineData("\"Language\":\" \"")]
    [InlineData("\"Theme\":null")]
    [InlineData("\"Theme\":\"unknown\"")]
    [InlineData("\"ColorScheme\":null")]
    [InlineData("\"ColorScheme\":{\"Overrides\":null}")]
    [InlineData("\"ColorScheme\":{\"SavedSchemes\":null}")]
    [InlineData("\"ColorScheme\":{\"SavedSchemes\":[null]}")]
    [InlineData("\"ColorScheme\":{\"Overrides\":{\"AppPrimaryBrush\":\"broken\"}}")]
    [InlineData("\"ColorScheme\":{\"Overrides\":{\"UnknownBrush\":\"#123456\"}}")]
    [InlineData("\"ColorScheme\":{\"SelectedSchemeId\":\"missing\"}")]
    [InlineData("\"Translation\":null")]
    [InlineData("\"Translation\":{\"ApiKey\":null}")]
    [InlineData("\"Translation\":{\"BaseUrl\":null}")]
    [InlineData("\"Translation\":{\"Model\":null}")]
    [InlineData("\"Translation\":{\"TargetLanguage\":null}")]
    [InlineData("\"Translation\":{\"ExtraSystemPrompt\":null}")]
    [InlineData("\"Translation\":{\"Glossary\":null}")]
    [InlineData("\"Translation\":{\"Glossary\":[null]}")]
    [InlineData("\"Translation\":{\"Glossary\":[{}]}")]
    [InlineData("\"Translation\":{\"DisplayMode\":-1}")]
    [InlineData("\"Translation\":{\"BacklogMode\":100}")]
    [InlineData("\"Translation\":{\"CacheCapacity\":-1}")]
    [InlineData("\"Translation\":{\"CacheCapacity\":10001}")]
    [InlineData("\"Translation\":{\"CacheTtlMinutes\":0}")]
    [InlineData("\"Translation\":{\"CacheTtlMinutes\":43201}")]
    [InlineData("\"Reading\":null")]
    [InlineData("\"Reading\":{\"GiftReadResetPolicy\":3}")]
    [InlineData("\"Reading\":{\"GiftAutoPinMinimum\":-0.01}")]
    [InlineData("\"Reading\":{\"GiftAutoPinMinimum\":1000000001}")]
    [InlineData("\"MessageColumns\":null")]
    [InlineData("\"MessageColumns\":{\"Danmu\":null}")]
    [InlineData("\"MessageColumns\":{\"Gift\":null}")]
    [InlineData("\"MessageColumns\":{\"Guard\":null}")]
    [InlineData("\"MessageColumns\":{\"Danmu\":{\"RegularIdentityRatio\":0}}")]
    [InlineData("\"MessageColumns\":{\"Danmu\":{\"CompactIdentityRatio\":1}}")]
    [InlineData("\"MessageColumns\":{\"Gift\":{\"RegularIdentityRatio\":-0.1}}")]
    [InlineData("\"MessageColumns\":{\"Gift\":{\"CompactIdentityRatio\":1.1}}")]
    [InlineData("\"MessageColumns\":{\"Guard\":{\"RegularIdentityRatio\":0}}")]
    [InlineData("\"MessageColumns\":{\"Guard\":{\"CompactIdentityRatio\":1}}")]
    [InlineData("\"PinyinLayout\":2")]
    [InlineData("\"MessageTextScale\":0.49")]
    [InlineData("\"MessageTextScale\":5.01")]
    [InlineData("\"MessageTextScale\":\"1\"")]
    [InlineData("\"PinyinTextScale\":0.99")]
    [InlineData("\"PinyinTextScale\":2.01")]
    [InlineData("\"PinyinTextScale\":1e309")]
    [InlineData("\"PinyinTextScale\":\"1\"")]
    [InlineData("\"MessageRetentionCount\":0")]
    [InlineData("\"MessageRetentionCount\":-1")]
    [InlineData("\"MessageRetentionCount\":10001")]
    [InlineData("\"MessageRetentionCount\":1.5")]
    [InlineData("\"MessageRetentionCount\":null")]
    [InlineData("\"MessageRetentionCount\":\"300\"")]
    [InlineData("\"DanmuFolding\":null")]
    [InlineData("\"DanmuFolding\":{\"WindowSeconds\":0}")]
    [InlineData("\"DanmuFolding\":{\"WindowSeconds\":1.5}")]
    [InlineData("\"DanmuFolding\":{\"MinimumCount\":1}")]
    [InlineData("\"DanmuFolding\":{\"MinimumCount\":2147483648}")]
    [InlineData("\"ShowDanmuPinyin\":\"true\"")]
    public async Task InvalidSettingsAreRejected(string property)
    {
        await using var stream = OpenPackage("{" + property + "}");

        await Assert.ThrowsAsync<InvalidDataException>(() => new SettingsShareService().ImportAsync(stream));
    }

    /// <summary>启用翻译时沿用设置页的服务地址校验规则。</summary>
    [Theory]
    [InlineData("file:///tmp/api", "model", "ja-JP")]
    [InlineData("https://api.example.com/v1?key=value", "model", "ja-JP")]
    [InlineData("https://api.example.com/v1#fragment", "model", "ja-JP")]
    [InlineData("https://user:password@api.example.com/v1", "model", "ja-JP")]
    [InlineData("https://api.example.com/v1", " ", "ja-JP")]
    [InlineData("https://api.example.com/v1", "model", " ")]
    public async Task InvalidEnabledTranslationIsRejected(string baseUrl, string model, string language)
    {
        var settings = JsonSerializer.Serialize(new PanelSettings
        {
            Translation = new() { Enabled = true, BaseUrl = baseUrl, Model = model, TargetLanguage = language }
        });
        await using var stream = OpenPackage(settings);

        await Assert.ThrowsAsync<InvalidDataException>(() => new SettingsShareService().ImportAsync(stream));
    }

    /// <summary>控件边界数值和自定义语言代码保持可迁移。</summary>
    [Theory]
    [InlineData(0.5, 1, 0)]
    [InlineData(5, 2, 1000000000)]
    public async Task SupportedNumericBoundariesAreAccepted(double scale, double pinyinScale, int giftMinimum)
    {
        var settings = JsonSerializer.Serialize(new PanelSettings
        {
            Language = "custom-language",
            MessageTextScale = scale,
            PinyinTextScale = pinyinScale,
            Reading = new() { GiftAutoPinMinimum = giftMinimum }
        });
        await using var stream = OpenPackage(settings);

        var imported = await new SettingsShareService().ImportAsync(stream);

        Assert.Equal(scale, imported.MessageTextScale);
        Assert.Equal(pinyinScale, imported.PinyinTextScale);
        Assert.Equal(giftMinimum, imported.Reading.GiftAutoPinMinimum);
        Assert.Equal("custom-language", imported.Language);
    }

    /// <summary>无效的当前设置不能生成分享文件。</summary>
    [Fact]
    public async Task InvalidExportDoesNotWritePartialPackage()
    {
        var settings = new PanelSettings { MessageTextScale = double.NaN };
        await using var stream = new MemoryStream();

        await Assert.ThrowsAsync<InvalidDataException>(() => new SettingsShareService().ExportAsync(settings, stream));

        Assert.Equal(0, stream.Length);
    }

    /// <summary>取消信号向上传播，服务不接管调用方的流。</summary>
    [Fact]
    public async Task CancellationPropagatesAndLeavesStreamsOpen()
    {
        var service = new SettingsShareService();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await using var source = OpenPackage("{}");
        await using var destination = new MemoryStream();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ImportAsync(source, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ExportAsync(new(), destination, cancellation.Token));

        Assert.True(source.CanRead);
        Assert.True(destination.CanWrite);
    }

    private static PanelSettings CreateCompleteSettings(string apiKey)
    {
        return new()
        {
            Language = "ja-JP",
            Theme = "dark",
            ColorScheme = new()
            {
                Overrides = new() { ["AppPrimaryBrush"] = "#123456" },
                SelectedSchemeId = "night",
                SavedSchemes = [new() { Id = "night", Name = "夜间", Theme = "dark", Colors = new() { ["AppPrimaryBrush"] = "#123456" } }]
            },
            UseWindowMenuOnMac = true,
            CheckForUpdatesOnStartup = false,
            Translation = new()
            {
                Enabled = true,
                BaseUrl = "http://localhost:8080/v1",
                ApiKey = apiKey,
                Model = "translation-model",
                TargetLanguage = "es-MX",
                ExtraSystemPrompt = "保持人名",
                DisplayMode = TranslationDisplayMode.TranslationOnly,
                BacklogMode = TranslationBacklogMode.AllMessages,
                CacheCapacity = 2400,
                CacheTtlMinutes = 360,
                Glossary =
                [
                    new() { Source = "主播", Target = "配信者", TargetLanguage = "ja-JP" },
                    new() { Source = "主播", Target = "streamer", TargetLanguage = "es-MX" }
                ]
            },
            Reading = new() { GiftAutoPinMinimum = 12.5m, GiftReadResetPolicy = GiftReadResetPolicy.NewQuantity },
            ShowUserPinyin = true,
            ShowGiftPinyin = true,
            ShowDanmuPinyin = true,
            ShowSuperChatPinyin = true,
            PinyinLayout = PinyinLayoutMode.SeparateLine,
            MessageTextScale = 1.5,
            PinyinTextScale = 1.7,
            MessageRetentionCount = 475,
            MessageColumns = new()
            {
                Danmu = new() { RegularIdentityRatio = 0.31, CompactIdentityRatio = 0.27 },
                Gift = new() { RegularIdentityRatio = 0.42, CompactIdentityRatio = 0.36 },
                Guard = new() { RegularIdentityRatio = 0.63, CompactIdentityRatio = 0.51 }
            },
            CompactDanmuDisplay = false,
            CompactDanmuWrap = true,
            CompactSuperChatWrap = false,
            AutoScrollLongMessages = false,
            HideEmoticonDanmu = true,
            DanmuFolding = new() { Enabled = false, WindowSeconds = 12, MinimumCount = 8 },
            DanmuRegexFilter = new()
            {
                Rules =
                [
                    new() { Pattern = "^广告", BlockDisplay = true },
                    new() { Pattern = "机器人$", BlockTranslation = true }
                ]
            },
            SpecialAttention = new() { Users = [new() { UserUid = 123456789, DisplayName = "特别关注用户" }] },
            DefaultAccountId = "local-account",
            SelectedWorkspaceId = "local-workspace"
        };
    }

    private static void AssertPortableSettingsEqual(PanelSettings expected, PanelSettings actual)
    {
        var sharing = new SettingsShareService();
        var expectedJson = JsonSerializer.SerializeToElement(sharing.CreatePackage(expected).Settings);
        var actualJson = JsonSerializer.SerializeToElement(sharing.CreatePackage(actual).Settings);
        foreach (var property in expectedJson.EnumerateObject().Where(property =>
                     property.Name is not (nameof(PanelSettings.DefaultAccountId) or nameof(PanelSettings.SelectedWorkspaceId))))
        {
            Assert.Equal(property.Value.GetRawText(), actualJson.GetProperty(property.Name).GetRawText());
        }
    }

    private static MemoryStream OpenPackage(string settingsJson, int version = 1)
    {
        var json = $$"""{"Format":"Yohuke.DanmuPanel.Settings","Version":{{version}},"Settings":{{settingsJson}}}""";
        return new(Encoding.UTF8.GetBytes(json));
    }
}
