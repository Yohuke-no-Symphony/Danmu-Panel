using Yohuke.DanmuPanel.Models.Messages;

namespace Yohuke.DanmuPanel.ViewModels;

internal sealed record FeedWindowProjection(
    IReadOnlyList<FeedRowUpdate> Updates,
    IReadOnlyList<FeedCollectionEdit<object>> Items,
    IReadOnlyList<FeedCollectionEdit<object>> Pinned,
    IReadOnlyList<FeedCollectionEdit<object>> Scrolling,
    FeedScrollingRowsProjection Rows,
    IReadOnlyList<MessageRecord> TranslationCandidates)
{
    internal bool HasChanges => Updates.Count + Items.Count + Pinned.Count + Scrolling.Count > 0 || Rows.HasChanges;
}
