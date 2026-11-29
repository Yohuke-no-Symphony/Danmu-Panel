using Yohuke.DanmuPanel.Models.Messages;

namespace Yohuke.DanmuPanel.ViewModels;

internal sealed class DanmuFoldingContentComparer : IEqualityComparer<MessageRecord>
{
    internal static DanmuFoldingContentComparer Instance { get; } = new();

    public bool Equals(MessageRecord? first, MessageRecord? second)
    {
        return ReferenceEquals(first, second) ||
            first is not null && second is not null &&
            StringComparer.Ordinal.Equals(first.Content, second.Content) &&
            first.Emoticons.SequenceEqual(second.Emoticons);
    }

    public int GetHashCode(MessageRecord record)
    {
        var hash = new HashCode();
        hash.Add(record.Content, StringComparer.Ordinal);
        foreach (var emoticon in record.Emoticons)
        {
            hash.Add(emoticon);
        }
        return hash.ToHashCode();
    }
}
