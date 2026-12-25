using System.Windows;
using System.Windows.Controls;
using Arena.Desktop.Models;
using Arena.Desktop.ViewModel;

namespace Arena.Desktop.Views.Controls;

public partial class EntityRosterView : UserControl
{
    public static readonly DependencyProperty SelectedEntityIdProperty =
    DependencyProperty.Register(
        nameof(SelectedEntityId),
        typeof(int?),
        typeof(EntityRosterView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedEntityIdChanged));
    public int? SelectedEntityId
    {
        get => (int?)GetValue(SelectedEntityIdProperty);
        set => SetValue(SelectedEntityIdProperty, value);
    }
    private bool _syncingSelectedEntityId;

    public EntityRosterView()
    {
        InitializeComponent();
    }
    private static void OnSelectedEntityIdChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
          => ((EntityRosterView)d).SyncSelection();


    private void OnSlotSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelectedEntityId)
            return;

        if (SlotList.SelectedItem is OwnedEntityState bot)
        {
            SetCurrentValue(SelectedEntityIdProperty, (int?)bot.EntityId);
        }
    }
    private void OnCardStrategyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelectedEntityId || DataContext is not EntityRosterViewModel vm || CardHost.DataContext is not OwnedEntityState bot)
            return;

        if (CardStrategy.SelectedValue is string id && id != bot.StrategyId)
        {
            vm.SetEntityStrategy(bot, id);
        }
    }
    private void SyncSelection()
    {
        var matchedEntity = SelectedEntityId is int id && DataContext is EntityRosterViewModel vm
            ? vm.OwnedEntities.FirstOrDefault(e => e.EntityId == id)
            : null;

        _syncingSelectedEntityId = true;
        try
        {
            SlotList.SelectedItem = matchedEntity;
            CardHost.DataContext = matchedEntity;
        }
        finally
        {
            _syncingSelectedEntityId = false;
        }
    }
}
