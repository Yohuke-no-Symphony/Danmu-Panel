namespace Yohuke.DanmuPanel.ViewModels;

internal sealed record FoldedDanmuRowUpdate(FoldedDanmuRowViewModel Row, IReadOnlyList<FeedCollectionEdit<object>> Edits);
