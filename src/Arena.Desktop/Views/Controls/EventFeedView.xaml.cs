using System.Collections.Specialized;
using System.Windows.Controls;
using System.Windows.Threading;
using Arena.Desktop.ViewModel;
namespace Arena.Desktop.Views.Controls;
public partial class EventFeedView : UserControl
{
    private bool _scrollPending;

    public EventFeedView()
    {
        InitializeComponent();

        // microsoft in their graciousness have made it so that .CollectionChanged is only available through explicit interface implementation 
        //        event NotifyCollectionChangedEventHandler? INotifyCollectionChanged.CollectionChanged
        ((INotifyCollectionChanged)FeedList.Items).CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add)
            {
                ScheduleScrollToLatest();
            }
        };
    }

    private void ScheduleScrollToLatest()
    {
        if (_scrollPending || FeedList.Items.Count == 0 || DataContext is not EventFeedViewModel { AutoScroll: true })
            return;

        _scrollPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _scrollPending = false;
            if (FeedList.Items.Count > 0 && DataContext is EventFeedViewModel { AutoScroll: true })
            {
                FeedList.ScrollIntoView(FeedList.Items[^1]);
            }
        });
    }
}