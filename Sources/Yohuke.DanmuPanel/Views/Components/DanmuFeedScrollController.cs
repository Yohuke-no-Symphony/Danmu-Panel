using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Yohuke.DanmuPanel.Services;
using Yohuke.DanmuPanel.ViewModels;

namespace Yohuke.DanmuPanel.Views.Components;

/// <summary>管理底部跟随，并在渲染前按条目身份保留阅读位置。</summary>
internal sealed partial class DanmuFeedScrollController : IDisposable
{
    private const double LATEST_OFFSET_THRESHOLD = 1;
    private const int MAX_ANCHOR_OFFSET_CORRECTIONS = 8;
    private readonly ScrollViewer scrollViewer;
    private readonly ItemsControl itemsControl;
    private readonly bool followNewMessages;
    private readonly bool startAtTop;
    private readonly Func<MessageItemViewModel, FeedRowViewModel?>? resolveScrollingRow;
    private readonly HashSet<INotifyPropertyChanged> observedItems = [];
    private readonly HashSet<(Size Extent, Size Viewport, Rect AnchorBounds)> correctedAnchorGeometries = [];
    private INotifyCollectionChanged? items;
    private object? readingItem;
    private double readingY;
    private long session;
    private long contentRevision;
    private long followAttempt;
    private long lastFollowedRevision = -1;
    private Size lastFollowedBounds;
    private IPointer? scrollingPointer;
    private bool isFollowingLatest;
    private bool isFollowPending;
    private bool isAnchorCorrectionPending;
    private bool isAnchorStepQueued;
    private bool hasRequestedAnchorRealization;
    private long anchorContentRevision;
    private long userScrollRevision;
    private bool canFollowFromUserScroll;
    private bool hasUserScrollInput;
    private int viewportUpdateDepth;
    private bool isReadingAnchorPrepared;
    private bool isUpdatingScroll;
    private bool hasUserScrolledSinceReset;
    private bool isDisposed;

    public bool IsFollowingLatest => isFollowingLatest;
    public event Action<bool>? FollowingLatestChanged;
    internal event Action? LatestReachedByInput;

