using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using VoiScripterBoard.App.Services;

namespace VoiScripterBoard.App.Views;

/// <summary>
/// 右下の「最近の画像」: キャンバスに読み込んだ画像を絵コンテを閉じるまで覚えておき、すぐ使い回す。
/// ここから置いた画像は、覚え直さない（並びも変えない）。
/// </summary>
public partial class PaintWindow
{
    private Point? _recentDragStart;
    private RecentImage? _recentDragItem;

    private RecentImageStore Recent => _vm.RecentImages;

    private void InitRecentImages()
    {
        RecentList.ItemsSource = Recent.Items;
        Recent.Items.CollectionChanged += Recent_CollectionChanged;
        Closed += (_, _) => Recent.Items.CollectionChanged -= Recent_CollectionChanged;
        UpdateRecentEmpty();
    }

    private void Recent_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateRecentEmpty();

    private void UpdateRecentEmpty()
    {
        var empty = Recent.Items.Count == 0;
        RecentEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ClearRecentButton.IsEnabled = !empty;
    }

    /// <summary>最近の画像を新しいレイヤーに置く。at を渡すとそこを中心にする（なければキャンバスの中央）。</summary>
    public bool PlaceRecent(RecentImage item, Point? at = null)
    {
        if (RecentImageStore.Load(item) is not { } image)
        {
            ShowHint("画像を読めませんでした。一覧から外します");
            Recent.Remove(item);
            return false;
        }
        Activate();
        return PlaceImage(image, item.Name, remember: false, at: at);
    }

    private RecentImage? RecentAt(object source) =>
        source is DependencyObject d && ItemsControl.ContainerFromElement(RecentList, d) is ListBoxItem container
            ? container.DataContext as RecentImage
            : null;

    private void RecentList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RecentAt(e.OriginalSource) is { } item) PlaceRecent(item);
    }

    private void RecentPlace_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is RecentImage item) PlaceRecent(item);
    }

    private void RecentRemove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is RecentImage item) Recent.Remove(item);
    }

    private void RecentList_KeyDown(object sender, KeyEventArgs e)
    {
        if (RecentList.SelectedItem is not RecentImage item) return;
        if (e.Key is Key.Delete or Key.Back)
        {
            Recent.Remove(item);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            PlaceRecent(item);
            e.Handled = true;
        }
    }

    private void ClearRecent_Click(object sender, RoutedEventArgs e)
    {
        if (Recent.Items.Count == 0) return;
        if (MessageBox.Show(this, "最近の画像をすべて一覧から外しますか？\n（置いた絵はそのまま残ります）", "最近の画像",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            Recent.Clear();
    }

    // ----- キャンバスへドラッグして置く -----

    private void RecentList_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _recentDragItem = RecentAt(e.OriginalSource);
        _recentDragStart = _recentDragItem is null ? null : e.GetPosition(RecentList);
    }

    private void RecentList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_recentDragStart is not { } start || _recentDragItem is not { } item || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(RecentList) - start;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _recentDragStart = null;
        _recentDragItem = null;
        DragDrop.DoDragDrop(RecentList, new DataObject(typeof(RecentImage), item), DragDropEffects.Copy);
    }
}
