namespace Arena.Desktop.Models;

/// <summary>
/// Semantic category for an <see cref="EventFeedItem"/>.
/// Matches triggers in <c>EventFeedView.xaml</c> (notably <see cref="Warning"/>).
/// </summary>
public enum EventFeedCategory
{
    Info,
    Kill,
    Match,
    Warning,
    Cancelled
}

/// <summary>
/// Active filter chip in the event feed.
/// Names match <c>CommandParameter</c> values in <c>EventFeedView.xaml</c>.
/// </summary>
public enum EventFeedFilter
{
    All,
    Mine,
    KillsAndMatches,
    Warnings
}

/// <summary>
/// Display item bound in <c>EventFeedView.xaml</c> (<c>Tick</c>, <c>Text</c>, <c>Category</c>, <c>IsMine</c>).
/// </summary>
public sealed record EventFeedItem(
    int Tick,
    string Text,
    EventFeedCategory Category,
    bool IsMine);
