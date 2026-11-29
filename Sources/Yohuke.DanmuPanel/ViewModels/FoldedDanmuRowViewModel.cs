using System.Collections.ObjectModel;

namespace Yohuke.DanmuPanel.ViewModels;

internal sealed class FoldedDanmuRowViewModel : FeedRowViewModel
{
    private readonly FeedCollection<MessageItemViewModel> members = new();
    private bool hasSpecialAttention;

    internal FoldedDanmuRowViewModel()
    {
        Members = new(members);
    }

    public ReadOnlyObservableCollection<MessageItemViewModel> Members { get; }
    public MessageItemViewModel Representative => members[0];
    public int Count => members.Count;
    public bool HasSpecialAttention => hasSpecialAttention;

    internal void ApplyMembers(IReadOnlyList<FeedCollectionEdit<object>> edits, Func<object, MessageItemViewModel> resolve)
    {
        var previousRepresentative = members.FirstOrDefault();
        var previousCount = Count;
        FeedCollectionSynchronizer.ApplyEdits(members, edits, resolve);
        if (!ReferenceEquals(previousRepresentative, Representative))
        {
            OnPropertyChanged(nameof(Representative));
        }
        if (previousCount != Count)
        {
            OnPropertyChanged(nameof(Count));
        }
        RefreshSpecialAttention();
    }

    internal void RefreshSpecialAttention()
    {
        SetProperty(ref hasSpecialAttention, members.Any(item => item.IsSpecialAttention), nameof(HasSpecialAttention));
    }
}
