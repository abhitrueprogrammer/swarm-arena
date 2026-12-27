using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Arena.Desktop.ViewModel;

namespace Arena.Desktop.Views.Controls;

public partial class EventFeedView : UserControl
{
    public EventFeedView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>
    /// Subscribe/unsubscribe from the ViewModel's <c>FilteredItems.CollectionChanged</c>
    /// to trigger <see cref="ScrollToLatest"/> when new items arrive.
    /// </summary>
    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is EventFeedViewModel oldVm)
        {
            oldVm.FilteredItems.CollectionChanged -= OnFilteredItemsChanged;
        }

        if (e.NewValue is EventFeedViewModel newVm)
        {
            newVm.FilteredItems.CollectionChanged += OnFilteredItemsChanged;
        }

    }

    /// <summary>
    /// Calls <see cref="ScrollToLatest"/> when items are added and <c>AutoScroll</c> is enabled.
    /// </summary>
    private void OnFilteredItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add)
        {
            ScrollToLatest();
        }
    }

    /// <summary>
    /// Scrolls <c>FeedList</c> to the last item in <c>FilteredItems</c>.
    /// </summary>
    private void ScrollToLatest()
    {
        if (FeedList.Items.Count > 0 && DataContext is EventFeedViewModel vm && vm.AutoScroll)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (FeedList.Items.Count > 0 && vm.AutoScroll)
                {
                    FeedList.ScrollIntoView(FeedList.Items[^1]);
                }
            });
        }
    }
}
