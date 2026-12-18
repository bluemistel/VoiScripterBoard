using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.App.Views;

/// <summary>ブラシ一覧の1行。区分（ペン系・ブラシ系）は利用者が変えられる。</summary>
public sealed partial class BrushItem(BrushPreset preset, BrushKind kind) : ObservableObject
{
    public BrushPreset Preset { get; } = preset;

    public string Name => Preset.Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KindLabel))]
    private BrushKind _kind = kind;

    public string KindLabel => Kind switch
    {
        BrushKind.Pen => "ペン",
        BrushKind.Eraser => "消しゴム",
        _ => "ブラシ",
    };
}

/// <summary>ブラシ一覧（並べ替え・区分・道具ごとの絞り込み）。</summary>
public partial class PaintWindow
{
    private readonly ObservableCollection<BrushItem> _brushItems = [];
    private ICollectionView? _brushView;
    private bool _listForEraser;          // 一覧を消しゴム用（すべてのブラシ）に絞っているか
    private Point? _brushDragStart;
    private BrushItem? _brushDragItem;

    private BrushPreset? CurrentPreset => (BrushList.SelectedItem as BrushItem)?.Preset;

    private void LoadBrushes()
    {
        var settings = App.Settings;
        var presets = BrushLibrary.Arrange(BrushLibrary.Load(), settings.PaintBrushOrder);
        foreach (var p in presets) _brushItems.Add(new BrushItem(p, KindOf(p)));
        _brushView = CollectionViewSource.GetDefaultView(_brushItems);
        _brushView.Filter = o => _listForEraser ? IsEraserChoice((BrushItem)o) : ((BrushItem)o).Kind != BrushKind.Eraser;
        BrushList.ItemsSource = _brushView;
    }

    private static BrushKind KindOf(BrushPreset preset)
    {
        if (preset.IsEraser) return BrushKind.Eraser;
        return App.Settings.PaintBrushKinds.TryGetValue(preset.Name, out var saved) && Enum.TryParse<BrushKind>(saved, out var kind)
            && kind != BrushKind.Eraser ? kind : preset.DefaultKind;
    }

    private IEnumerable<BrushItem> VisibleBrushes => _brushView?.Cast<BrushItem>() ?? [];

    // ----- 消しゴム（軟らかい・硬い の2種類だけ） -----

    /// <summary>軟らかい消しゴムに使うブラシ（エアブラシの形で消す）。</summary>
    public const string SoftEraserBrush = "エアブラシ";

    private BrushItem? HardEraserItem => _brushItems.FirstOrDefault(b => b.Kind == BrushKind.Eraser);

    private BrushItem? SoftEraserItem => _brushItems.FirstOrDefault(b => b.Name == SoftEraserBrush) ?? HardEraserItem;

    private bool IsEraserChoice(BrushItem item) => ReferenceEquals(item, HardEraserItem) || ReferenceEquals(item, SoftEraserItem);

    private bool _settingEraser;

    private void EraserKind_Checked(object sender, RoutedEventArgs e)
    {
        if (_settingEraser || _brushView is null || _tool != PaintTool.Eraser) return;
        var item = sender == SoftEraser ? SoftEraserItem : HardEraserItem;
        if (item is not null) BrushList.SelectedItem = item;
    }

    /// <summary>道具に合わせて一覧を絞り、その道具で前に使ったブラシを選ぶ。消しゴムのときは一覧を出さず、2種類から選ぶ。</summary>
    private void ShowBrushesFor(bool eraser)
    {
        if (_brushView is null) return;
        if (_listForEraser != eraser)
        {
            _listForEraser = eraser;
            _brushView.Refresh();
        }
        BrushChooser.Visibility = eraser ? Visibility.Collapsed : Visibility.Visible;
        EraserChooser.Visibility = eraser ? Visibility.Visible : Visibility.Collapsed;
        BrushItem? item;
        if (eraser)
        {
            var soft = App.Settings.PaintEraserName == SoftEraserBrush && SoftEraserItem is not null;
            item = soft ? SoftEraserItem : HardEraserItem ?? SoftEraserItem;
            _settingEraser = true;
            (soft ? SoftEraser : HardEraser).IsChecked = true;
            _settingEraser = false;
        }
        else
        {
            item = VisibleBrushes.FirstOrDefault(b => b.Name == App.Settings.PaintBrushName) ?? VisibleBrushes.FirstOrDefault();
        }
        if (item is not null && !ReferenceEquals(BrushList.SelectedItem, item)) BrushList.SelectedItem = item;
        else
        {
            ApplyBrushOverrides();
            LoadPressure();
        }
    }

    /// <summary>筆圧の設定を覚える名前（ブラシは共通、消しゴムは種類ごと）。</summary>
    private string? PressureKey => _tool == PaintTool.Eraser ? CurrentPreset?.Name : null;

    private bool _loadingPressure;

    /// <summary>今の道具（消しゴムなら種類）で覚えている筆圧の設定を出す。</summary>
    private void LoadPressure()
    {
        var s = App.Settings;
        var value = PressureKey is { } key ? s.PaintEraserPressures.TryGetValue(key, out var v) ? v : s.PaintPressureSize : s.PaintPressureSize;
        _loadingPressure = true;
        PressureSlider.Value = value;
        _loadingPressure = false;
        PressureSlider_ValueChanged(PressureSlider, new RoutedPropertyChangedEventArgs<double>(value, value));
    }

    private void SavePressure(double value)
    {
        if (_loadingPressure) return;
        if (PressureKey is { } key) App.Settings.PaintEraserPressures[key] = value;
        else App.Settings.PaintPressureSize = value;
    }

