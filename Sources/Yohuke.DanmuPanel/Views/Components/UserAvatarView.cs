using System.Diagnostics;
using Avalonia;
using Avalonia.Markup.Xaml;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Lucide.Avalonia;
using Yohuke.DanmuPanel.Services;

namespace Yohuke.DanmuPanel.Views.Components;

internal sealed partial class UserAvatarView : UserControl
{
    private const int DECODE_WIDTH = 96;
    private const double PREVIEW_SIZE = 160;
    private IUserAvatarService? activeAvatarService;
    private UserAvatarThumbnail? thumbnail;
    private readonly Ellipse circle;
    private readonly LucideIcon placeholder;
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromMinutes(5) };
    private readonly DispatcherTimer previewTimer = new();
    private readonly List<Visual> visibilityAncestors = [];
    private CancellationTokenSource? request;
    private CancellationTokenSource? previewRequest;
    private Bitmap? previewBitmap;
    private Image? previewImage;
    private bool isAttached;
    private bool isInViewport;
    private bool suppressPreviewUntilMove;
    private bool isAvatarReleaseQueued;
    private bool needsAvatarRefresh;
    private long activeUserUid;
    private long lastAvatarRefreshAt;
    private int revision;
    private int previewRevision;

    public static readonly StyledProperty<long> UserUidProperty =
        AvaloniaProperty.Register<UserAvatarView, long>(nameof(UserUid));
    public static readonly StyledProperty<bool> ShowAvatarProperty =
        AvaloniaProperty.Register<UserAvatarView, bool>(nameof(ShowAvatar), true);
    public static readonly StyledProperty<IUserAvatarService?> AvatarServiceProperty =
        AvaloniaProperty.Register<UserAvatarView, IUserAvatarService?>(nameof(AvatarService));
    internal static readonly AttachedProperty<UserAvatarThumbnailCache?> ThumbnailCacheProperty =
        AvaloniaProperty.RegisterAttached<UserAvatarView, StyledElement, UserAvatarThumbnailCache?>(
            "ThumbnailCache", inherits: true);

    public IUserAvatarService? AvatarService
    {
        get => GetValue(AvatarServiceProperty);
        set => SetValue(AvatarServiceProperty, value);
    }

    public long UserUid
    {
        get => GetValue(UserUidProperty);
        set => SetValue(UserUidProperty, value);
    }

    public bool ShowAvatar
    {
        get => GetValue(ShowAvatarProperty);
        set => SetValue(ShowAvatarProperty, value);
    }

    internal Bitmap? AvatarImage => thumbnail?.Image;
    internal string CurrentAvatarPath => thumbnail?.Path ?? "";
    internal Task PendingLoad { get; private set; } = Task.CompletedTask;
    internal Task PendingPreviewLoad { get; private set; } = Task.CompletedTask;

    public UserAvatarView()
        : this(null)
    {
    }

    internal UserAvatarView(IUserAvatarService? avatars)
    {
        AvaloniaXamlLoader.Load(this);
        circle = this.FindControl<Ellipse>("AvatarCircle")!;
        placeholder = this.FindControl<LucideIcon>("AvatarPlaceholder")!;
        AvatarService = avatars;
        ToolTip.SetServiceEnabled(this, false);
        ResetPlaceholder();
        refreshTimer.Tick += (_, _) => RefreshAvatar();
        previewTimer.Tick += (_, _) => ShowPreview();
        EffectiveViewportChanged += (_, args) =>
        {
            if (!isAttached)
            {
                return;
            }
            ClearPreview();
            var inViewport = args.EffectiveViewport.Intersects(new Rect(Bounds.Size));
            if (isInViewport != inViewport)
            {
                isInViewport = inViewport;
                UpdateActivity();
            }
            SchedulePreview();
        };
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowAvatarProperty)
        {
            IsVisible = ShowAvatar;
        }
        if (isAttached && (change.Property == AvatarServiceProperty || change.Property == ShowAvatarProperty ||
            change.Property == UserUidProperty || change.Property == IsVisibleProperty))
        {
            UpdateActivity();
        }
        else if (change.Property == ToolTip.IsOpenProperty && !ToolTip.GetIsOpen(this))
        {
            ClearPreview();
        }
    }

    /// <inheritdoc />
    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        SchedulePreview();
    }

    /// <inheritdoc />
    protected override void OnPointerExited(PointerEventArgs e)
    {
        ClearPreview();
        base.OnPointerExited(e);
    }

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer.Captured is not null)
        {
            return;
        }
        var properties = e.GetCurrentPoint(this).Properties;
        if (!properties.IsLeftButtonPressed && !properties.IsRightButtonPressed && !properties.IsMiddleButtonPressed &&
            !properties.IsXButton1Pressed && !properties.IsXButton2Pressed)
        {
            suppressPreviewUntilMove = false;
            SchedulePreview();
        }
    }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        suppressPreviewUntilMove = true;
        ClearPreview();
        base.OnPointerPressed(e);
    }

    /// <inheritdoc />
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        suppressPreviewUntilMove = true;
        ClearPreview();
        base.OnPointerWheelChanged(e);
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        isAttached = true;
        foreach (var ancestor in this.GetVisualAncestors())
        {
            visibilityAncestors.Add(ancestor);
            ancestor.PropertyChanged += OnAncestorPropertyChanged;
        }
        UpdateActivity();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        isAttached = false;
        isInViewport = false;
        foreach (var ancestor in visibilityAncestors)
        {
            ancestor.PropertyChanged -= OnAncestorPropertyChanged;
        }
        visibilityAncestors.Clear();
        refreshTimer.Stop();
        ClearPreview();
        if (((ILogical)this).IsAttachedToLogicalTree && (request is not null || AvatarImage is not null))
        {
            QueueAvatarRelease();
        }
        else
        {
            UpdateActivity();
        }
        base.OnDetachedFromVisualTree(e);
    }

    /// <inheritdoc />
    protected override void OnDetachedFromLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromLogicalTree(e);
        if (!isAttached)
        {
            UpdateActivity();
        }
    }

    private void QueueAvatarRelease()
    {
        if (isAvatarReleaseQueued)
        {
            return;
        }
        isAvatarReleaseQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            isAvatarReleaseQueued = false;
            if (!isAttached)
            {
                UpdateActivity();
            }
        }, DispatcherPriority.Loaded);
    }

    private void OnAncestorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property == IsVisibleProperty)
        {
            UpdateActivity();
        }
    }

    private void UpdateActivity()
    {
        var source = isAttached && IsEffectivelyVisible && ShowAvatar && UserUid > 0 ? AvatarService : null;
        if (source?.ShutdownToken.IsCancellationRequested == true)
        {
            source = null;
        }
        var nextUserUid = source is null ? 0 : UserUid;
        var sourceChanged = !ReferenceEquals(source, activeAvatarService);
        if (sourceChanged || nextUserUid != activeUserUid)
        {
            Volatile.Write(ref activeUserUid, nextUserUid);
            if (sourceChanged)
            {
                if (activeAvatarService is not null)
                {
                    activeAvatarService.AvatarChanged -= OnAvatarChanged;
                }
                activeAvatarService = source;
                if (source is not null)
                {
                    source.AvatarChanged += OnAvatarChanged;
                }
            }
            CancelRequest();
            if (source is not null && GetThumbnailCache(source)?.Find(nextUserUid) is { } cached)
            {
                ShowThumbnail(cached);
            }
            else
            {
                ClearImage();
            }
            needsAvatarRefresh = source is not null;
        }
        if (source is null || !isInViewport)
        {
            refreshTimer.Stop();
            ClearPreview();
            return;
        }
        refreshTimer.Start();
        if (needsAvatarRefresh || Stopwatch.GetElapsedTime(lastAvatarRefreshAt) >= refreshTimer.Interval)
        {
            RefreshAvatar();
        }
    }

    private void OnAvatarChanged(long userUid)
    {
        if (userUid != Volatile.Read(ref activeUserUid))
        {
            return;
        }
        Dispatcher.UIThread.Post(() =>
        {
            if (activeUserUid == userUid)
            {
                RefreshAvatar();
            }
        });
    }

    private void RefreshAvatar()
    {
        var source = activeAvatarService;
        if (source is null)
        {
            return;
        }
        var shutdownToken = source.ShutdownToken;
        if (shutdownToken.IsCancellationRequested)
        {
            UpdateActivity();
            return;
        }
        if (!isInViewport)
        {
            needsAvatarRefresh = true;
            return;
        }
        needsAvatarRefresh = false;
        lastAvatarRefreshAt = Stopwatch.GetTimestamp();
        CancelRequest();
        request = shutdownToken.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(shutdownToken) : new();
        PendingLoad = LoadAvatarAsync(activeUserUid, revision, request.Token, source);
    }

    private async Task LoadAvatarAsync(long userUid, int requestRevision, CancellationToken cancellationToken, IUserAvatarService source,
        bool retryInvalidImage = true)
    {
        Bitmap? image = null;
        try
        {
            var path = await source.GetAvatarAsync(userUid, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (path.Length == 0)
            {
                return;
            }
            var canSkipDecode = await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (requestRevision != revision || path == CurrentAvatarPath)
                {
                    return true;
                }
                if (GetThumbnailCache(source)?.Find(userUid, path) is not { } cached)
                {
                    return false;
                }
                ShowThumbnail(cached);
                return true;
            });
            if (canSkipDecode)
            {
                return;
            }
            image = await Task.Run(() => DecodeAvatar(path), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (image is null)
            {
                await source.InvalidateAvatarAsync(userUid, path, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (retryInvalidImage)
                {
                    await LoadAvatarAsync(userUid, requestRevision, cancellationToken, source, retryInvalidImage: false)
                        .ConfigureAwait(false);
                }
                return;
            }
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (requestRevision != revision || activeUserUid != userUid || cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                var cache = GetThumbnailCache(source);
                if (cache?.Find(userUid, path) is { } cached)
                {
                    ShowThumbnail(cached);
                    return;
                }
                var loaded = new UserAvatarThumbnail(path, image!);
                ShowThumbnail(loaded);
                image = null;
                if (isAttached)
                {
                    cache?.Store(userUid, loaded);
                }
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
        finally
        {
            image?.Dispose();
        }
    }

    private static Bitmap? DecodeAvatar(string path, int decodeWidth = DECODE_WIDTH)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return Bitmap.DecodeToWidth(stream, decodeWidth);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or NullReferenceException)
        {
            return null;
        }
    }

    private void SchedulePreview()
    {
        if (!IsPointerOver || suppressPreviewUntilMove || !isInViewport || activeUserUid <= 0 || AvatarImage is null ||
            previewTimer.IsEnabled || previewRequest is not null)
        {
            return;
        }
        var delay = ToolTip.GetShowDelay(this);
        if (delay <= 0)
        {
            ShowPreview();
        }
        else
        {
            previewTimer.Interval = TimeSpan.FromMilliseconds(delay);
            previewTimer.Start();
        }
    }

    private void ShowPreview()
    {
        previewTimer.Stop();
        if (!isAttached || !isInViewport || !IsEffectivelyVisible || !IsPointerOver || AvatarImage is null)
        {
            return;
        }
        var pixels = (int)Math.Ceiling(PREVIEW_SIZE * TopLevel.GetTopLevel(this)!.RenderScaling);
        var size = AvatarImage.PixelSize;
        var width = size.Width >= size.Height ? pixels : (int)Math.Ceiling(pixels * size.Width / (double)size.Height);
        previewRequest = new();
        PendingPreviewLoad = LoadPreviewAsync(CurrentAvatarPath, width, previewRevision, previewRequest.Token);
    }

    private async Task LoadPreviewAsync(string path, int width, int requestRevision, CancellationToken cancellationToken)
    {
        Bitmap? image = null;
        try
        {
            image = await Task.Run(() => DecodeAvatar(path, width), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (image is null)
            {
                return;
            }
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (requestRevision != previewRevision || cancellationToken.IsCancellationRequested ||
                    !isAttached || !isInViewport || !IsEffectivelyVisible || !IsPointerOver || CurrentAvatarPath != path)
                {
                    return;
                }
                var ratio = image.PixelSize.Width / (double)image.PixelSize.Height;
                previewImage = new()
                {
                    Source = image,
                    Width = ratio >= 1 ? PREVIEW_SIZE : PREVIEW_SIZE * ratio,
                    Height = ratio >= 1 ? PREVIEW_SIZE / ratio : PREVIEW_SIZE,
                    Stretch = Stretch.Uniform
                };
                previewBitmap = image;
                image = null;
                ToolTip.SetTip(this, new ToolTip { Content = previewImage, IsHitTestVisible = false });
                ToolTip.SetIsOpen(this, true);
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            image?.Dispose();
        }
    }

    private void ClearPreview()
    {
        if (!previewTimer.IsEnabled && previewRequest is null && previewImage is null)
        {
            return;
        }
        previewTimer.Stop();
        previewRevision++;
        previewRequest?.Cancel();
        previewRequest?.Dispose();
        previewRequest = null;
        var previousImage = previewImage;
        var previousBitmap = previewBitmap;
        previewImage = null;
        previewBitmap = null;
        ToolTip.SetIsOpen(this, false);
        if (previousImage is not null)
        {
            previousImage.Source = null;
        }
        if (ToolTip.GetTip(this) is ToolTip toolTip)
        {
            toolTip.Content = null;
        }
        ToolTip.SetTip(this, null);
        previousBitmap?.Dispose();
    }

    private void CancelRequest()
    {
        revision++;
        request?.Cancel();
        request?.Dispose();
        request = null;
    }

    private UserAvatarThumbnailCache? GetThumbnailCache(IUserAvatarService source)
    {
        var cache = GetValue(ThumbnailCacheProperty);
        return ReferenceEquals(cache?.Source, source) ? cache : null;
    }

    private void ShowThumbnail(UserAvatarThumbnail value)
    {
        if (ReferenceEquals(thumbnail, value))
        {
            return;
        }
        ClearPreview();
        var previous = thumbnail;
        value.Retain();
        thumbnail = value;
        circle.Fill = new ImageBrush(value.Image) { Stretch = Stretch.UniformToFill };
        placeholder.IsVisible = false;
        previous?.Release();
        SchedulePreview();
    }

    private void ClearImage()
    {
        ClearPreview();
        var previous = thumbnail;
        thumbnail = null;
        ResetPlaceholder();
        previous?.Release();
    }

    private void ResetPlaceholder()
    {
        circle.ClearValue(Shape.FillProperty);
        placeholder.IsVisible = true;
    }
}
