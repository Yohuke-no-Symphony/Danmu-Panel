using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Dock.Avalonia.Controls;
using Dock.Model.Core;

namespace Yohuke.DanmuPanel.Layouts;

internal sealed class WorkbenchToolChromeControl : ToolChromeControl
{
    private Button? closeButton;
    private Panel? headerTitle;
    private Grid? headerGrip;
    private WrapPanel? headerActions;

    protected override Type StyleKeyOverride => typeof(ToolChromeControl);

    /// <summary>
    /// 在宿主接线前接管面板关闭，并为标题按钮应用紧凑样式。
    /// </summary>
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (closeButton is not null)
        {
            closeButton.Click -= OnCloseButtonClick;
        }

        closeButton = e.NameScope.Find<Button>("PART_CloseButton");

        if (closeButton is not null)
        {
            closeButton.Click += OnCloseButtonClick;
        }

        base.OnApplyTemplate(e);

        headerTitle = null;
        headerGrip = null;
        headerActions = null;
        if (e.NameScope.Find<TextBlock>("PART_Title") is { Parent: Panel { Parent: Grid header } titleHost } title &&
            closeButton?.Parent is StackPanel buttons &&
            e.NameScope.Find<Grid>("PART_Grid") is { } grip)
        {
            var titleIndex = titleHost.Children.IndexOf(title);
            titleHost.Children.Remove(title);
            titleHost.Children.Insert(titleIndex, new WorkbenchHeaderTitleSurface { TitleContent = title });

            header.Children.Remove(buttons);
            headerActions = new WrapPanel
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { new WorkbenchHeaderActionsHost(), buttons }
            };
            header.RowDefinitions = new("Auto,Auto");
            Grid.SetColumn(headerActions, 2);
            header.Children.Add(headerActions);
            headerTitle = titleHost;
            headerGrip = grip;
        }

        foreach (var name in new[]
                     { "PART_MenuButton", "PART_PinButton", "PART_MaximizeRestoreButton", "PART_CloseButton" })
        {
            if (e.NameScope.Find<Button>(name) is { } button)
            {
                button.Classes.Add("dockChromeButton");
            }
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        if (headerTitle?.Parent is Grid header && headerGrip is not null && headerActions is not null)
        {
            headerTitle.Measure(Size.Infinity);
            headerGrip.Measure(Size.Infinity);
            headerActions.Measure(Size.Infinity);
            var requiredWidth = headerTitle.DesiredSize.Width + headerGrip.DesiredSize.Width +
                                headerActions.DesiredSize.Width + header.Margin.Left + header.Margin.Right;
            var wrap = requiredWidth > availableSize.Width;
            Grid.SetColumnSpan(headerTitle, wrap ? 2 : 1);
            Grid.SetColumn(headerGrip, wrap ? 2 : 1);
            Grid.SetRow(headerActions, wrap ? 1 : 0);
            Grid.SetColumn(headerActions, wrap ? 0 : 2);
            Grid.SetColumnSpan(headerActions, wrap ? 3 : 1);
        }

        return base.MeasureOverride(availableSize);
    }

    private void OnCloseButtonClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;

        if (DataContext is IDock { Factory: { } factory, ActiveDockable: { } dockable })
        {
            factory.CloseDockable(dockable);
        }
    }
}
