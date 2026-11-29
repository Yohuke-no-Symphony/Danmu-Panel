namespace Yohuke.DanmuPanel.ViewModels;

internal sealed record FeedScrollingRowsProjection(
    IReadOnlyList<FeedCollectionEdit<object>> Edits,
    IReadOnlyList<FoldedDanmuRowUpdate> Groups,
    IReadOnlyDictionary<string, FoldedDanmuRowViewModel> GroupByMessageId)
{
    internal bool HasChanges => Edits.Count > 0 || Groups.Count > 0;
}
