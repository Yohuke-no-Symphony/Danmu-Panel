using Yohuke.DanmuPanel.Models.Messages;

namespace Yohuke.DanmuPanel.ViewModels;

internal static class DanmuFoldingProjector
{
    internal static IReadOnlyList<List<int>> FindGroups(IReadOnlyList<MessageRecord> records, DanmuFoldingSettings settings,
        CancellationToken cancellationToken)
    {
        if (!settings.Enabled || records.Count < settings.MinimumCount)
        {
            return [];
        }

        var window = TimeSpan.FromSeconds(settings.WindowSeconds);
        var latestStarts = new Dictionary<MessageRecord, int>(DanmuFoldingContentComparer.Instance);
        var starts = new int?[records.Count];
        var counts = new int[records.Count];
        for (var index = 0; index < records.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var record = records[index];
            if (record.Kind != MessageKind.Danmu || record.IsPinned || string.IsNullOrWhiteSpace(record.Content))
            {
                continue;
            }

            if (!latestStarts.TryGetValue(record, out var start) || record.Time - records[start].Time > window)
            {
                start = index;
                latestStarts[record] = start;
            }
            starts[index] = start;
            counts[start]++;
        }

        var groups = new List<List<int>>();
        var groupsByStart = new Dictionary<int, List<int>>();
        for (var index = 0; index < starts.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (starts[index] is not { } start || counts[start] < settings.MinimumCount)
            {
                continue;
            }

            if (index == start)
            {
                var group = new List<int>(counts[start]);
                groups.Add(group);
                groupsByStart.Add(start, group);
            }
            groupsByStart[start].Add(index);
        }
        return groups;
    }
}
