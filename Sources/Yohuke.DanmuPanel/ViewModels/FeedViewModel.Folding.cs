using System.Collections.Frozen;
using Yohuke.DanmuPanel.Models.Messages;

namespace Yohuke.DanmuPanel.ViewModels;

public sealed partial class FeedViewModel
{
    private IReadOnlyDictionary<string, FoldedDanmuRowViewModel> foldedRows = FrozenDictionary<string, FoldedDanmuRowViewModel>.Empty;

    internal FeedRowViewModel? ResolveScrollingRow(MessageItemViewModel item)
    {
        if (!ContainsActiveItem(item) || item.Record.IsPinned)
        {
            return null;
        }
        return foldedRows.TryGetValue(item.Record.Id, out var group) ? group : item;
    }

    private static FeedScrollingRowsProjection PlanScrollingRows(FeedRowViewModel[] currentRows, object[] rawRows,
        MessageRecord[]? records, DanmuFoldingSettings settings, IReadOnlyDictionary<string, FoldedDanmuRowViewModel> previousGroups,
        CancellationToken cancellationToken)
    {
        var groups = records is null ? [] : DanmuFoldingProjector.FindGroups(records, settings, cancellationToken);
        if (groups.Count == 0)
        {
            return new(PlanRowEdits(rawRows), [], FrozenDictionary<string, FoldedDanmuRowViewModel>.Empty);
        }

        var recordsInWindow = records!;
        var previousRowsUsed = new HashSet<FoldedDanmuRowViewModel>();
        var groupByMessageId = new Dictionary<string, FoldedDanmuRowViewModel>(StringComparer.Ordinal);
        var updates = new List<FoldedDanmuRowUpdate>();
        object?[] projected = [.. rawRows];
        foreach (var group in groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = FindExistingRow(group) ?? new FoldedDanmuRowViewModel();
            var members = new object[group.Count];
            for (var index = 0; index < group.Count; index++)
            {
                var memberIndex = group[index];
                members[index] = rawRows[memberIndex];
                projected[memberIndex] = null;
                groupByMessageId.Add(recordsInWindow[memberIndex].Id, row);
            }
            projected[group[0]] = row;
            var edits = FeedCollectionSynchronizer.Plan<object>(row.Members, members, cancellationToken);
            if (edits.Count > 0)
            {
                updates.Add(new(row, edits));
            }
        }
        return new(PlanRowEdits(projected.OfType<object>().ToArray()), updates, groupByMessageId);

        IReadOnlyList<FeedCollectionEdit<object>> PlanRowEdits(object[] expected)
        {
            return FeedCollectionSynchronizer.Plan<object>(currentRows, expected, cancellationToken,
                static row => row is MessageLoadingPlaceholderViewModel);
        }

        FoldedDanmuRowViewModel? FindExistingRow(List<int> group)
        {
            foreach (var index in group)
            {
                if (previousGroups.TryGetValue(recordsInWindow[index].Id, out var row) && previousRowsUsed.Add(row))
                {
                    return row;
                }
            }
            return null;
        }
    }

    private void ApplyScrollingRows(FeedScrollingRowsProjection plan, Func<object, MessageItemViewModel> resolve)
    {
        foldedRows = plan.GroupByMessageId;
        foreach (var group in plan.Groups)
        {
            group.Row.ApplyMembers(group.Edits, resolve);
        }
        FeedCollectionSynchronizer.ApplyEdits(ScrollingRows, plan.Edits,
            token => token is FoldedDanmuRowViewModel group ? group : resolve(token));
    }

    private Task<FeedScrollingRowsProjection?> PlanLiveScrollingRowsAsync(IReadOnlyList<MessageItemViewModel> added, int removed,
        DanmuFoldingSettings settings, CancellationToken cancellationToken)
    {
        var previousGroups = foldedRows;
        if (!settings.Enabled && previousGroups.Count == 0)
        {
            return Task.FromResult<FeedScrollingRowsProjection?>(null);
        }

        var currentRows = ScrollingRows.ToArray();
        MessageItemViewModel[] expected = [.. ScrollingItems.Skip(removed), .. added];
        var records = settings.Enabled ? expected.Select(item => item.Record).ToArray() : null;
        return Task.Run<FeedScrollingRowsProjection?>(() =>
            PlanScrollingRows(currentRows, expected, records, settings, previousGroups, cancellationToken), cancellationToken);
    }

    private void ClearFolding()
    {
        foldedRows = FrozenDictionary<string, FoldedDanmuRowViewModel>.Empty;
    }
}
