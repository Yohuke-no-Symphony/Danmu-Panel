using System.Runtime.ExceptionServices;
using Avalonia.Headless.XUnit;
using Xunit;
using Yohuke.DanmuPanel.Services;
using Yohuke.DanmuPanel.Services.Settings;
using Yohuke.DanmuPanel.Tests.Messages;

namespace Yohuke.DanmuPanel.Tests.Settings;

/// <summary>验证缓存清理和随后的大小统计对缺失路径及异常根目录的处理。</summary>
public sealed class ImageCacheDirectoryTests
{
    /// <summary>从未写入的缓存可以重复清理和统计，缺失文件与缺失父目录均不会触发异常。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClearingAndMeasuringMissingCachesDoesNotThrowFirstChanceExceptions(bool parentExists)
    {
        using var directory = new MessageStoreTestDirectory();
        var paths = new AppDirectoryService(directory.Path);
        var cache = new ImageCacheDirectory(paths.EmoticonCacheDirectory);
        var size = new CacheSizeService(paths);
        if (parentExists)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cache.DirectoryPath)!);
        }

        var missingExceptions = 0;
        void ObserveMissingPath(object? sender, FirstChanceExceptionEventArgs args)
        {
            if (args.Exception is FileNotFoundException or DirectoryNotFoundException &&
                args.Exception.Message.Contains(directory.Path, StringComparison.Ordinal))
            {
                Interlocked.Increment(ref missingExceptions);
            }
        }

        AppDomain.CurrentDomain.FirstChanceException += ObserveMissingPath;
        try
        {
            await cache.ClearAsync();
            await cache.ClearAsync();
            Assert.Equal(0, await size.GetSizeAsync(TestContext.Current.CancellationToken));
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= ObserveMissingPath;
        }

        Assert.Equal(0, missingExceptions);
        Assert.Equal(2, cache.Revision);
        Assert.False(Directory.Exists(cache.DirectoryPath));
    }

    /// <summary>只生成过头像或表情时，设置页共用的清理入口也能清除已有图片并重新统计。</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClearImageCachesRemovesThePopulatedCacheWhenItsSiblingIsMissing(bool populateAvatars)
    {
        using var directory = new MessageStoreTestDirectory();
        await using var runtime = new PanelRuntime(new(directory.Path), new());
        var paths = new AppDirectoryService(directory.Path);
        var size = new CacheSizeService(paths);
        var cancellationToken = TestContext.Current.CancellationToken;
        var populated = Directory.CreateDirectory(populateAvatars ? paths.AvatarCacheDirectory : paths.EmoticonCacheDirectory);
        await File.WriteAllBytesAsync(Path.Combine(populated.FullName, "image"), [1, 2, 3], cancellationToken);
        Assert.Equal(3, await size.GetSizeAsync(cancellationToken));

        await runtime.ClearImageCachesAsync();

        Assert.False(Directory.Exists(paths.AvatarCacheDirectory));
        Assert.False(Directory.Exists(paths.EmoticonCacheDirectory));
        Assert.Equal(0, await size.GetSizeAsync(cancellationToken));
    }

    /// <summary>缓存根上的普通文件保留原位并报告错误。</summary>
    [Fact]
    public async Task ClearingARegularFileAsCacheRootReportsFailure()
    {
        using var directory = new MessageStoreTestDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(directory.Path);
        var path = Path.Combine(directory.Path, "Avatars");
        await File.WriteAllTextAsync(path, "existing", cancellationToken);

        await Assert.ThrowsAsync<IOException>(() => new ImageCacheDirectory(path).ClearAsync());

        Assert.Equal("existing", await File.ReadAllTextAsync(path, cancellationToken));
    }

    /// <summary>缓存根本身是目录链接时，保留链接与其指向的数据。</summary>
    [Fact]
    public async Task ClearingALinkedCacheRootPreservesItsTarget()
    {
        using var directory = new MessageStoreTestDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = Directory.CreateDirectory(Path.Combine(directory.Path, "elsewhere"));
        var file = Path.Combine(target.FullName, "keep");
        await File.WriteAllTextAsync(file, "existing", cancellationToken);
        var link = Directory.CreateSymbolicLink(Path.Combine(directory.Path, "Avatars"), target.FullName);

        await new ImageCacheDirectory(link.FullName).ClearAsync();

        Assert.Equal(target.FullName, new DirectoryInfo(link.FullName).LinkTarget);
        Assert.Equal("existing", await File.ReadAllTextAsync(file, cancellationToken));
    }
}