    /// <summary>连接虚拟化列表及滚动宿主，用户输入始终优先于消息更新。</summary>
    public DanmuFeedScrollController(ScrollViewer scrollViewer, ItemsControl itemsControl, bool followNewMessages = true,
        bool startAtTop = false, Action? requestOlderPage = null,
        Func<MessageItemViewModel, FeedRowViewModel?>? resolveScrollingRow = null)
    {
        this.scrollViewer = scrollViewer;
        this.itemsControl = itemsControl;
        this.followNewMessages = followNewMessages;
        this.startAtTop = startAtTop;
        this.requestOlderPage = requestOlderPage;
        this.resolveScrollingRow = resolveScrollingRow;
        scrollViewer.PropertyChanged += OnScrollPropertyChanged;
        scrollViewer.LayoutUpdated += OnLayoutUpdated;
        scrollViewer.AddHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged,
            RoutingStrategies.Tunnel, true);
        itemsControl.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, true);
        scrollViewer.AddHandler(InputElement.ScrollGestureEvent, OnScrollGesture,
            RoutingStrategies.Bubble, true);
        scrollViewer.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, true);
        scrollViewer.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel, true);
        scrollViewer.AddHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLost, RoutingStrategies.Direct, true);
        if (requestOlderPage is not null)
        {
            ObserveOlderPageInput();
        }
    }

    /// <summary>切换消息集合并从底部开始阅读；空集合解除监听。</summary>
    public void Attach(INotifyCollectionChanged? collection)
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        if (items is not null)
        {
            items.CollectionChanged -= OnCollectionChanged;
        }
        CancelOlderPageInput();
        CancelPendingFollow();
        scrollingPointer = null;
        ClearItemSubscriptions();
        readingItem = null;
        items = collection;
        if (items is not null)
        {
            items.CollectionChanged += OnCollectionChanged;
            ObserveItems(items as IEnumerable);
            ResetPosition(startAtTop);
        }
        else
        {
            SetFollowingLatest(false);
        }
    }

    /// <summary>立即回到底部，并按面板策略决定是否继续跟随新消息。</summary>
    public void ScrollToLatest()
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        if (items is not null)
        {
            ResetPosition(atTop: false);
            hasUserScrolledSinceReset = true;
        }
    }

    /// <summary>回到列表顶部并建立阅读锚点，取消旧的底部跟随和输入定位。</summary>
    public void ScrollToTop()
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        if (items is null)
        {
            return;
        }
        CancelOlderPageInput();
        CancelPendingFollow();
        hasUserScrolledSinceReset = true;
        userScrollRevision++;
        canFollowFromUserScroll = false;
        hasUserScrollInput = false;
        scrollingPointer = null;
        readingItem = null;
        SetFollowingLatest(false);
        MoveToTop();
        CaptureReadingAnchor();
    }

    /// <summary>定位指定的真实条目，并以新的可见位置替换旧阅读锚点。</summary>
    public void ScrollToItem(object item)
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        if (items is null || !itemsControl.Items.Contains(item))
        {
            return;
        }
        CancelOlderPageInput();
        CancelPendingFollow();
        hasUserScrolledSinceReset = true;
        userScrollRevision++;
        canFollowFromUserScroll = false;
        hasUserScrollInput = false;
        scrollingPointer = null;
        readingItem = null;
        SetFollowingLatest(false);
        isUpdatingScroll = true;
        try
        {
            itemsControl.ScrollIntoView(item);
            scrollViewer.UpdateLayout();
        }
        finally
        {
            isUpdatingScroll = false;
        }
        CaptureReadingAnchor();
    }

    private void MoveToTop()
    {
        isUpdatingScroll = true;
        try
        {
            scrollViewer.Offset = new(scrollViewer.Offset.X, 0);
            scrollViewer.UpdateLayout();
        }
        finally
        {
            isUpdatingScroll = false;
        }
    }

    internal void CompleteInitialLoad()
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        if (items is not null && !hasUserScrolledSinceReset)
        {
            ResetPosition(startAtTop);
        }
    }

    internal MessageItemViewModel? GetVisibleReadingAnchor()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (isDisposed || items is null || isFollowingLatest || !scrollViewer.IsEffectivelyVisible ||
            !scrollViewer.IsAttachedToVisualTree() || scrollViewer.Viewport.Height <= 0)
        {
            return null;
        }

        if ((isAnchorCorrectionPending || isReadingAnchorPrepared || viewportUpdateDepth > 0) &&
            ReadAnchorMessage(ResolveReadingRow()) is { } retained)
        {
            return retained;
        }

        return ReadAnchorMessage(FindReadingAnchor(realMessagesOnly: true).Item);
    }

    /// <summary>跨异步消息批次固定当前阅读消息与像素位置，支持原文和拼音任务交错。</summary>
    public void BeginViewportUpdate()
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        if (viewportUpdateDepth++ == 0 && !isFollowingLatest && !isAnchorCorrectionPending && !isReadingAnchorPrepared)
        {
            CaptureReadingAnchor();
        }
    }

    /// <summary>结束一个消息批次；最外层批次完成后结算阅读位置。</summary>
    public void EndViewportUpdate()
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        if (viewportUpdateDepth == 0)
        {
            return;
        }
        if (--viewportUpdateDepth == 0 && !isFollowingLatest)
        {
            QueueAnchorCorrection();
        }
    }

    /// <summary>显式通知字号、换行等外部布局设置变化，并保持当前跟随或阅读策略。</summary>
    public void NotifyLayoutChanged()
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        OnContentChanged();
    }

    /// <summary>在消息移组前选择可见的邻近行，避免阅读位置追随即将移走的消息。</summary>
    public void PrepareForItemMove(object movingItem)
    {
        if (items is null)
        {
            return;
        }
        hasUserScrolledSinceReset = true;
        if (isFollowingLatest && followNewMessages)
        {
            return;
        }
        CancelPendingFollow();
        SetFollowingLatest(false);
        CaptureReadingAnchor(movingItem);
        isReadingAnchorPrepared = readingItem is not null;
    }

    /// <summary>结束消息操作；未发生移组或操作失败时也释放准备锚点并恢复正常位置纠正。</summary>
    public void CompleteItemMove()
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        if (isReadingAnchorPrepared)
        {
            isReadingAnchorPrepared = false;
            QueueAnchorCorrection();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (isDisposed)
        {
            return;
        }
        Attach(null);
        scrollViewer.PropertyChanged -= OnScrollPropertyChanged;
        scrollViewer.LayoutUpdated -= OnLayoutUpdated;
        scrollViewer.RemoveHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged);
        itemsControl.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        scrollViewer.RemoveHandler(InputElement.ScrollGestureEvent, OnScrollGesture);
        scrollViewer.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
        scrollViewer.RemoveHandler(InputElement.PointerReleasedEvent, OnPointerReleased);
        scrollViewer.RemoveHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLost);
        if (requestOlderPage is not null)
        {
            StopObservingOlderPageInput();
        }
        isDisposed = true;
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Replace && readingItem is not null)
        {
            var anchorIndex = e.OldItems!.IndexOf(readingItem);
            if (anchorIndex >= 0)
            {
                readingItem = e.NewItems![anchorIndex];
                if (isAnchorCorrectionPending)
                {
                    CancelPendingFollow();
                }
            }
        }
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            ClearItemSubscriptions();
            ObserveItems(items as IEnumerable);
            ResetPosition(startAtTop);
        }
        else
        {
            if (e.Action != NotifyCollectionChangedAction.Move)
            {
                UnobserveItems(e.OldItems);
                ObserveItems(e.NewItems);
            }
            OnContentChanged(e.Action == NotifyCollectionChangedAction.Add, isCollectionChange: true);
        }
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not null && (itemsControl.ContainerFromItem(sender) is not null ||
            itemsControl.Items.Count > 0 && ReferenceEquals(itemsControl.Items[^1], sender)))
        {
            OnContentChanged();
        }
    }

    private void OnContentChanged(bool hasNewMessages = false, bool isCollectionChange = false)
    {
        contentRevision++;
        if (scrollingPointer is not null || isReadingAnchorPrepared && !isCollectionChange)
        {
            return;
        }
        if (isFollowingLatest && (followNewMessages || !hasNewMessages || isFollowPending))
        {
            QueueFollowLatest();
        }
        else
        {
            SetFollowingLatest(false);
            isReadingAnchorPrepared = false;
            QueueAnchorCorrection();
        }
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        ScheduleOlderPageCheck();
        if (items is null || isUpdatingScroll || isReadingAnchorPrepared || scrollingPointer is not null)
        {
            return;
        }
        if (isAnchorCorrectionPending)
        {
            ScheduleAnchorCorrectionStep();
            return;
        }
        if (viewportUpdateDepth > 0 && !isFollowingLatest)
        {
            if (readingItem is null)
            {
                CaptureReadingAnchor();
            }
            if (readingItem is not null && (itemsControl.ContainerFromItem(readingItem) is not { } anchor ||
                anchor.TranslatePoint(default, scrollViewer) is { } position && Math.Abs(position.Y - readingY) > 0.1))
            {
                QueueAnchorCorrection();
            }
            return;
        }
        if (isFollowingLatest)
        {
            QueueFollowLatest();
            return;
        }
        CaptureReadingAnchor();
    }

    private void OnScrollPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ScrollViewer.OffsetProperty && items is not null && !isUpdatingScroll)
        {
            CancelOlderRequestIfAwayFromEdge();
            if (isFollowingLatest)
            {
                return;
            }
            if ((isReadingAnchorPrepared || isAnchorCorrectionPending || viewportUpdateDepth > 0) &&
                scrollingPointer is null && !hasUserScrollInput)
            {
                return;
            }
            CancelPendingFollow();
            readingItem = null;
            if (scrollingPointer is null && canFollowFromUserScroll && IsAtLatest())
            {
                FollowLatestFromInput();
            }
        }
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.Y != 0 && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && !TrackOlderWheel(e))
        {
            CancelFollowForUserScroll(e.Delta.Y < 0);
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is (Key.PageUp or Key.PageDown or Key.Home or Key.End or Key.Up or Key.Down) && !TrackOlderKey(e))
        {
            CancelFollowForUserScroll(e.Key is Key.PageDown or Key.End or Key.Down);
        }
    }

    private void OnScrollGesture(object? sender, ScrollGestureEventArgs e)
    {
        if (e.Delta.Y != 0 && !TrackOlderGesture(e))
        {
            CancelFollowForUserScroll(e.Delta.Y > 0);
        }
    }

    private void CancelFollowForUserScroll(bool towardLatest)
    {
        hasUserScrolledSinceReset = true;
        CancelPendingFollow();
        readingItem = null;
        var inputRevision = ++userScrollRevision;
        if (towardLatest && (isFollowingLatest || IsAtLatest()))
        {
            FollowLatestFromInput();
            return;
        }
        canFollowFromUserScroll = towardLatest;
        hasUserScrollInput = true;
        SetFollowingLatest(false);
        Dispatcher.UIThread.Post(() =>
        {
            if (inputRevision == userScrollRevision)
            {
                canFollowFromUserScroll = false;
                hasUserScrollInput = false;
                if (viewportUpdateDepth > 0 && !isFollowingLatest && !isReadingAnchorPrepared && !isAnchorCorrectionPending)
                {
                    CaptureReadingAnchor();
                }
            }
        }, DispatcherPriority.Background);
    }

    private void FollowLatestFromInput()
    {
        canFollowFromUserScroll = false;
        hasUserScrollInput = false;
        SetFollowingLatest(true);
        LatestReachedByInput?.Invoke();
        if (followNewMessages)
        {
            QueueFollowLatest();
        }
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        CancelQueuedOlderPage();
        CancelPendingFollow();
        var scrollbar = e.Source as ScrollBar ?? (e.Source as Visual)?.GetVisualAncestors().OfType<ScrollBar>().FirstOrDefault();
        if (scrollbar is not null)
        {
            hasUserScrolledSinceReset = true;
            scrollingPointer = e.Pointer;
            readingItem = null;
            SetFollowingLatest(false);
            TrackOlderScrollbarPress(scrollbar, e);
        }
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        CompletePointerScroll(e.Pointer);
    }

    private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        CompletePointerScroll(e.Pointer);
        FinishOlderScrollbarInput(e.Pointer);
    }

    private void CompletePointerScroll(IPointer pointer)
    {
        if (scrollingPointer != pointer)
        {
            return;
        }
        scrollingPointer = null;
        CancelPendingFollow();
        readingItem = null;
        if (IsAtLatest())
        {
            FollowLatestFromInput();
            return;
        }
        SetFollowingLatest(false);
        if (viewportUpdateDepth > 0)
        {
            CaptureReadingAnchor();
        }
    }

    private void ResetPosition(bool atTop)
    {
        CancelOlderPageInput();
        CancelPendingFollow();
        hasUserScrolledSinceReset = false;
        scrollingPointer = null;
        readingItem = null;
        SetFollowingLatest(!atTop);
        if (atTop)
        {
            MoveToTop();
            CaptureReadingAnchor();
        }
        else
        {
            QueueFollowLatest();
        }
    }

    private void CancelPendingFollow()
    {
        session++;
        isFollowPending = false;
        lastFollowedRevision = -1;
        isAnchorCorrectionPending = false;
        isAnchorStepQueued = false;
        hasRequestedAnchorRealization = false;
        correctedAnchorGeometries.Clear();
        isReadingAnchorPrepared = false;
    }

    private bool IsAtLatest()
    {
        var scaling = TopLevel.GetTopLevel(scrollViewer)?.RenderScaling ?? 1;
        var distanceInPixels = Math.Round((scrollViewer.ScrollBarMaximum.Y - scrollViewer.Offset.Y) * scaling);
        return distanceInPixels <= Math.Round(LATEST_OFFSET_THRESHOLD * scaling);
    }

    private void SetFollowingLatest(bool value)
    {
        if (isFollowingLatest == value)
        {
            return;
        }
        isFollowingLatest = value;
        FollowingLatestChanged?.Invoke(value);
    }

    private void CaptureReadingAnchor(object? excludedItem = null, bool realMessagesOnly = false)
    {
        if (isFollowingLatest && followNewMessages)
        {
            readingItem = null;
            return;
        }

        (readingItem, readingY) = FindReadingAnchor(excludedItem, realMessagesOnly);
    }

    private (object? Item, double Y) FindReadingAnchor(object? excludedItem = null, bool realMessagesOnly = false)
    {
        object? nearestItem = null;
        var nearest = double.MaxValue;
        foreach (var container in itemsControl.GetRealizedContainers())
        {
            var item = itemsControl.ItemFromContainer(container);
            if (!container.IsEffectivelyVisible || ReferenceEquals(item, excludedItem) ||
                realMessagesOnly && ReadAnchorMessage(item) is null)
            {
                continue;
            }
            if (container.TranslatePoint(default, scrollViewer) is not { } position ||
                position.Y + container.Bounds.Height <= 0 || position.Y >= scrollViewer.Viewport.Height ||
                position.Y >= nearest)
            {
                continue;
            }
            nearestItem = item;
            nearest = position.Y;
        }
        return (nearestItem, nearest);
    }

    private static MessageItemViewModel? ReadAnchorMessage(object? row)
    {
        return row switch
        {
            MessageItemViewModel item => item,
            FoldedDanmuRowViewModel group => group.Representative,
            _ => null
        };
    }

    private object? ResolveReadingRow()
    {
        var row = readingItem;
        if (row is null || itemsControl.Items.Contains(row))
        {
            return row;
        }
        if (resolveScrollingRow is not { } resolve)
        {
            return null;
        }
        return row switch
        {
            MessageItemViewModel message => ResolveVisibleRow(message),
            FoldedDanmuRowViewModel group => group.Members.Select(ResolveVisibleRow).FirstOrDefault(value => value is not null),
            _ => null
        };

        FeedRowViewModel? ResolveVisibleRow(MessageItemViewModel message)
        {
            var replacement = resolve(message);
            return replacement is not null && itemsControl.Items.Contains(replacement) ? replacement : null;
        }
    }

    private void QueueAnchorCorrection()
    {
        if (isAnchorCorrectionPending || readingItem is null)
        {
            return;
        }
        isAnchorCorrectionPending = true;
        hasRequestedAnchorRealization = false;
        correctedAnchorGeometries.Clear();
        anchorContentRevision = contentRevision;
        ScheduleAnchorCorrectionStep();
    }

    private void ScheduleAnchorCorrectionStep()
    {
        if (isAnchorStepQueued || !isAnchorCorrectionPending)
        {
            return;
        }
        isAnchorStepQueued = true;
        var requestedSession = session;
        Dispatcher.UIThread.Post(() =>
        {
            if (requestedSession != session)
            {
                return;
            }
            isAnchorStepQueued = false;
            AdvanceAnchorCorrection();
        }, DispatcherPriority.Background);
    }

    private void AdvanceAnchorCorrection()
    {
        if (isDisposed || items is null || !isAnchorCorrectionPending || isFollowingLatest)
        {
            return;
        }
        if (!HasValidLayout())
        {
            return;
        }
        var anchorItem = ResolveReadingRow();
        if (anchorItem is null)
        {
            CompleteAnchorCorrection();
            return;
        }
        if (!ReferenceEquals(anchorItem, readingItem))
        {
            readingItem = anchorItem;
            hasRequestedAnchorRealization = false;
            correctedAnchorGeometries.Clear();
        }
        if (itemsControl.ContainerFromItem(anchorItem) is not { } anchor)
        {
            if (!hasRequestedAnchorRealization)
            {
                hasRequestedAnchorRealization = true;
                isUpdatingScroll = true;
                try
                {
                    itemsControl.ScrollIntoView(anchorItem);
                }
                finally
                {
                    isUpdatingScroll = false;
                }
                ScheduleAnchorCorrectionStep();
            }
            else
            {
                CompleteAnchorCorrection();
            }
            return;
        }
        if (anchor.TranslatePoint(default, scrollViewer) is { } position &&
            Math.Abs(position.Y - readingY) > 0.1 &&
            correctedAnchorGeometries.Count < MAX_ANCHOR_OFFSET_CORRECTIONS &&
            correctedAnchorGeometries.Add((scrollViewer.Extent, scrollViewer.Viewport, anchor.Bounds)))
        {
            isUpdatingScroll = true;
            try
            {
                scrollViewer.Offset = new(scrollViewer.Offset.X, scrollViewer.Offset.Y + position.Y - readingY);
            }
            finally
            {
                isUpdatingScroll = false;
            }
            ScheduleAnchorCorrectionStep();
            return;
        }
        CompleteAnchorCorrection();
    }

    private void CompleteAnchorCorrection()
    {
        var changedDuringCorrection = anchorContentRevision != contentRevision;
        isAnchorCorrectionPending = false;
        if (changedDuringCorrection && readingItem is not null && itemsControl.Items.Contains(readingItem))
        {
            QueueAnchorCorrection();
        }
        else if (viewportUpdateDepth == 0)
        {
            CaptureReadingAnchor();
        }
    }

    private void ObserveItems(IEnumerable? values)
    {
        if (values is null)
        {
            return;
        }
        foreach (var value in values)
        {
            if (value is INotifyPropertyChanged item && observedItems.Add(item))
            {
                item.PropertyChanged += OnItemPropertyChanged;
            }
        }
    }

    private void UnobserveItems(IEnumerable? values)
    {
        if (values is null)
        {
            return;
        }
        foreach (var value in values)
        {
            if (value is INotifyPropertyChanged item && observedItems.Remove(item))
            {
                item.PropertyChanged -= OnItemPropertyChanged;
            }
        }
    }

    private void ClearItemSubscriptions()
    {
        foreach (var item in observedItems)
        {
            item.PropertyChanged -= OnItemPropertyChanged;
        }
        observedItems.Clear();
    }

    private bool HasValidLayout()
    {
        return scrollViewer.IsArrangeValid && itemsControl.IsArrangeValid &&
            itemsControl.ItemsPanelRoot is not ({ IsMeasureValid: false } or { IsArrangeValid: false });
    }

    private void QueueFollowLatest(bool afterInput = false)
    {
        if (!isFollowingLatest || isFollowPending ||
            lastFollowedRevision == contentRevision && lastFollowedBounds == scrollViewer.Bounds.Size)
        {
            return;
        }

        isFollowPending = true;
        var requestedSession = session;
        var requestedAttempt = ++followAttempt;
        Dispatcher.UIThread.Post(() => FollowLatest(requestedSession, requestedAttempt),
            afterInput ? DispatcherPriority.Background : DispatcherPriority.Render);
    }

    private void FollowLatest(long requestedSession, long requestedAttempt)
    {
        if (!IsCurrentFollowSession(requestedSession))
        {
            return;
        }
        if (!scrollViewer.IsEffectivelyVisible || !scrollViewer.IsAttachedToVisualTree())
        {
            isFollowPending = false;
            return;
        }

        var revision = contentRevision;
        var positioned = ApplyFollowPosition(requestedSession);
        if (!IsCurrentFollowSession(requestedSession))
        {
            return;
        }

        lastFollowedRevision = revision;
        lastFollowedBounds = scrollViewer.Bounds.Size;
        isFollowPending = false;
        if (revision != contentRevision)
        {
            QueueFollowLatest(afterInput: true);
        }
        else if (positioned)
        {
            Dispatcher.UIThread.Post(() => SettleFollowLatest(requestedSession, requestedAttempt), DispatcherPriority.Background);
        }
    }

    private bool ApplyFollowPosition(long requestedSession)
    {
        if (itemsControl.ItemCount == 0)
        {
            return true;
        }

        isUpdatingScroll = true;
        try
        {
            // ScrollIntoView 可能跳过虚拟面板的测量，先更新集合变动后失效的条目坐标。
            if (!HasValidLayout() || itemsControl.ItemsPanelRoot is null ||
                itemsControl.ContainerFromIndex(itemsControl.ItemCount - 1) is not null)
            {
                scrollViewer.UpdateLayout();
            }
            if (!IsCurrentFollowSession(requestedSession) || itemsControl.ItemCount == 0)
            {
                return true;
            }

            var lastIndex = itemsControl.ItemCount - 1;
            if (HasValidLayout() && itemsControl.ContainerFromIndex(lastIndex) is null)
            {
                itemsControl.ScrollIntoView(lastIndex);
            }
            if (!IsCurrentFollowSession(requestedSession))
            {
                return true;
            }
            if (!HasValidLayout() || itemsControl.ContainerFromIndex(lastIndex) is
                ({ IsMeasureValid: false } or { IsArrangeValid: false }))
            {
                scrollViewer.UpdateLayout();
            }
            if (IsCurrentFollowSession(requestedSession) && !IsAtLatest())
            {
                scrollViewer.ScrollToEnd();
                if (IsCurrentFollowSession(requestedSession))
                {
                    scrollViewer.UpdateLayout();
                }
            }
            return true;
        }
        catch (Exception exception)
        {
            AppExceptionHandler.Report(nameof(DanmuFeedScrollController), exception);
            return false;
        }
        finally
        {
            isUpdatingScroll = false;
        }
    }

    private void SettleFollowLatest(long requestedSession, long requestedAttempt)
    {
        if (!IsCurrentFollowAttempt(requestedSession, requestedAttempt))
        {
            return;
        }

        if (!IsAtLatest() && !ApplyFollowPosition(requestedSession))
        {
            return;
        }
        if (!followNewMessages && IsCurrentFollowAttempt(requestedSession, requestedAttempt))
        {
            CaptureReadingAnchor();
        }
    }

    private bool IsCurrentFollowAttempt(long requestedSession, long requestedAttempt)
    {
        return IsCurrentFollowSession(requestedSession) && followAttempt == requestedAttempt &&
            lastFollowedRevision == contentRevision && lastFollowedBounds == scrollViewer.Bounds.Size;
    }

    private bool IsCurrentFollowSession(long requestedSession)
    {
        return requestedSession == session && !isDisposed && items is not null && isFollowingLatest;
    }
}
