using System.Collections.ObjectModel;

namespace Yohuke.DanmuPanel.ViewModels;

internal sealed class FoldedDanmuRowViewModel : FeedRowViewModel
{
    private const int MAX_AVATAR_COUNT = 10;
    private readonly FeedCollection<MessageItemViewModel> members = new();
    private IReadOnlyList<MessageItemViewModel> avatarSenders = [];
    private int senderCount;
    private bool hasSpecialAttention;

    internal FoldedDanmuRowViewModel()
    {
        Members = new(members);
    }

    public ReadOnlyObservableCollection<MessageItemViewModel> Members { get; }
    public MessageItemViewModel Representative => members[0];
    public int Count => members.Count;
    public int SenderCount => senderCount;
    public IReadOnlyList<MessageItemViewModel> AvatarSenders => avatarSenders;
    public bool HasSpecialAttention => hasSpecialAttention;

    internal void ApplyMembers(IReadOnlyList<FeedCollectionEdit<object>> edits, Func<object, MessageItemViewModel> resolve)
    {
        var previousRepresentative = members.FirstOrDefault();
        var previousCount = Count;
        FeedCollectionSynchronizer.ApplyEdits(members, edits, resolve);
        RefreshSenders();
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

    private void RefreshSenders()
    {
        var userUids = new HashSet<long>();
        var usersWithoutUid = new HashSet<string>(StringComparer.Ordinal);
        var avatars = new List<MessageItemViewModel>(MAX_AVATAR_COUNT);
        foreach (var member in members)
        {
            var isNewSender = member.UserUid > 0 ? userUids.Add(member.UserUid) : usersWithoutUid.Add(member.Record.UserName);
            if (isNewSender && avatars.Count < MAX_AVATAR_COUNT)
            {
                avatars.Add(member);
            }
        }
        if (!avatarSenders.SequenceEqual(avatars))
        {
            SetProperty(ref avatarSenders, avatars, nameof(AvatarSenders));
        }
        SetProperty(ref senderCount, userUids.Count + usersWithoutUid.Count, nameof(SenderCount));
    }

    internal void RefreshSpecialAttention()
    {
        SetProperty(ref hasSpecialAttention, members.Any(item => item.IsSpecialAttention), nameof(HasSpecialAttention));
    }
}