    /// <summary>P / B キー: その区分で最後に使ったブラシにする。</summary>
    private void SelectBrushKind(BrushKind kind)
    {
        // 図形ツールのときは、図形のままブラシだけを切り替える
        if (_tool != PaintTool.Shape) SetTool(PaintTool.Brush);
        var last = kind == BrushKind.Pen ? App.Settings.PaintLastPen : App.Settings.PaintLastBrush;
        var item = VisibleBrushes.FirstOrDefault(b => b.Kind == kind && b.Name == last)
            ?? VisibleBrushes.FirstOrDefault(b => b.Kind == kind);
        if (item is null)
        {
            ShowHint(kind == BrushKind.Pen ? "ペン系のブラシがありません（一覧の右クリックで区分を変えられます）" : "ブラシ系のブラシがありません");
            return;
        }
        BrushList.SelectedItem = item;
        BrushList.ScrollIntoView(item);
        ShowHint($"{item.KindLabel}: {item.Name}");
    }

    /// <summary>選んだブラシを、道具ごと・区分ごとの「最後に使ったブラシ」として覚える。</summary>
    private void RememberBrush(BrushItem item)
    {
        var s = App.Settings;
        if (_tool == PaintTool.Eraser)
        {
            s.PaintEraserName = item.Name;
            return;
        }
        s.PaintBrushName = item.Name;
        if (item.Kind == BrushKind.Pen) s.PaintLastPen = item.Name;
        else if (item.Kind == BrushKind.Brush) s.PaintLastBrush = item.Name;
    }

    /// <summary>太さを覚えるときの名前。消しゴム（軟らかい）は、エアブラシで描くときと別に覚える。</summary>
    private string SizeKey(BrushPreset preset) =>
        _tool == PaintTool.Eraser && !preset.IsEraser ? "消しゴム:" + preset.Name : preset.Name;

    private void SaveBrushOrder() => App.Settings.PaintBrushOrder = _brushItems.Select(b => b.Name).ToList();

    private void MoveBrush(BrushItem item, int newIndex)
    {
        var old = _brushItems.IndexOf(item);
        newIndex = Math.Clamp(newIndex, 0, _brushItems.Count - 1);
        if (old < 0 || old == newIndex) return;
        _brushItems.Move(old, newIndex);
        SaveBrushOrder();
        BrushList.SelectedItem = item;
    }

    // ----- ドラッグで並べ替え -----

    private BrushItem? BrushItemAt(object source) =>
        source is DependencyObject d && ItemsControl.ContainerFromElement(BrushList, d) is ListBoxItem container
            ? container.DataContext as BrushItem
            : null;

    private void BrushList_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _brushDragItem = BrushItemAt(e.OriginalSource);
        _brushDragStart = _brushDragItem is null ? null : e.GetPosition(BrushList);
    }

    private void BrushList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_brushDragStart is not { } start || _brushDragItem is not { } item || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(BrushList) - start;
        if (Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance && Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance) return;
        _brushDragStart = null;
        DragDrop.DoDragDrop(BrushList, new DataObject(typeof(BrushItem), item), DragDropEffects.Move);
    }

    private void BrushList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(BrushItem)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void BrushList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(BrushItem)) is not BrushItem item) return;
        var target = BrushItemAt(e.OriginalSource);
        // 一覧の下の余白に落としたら、いちばん後ろへ
        MoveBrush(item, target is null ? _brushItems.Count - 1 : _brushItems.IndexOf(target));
        e.Handled = true;
    }

    // ----- 右クリック -----

    private void BrushList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var item = BrushList.SelectedItem as BrushItem;
        var canChange = item is not null && item.Kind != BrushKind.Eraser;
        KindPenMenu.IsEnabled = canChange && item!.Kind != BrushKind.Pen;
        KindBrushMenu.IsEnabled = canChange && item!.Kind != BrushKind.Brush;
    }

    private void SetKind(BrushKind kind)
    {
        if (BrushList.SelectedItem is not BrushItem item || item.Kind == BrushKind.Eraser) return;
        item.Kind = kind;
        if (kind == item.Preset.DefaultKind) App.Settings.PaintBrushKinds.Remove(item.Name);
        else App.Settings.PaintBrushKinds[item.Name] = kind.ToString();
        RememberBrush(item);
    }

    private void KindPen_Click(object sender, RoutedEventArgs e) => SetKind(BrushKind.Pen);

    private void KindBrush_Click(object sender, RoutedEventArgs e) => SetKind(BrushKind.Brush);

    private void BrushUp_Click(object sender, RoutedEventArgs e) => MoveVisible(-1);

    private void BrushDown_Click(object sender, RoutedEventArgs e) => MoveVisible(+1);

    /// <summary>見えている一覧の中で、1つ上（下）のブラシと入れ替える。</summary>
    private void MoveVisible(int delta)
    {
        if (BrushList.SelectedItem is not BrushItem item) return;
        var visible = VisibleBrushes.ToList();
        var i = visible.IndexOf(item) + delta;
        if (i < 0 || i >= visible.Count) return;
        MoveBrush(item, _brushItems.IndexOf(visible[i]));
    }

    private void BrushReset_Click(object sender, RoutedEventArgs e)
    {
        var selected = (BrushList.SelectedItem as BrushItem)?.Name;
        App.Settings.PaintBrushOrder = [];
        App.Settings.PaintBrushKinds.Clear();
        _brushItems.Clear();
        foreach (var p in BrushLibrary.Load()) _brushItems.Add(new BrushItem(p, KindOf(p)));
        BrushList.SelectedItem = VisibleBrushes.FirstOrDefault(b => b.Name == selected) ?? VisibleBrushes.FirstOrDefault();
    }
}
