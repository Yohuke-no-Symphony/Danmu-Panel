using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Markup.Xaml;
using Yohuke.DanmuPanel.Models.Messages;

namespace Yohuke.DanmuPanel.Views.Components;

internal sealed partial class MessageFeedRowTemplates : ResourceDictionary
{
    public MessageFeedRowTemplates()
    {
        AvaloniaXamlLoader.Load(this);
    }

    internal Control Build(MessageKind kind, bool isEventSummary = false)
    {
        return Build(isEventSummary ? "DanmuSummary" : kind.ToString());
    }

    internal MessageIdentitySurface BuildFoldedDetail()
    {
        var identity = new MessageIdentitySurface();
        identity.Children.Insert(0, Build("FoldedDetailMedal"));
        return identity;
    }

    private Control Build(string key)
    {
        var result = ((IDataTemplate)this[key]!).Build(null)!;
        result.ClearValue(Control.DataContextProperty);
        return result;
    }
}
