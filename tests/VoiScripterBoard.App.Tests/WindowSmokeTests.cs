using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using VoiScripterBoard.App.Views;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Paint;

namespace VoiScripterBoard.App.Tests;

/// <summary>
/// 画面の XAML が読み込めて、新しい部品（シーンの＋、台本のタブ、範囲選択）が動くかを、画面の外に出したウィンドウで確かめる。
/// </summary>
public class WindowSmokeTests
{
    [Fact]
    public void Main_and_paint_windows_load_and_selection_works()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { Run(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Exception(error.ToString(), error);
    }

    private static T Field<T>(object o, string name) =>
        (T)o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(o)!;

    private static void Invoke(object o, string method, params object?[] args)
    {
        var m = o.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!;
        var all = m.GetParameters().Select((p, i) => i < args.Length ? args[i] : Type.Missing).ToArray();
        m.Invoke(o, all);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    private static void OffScreen(Window w)
    {
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = -30000;
        w.Top = -30000;
        w.ShowActivated = false;
        w.ShowInTaskbar = false;
    }

    private static void Run()
    {
        var app = new App();
        app.InitializeComponent();

        var main = new MainWindow();
        OffScreen(main);
        main.Show();
        var vm = main.ViewModel;
        try
        {
            var script = new ScriptBook { Name = "台本A" };
            script.Lines.Add(new ScriptLine { Kind = ScriptLineKind.Dialogue, Speaker = "めたん", Text = "やあ" });
            vm.Project.Scripts.Add(script);
            vm.Project.Scripts.Add(new ScriptBook { Name = "台本B" });
            vm.SelectedScript = script;
            vm.AddScene("シーン1");
            main.UpdateLayout();

            var tabs = (ListBox)main.FindName("ScriptTabs");
            Assert.Equal(2, tabs.Items.Count);
            Assert.Same(script, tabs.SelectedItem);
            tabs.SelectedIndex = 1;
            Assert.Equal("台本B", vm.SelectedScript!.Name);
            Assert.Single(((ListBox)main.FindName("SceneTabs")).Items);

            vm.SelectedScript = script;
            var cut = vm.CreateCut(vm.ScriptItems)!;
            main.UpdateLayout();

            // 台本の行をその場で直す（F2・ダブルクリックと同じ）
            var item = vm.ScriptItems[0];
            Invoke(main, "BeginEditLine", item);
            main.UpdateLayout();
            Assert.True(item.IsEditing);
            var list = (ListBox)main.FindName("ScriptList");
            var container = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(item);
            var editor = Descendants(container).OfType<TextBox>().Single(t => t.IsVisible);
            Assert.Equal("やあ", editor.Text);
            editor.Text = "やあ、元気？";
            Invoke(main, "CommitEdit", item);
            Assert.Equal("やあ、元気？", script.Lines[0].Text);
            Assert.True(cut.DiffersFromScript);
            main.UpdateLayout();

            // 台本の最後の「＋」と Ctrl+Enter: 最後に選んだ話者で行を足し、すぐ文を書ける
            var addButton = Descendants(list).OfType<Button>().Single(b => b.Name == "AddLineButton");
            var lines = script.Lines.Count;
            vm.LastSpeaker = "つむぎ";
            Invoke(main, "AddLineButton_Click", addButton, new RoutedEventArgs());
            Assert.Equal(lines + 1, script.Lines.Count);
            Assert.Equal("つむぎ", script.Lines[^1].Speaker);
            Assert.True(vm.ScriptItems[^1].IsEditing);
            vm.ScriptItems[^1].EditText = "続けて書く";
            Invoke(main, "CommitEdit", vm.ScriptItems[^1]);
            Assert.Equal("続けて書く", script.Lines[^1].Text);
            // 選んだ行の下に足す（Ctrl+Enter と同じ）
            list.SelectedItems.Clear();
            list.SelectedItem = vm.ScriptItems[0];
            Invoke(main, "AddLineWithLastSpeaker", false);
            Assert.Equal("つむぎ", script.Lines[1].Speaker);
            Assert.Equal(lines + 2, script.Lines.Count);
            Invoke(main, "CommitEdit", vm.ScriptItems[1]);

            var paint = new PaintWindow(vm, cut);
            OffScreen(paint);
            paint.Show();
            paint.UpdateLayout();
            var doc = Field<PaintDocument>(paint, "_doc");

            // キャンバスの端のつまみは 8 つ、キャンバスの外に並ぶ
            var handles = ((Canvas)paint.FindName("ResizeLayer")).Children.OfType<Rectangle>().Where(r => r.Name == "").ToList();
            Assert.Equal(8, handles.Count);
            Assert.All(handles, h =>
            {
                double l = Canvas.GetLeft(h), t = Canvas.GetTop(h);
                var overlapsCanvas = l < doc.Width && l + h.Width > 0 && t < doc.Height && t + h.Height > 0;
                Assert.False(overlapsCanvas);
            });
            Assert.Equal(2400, PaintWindow.SnapLength(2380, 1920, free: false));   // 1.25 画面
            Assert.Equal(2016, PaintWindow.SnapLength(2000, 1920, free: false));   // 1.05 画面（5% ごと）
            Assert.Equal(96, PaintWindow.SnapLength(10, 1920, free: false));       // 最小は 5%
            Assert.Equal(2351, PaintWindow.SnapLength(2350.6, 1920, free: true));

            // 道具ごとに左の欄が入れ替わる
            var brushes = (ListBox)paint.FindName("BrushList");
            var drawPanel = (FrameworkElement)paint.FindName("DrawPanel");
            var colorPanel = (FrameworkElement)paint.FindName("ColorPanel");
            var selectPanel = (FrameworkElement)paint.FindName("SelectPanel");
            Assert.DoesNotContain(brushes.Items.Cast<BrushItem>(), b => b.Preset.IsEraser);
            ((RadioButton)paint.FindName("EraserTool")).IsChecked = true;
            Assert.Equal("Eraser", Field<object>(paint, "_tool").ToString());
            Assert.Equal(Visibility.Visible, drawPanel.Visibility);
            Assert.Equal(Visibility.Collapsed, colorPanel.Visibility);
            // 消しゴムはブラシ一覧を出さず、軟らかい・硬いの2つから選ぶ
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)paint.FindName("BrushChooser")).Visibility);
            Assert.Equal(Visibility.Visible, ((FrameworkElement)paint.FindName("EraserChooser")).Visibility);
            Assert.True(((BrushItem)brushes.SelectedItem).Preset.IsEraser);
            ((RadioButton)paint.FindName("SoftEraser")).IsChecked = true;
            Assert.Equal(PaintWindow.SoftEraserBrush, ((BrushItem)brushes.SelectedItem).Name);
            Assert.True(Field<MyPaintBrush>(paint, "_brush").IsEraser);
            ((RadioButton)paint.FindName("HardEraser")).IsChecked = true;
            Assert.True(((BrushItem)brushes.SelectedItem).Preset.IsEraser);
            ((RadioButton)paint.FindName("BrushTool")).IsChecked = true;
            Assert.False(((BrushItem)brushes.SelectedItem).Preset.IsEraser);
            Assert.Equal(Visibility.Visible, colorPanel.Visibility);

            ((RadioButton)paint.FindName("SelectTool")).IsChecked = true;
            Assert.Equal("Rect", Field<object>(paint, "_tool").ToString());
            Assert.Equal(Visibility.Collapsed, drawPanel.Visibility);
            Assert.Equal(Visibility.Visible, selectPanel.Visibility);
            ((RadioButton)paint.FindName("LassoTool")).IsChecked = true;
            Assert.Equal("Lasso", Field<object>(paint, "_tool").ToString());
            ((RadioButton)paint.FindName("BrushTool")).IsChecked = true;
            ((RadioButton)paint.FindName("SelectTool")).IsChecked = true;
            Assert.Equal("Lasso", Field<object>(paint, "_tool").ToString()); // 前の選び方を覚えている
            ((RadioButton)paint.FindName("RectTool")).IsChecked = true;
            Assert.Equal("Rect", Field<object>(paint, "_tool").ToString());
            ((RadioButton)paint.FindName("FillTool")).IsChecked = true;
            Assert.Equal("Fill", Field<object>(paint, "_tool").ToString());
            Assert.Equal(Visibility.Visible, colorPanel.Visibility);
            ((RadioButton)paint.FindName("HandTool")).IsChecked = true;
            Assert.Equal("Hand", Field<object>(paint, "_tool").ToString());
            Assert.Equal(Visibility.Collapsed, selectPanel.Visibility);
            ((RadioButton)paint.FindName("RectTool")).IsChecked = true;
            Assert.Equal("Rect", Field<object>(paint, "_tool").ToString());

            // 図形ツール: 図形の種類を選び、確定すると今のブラシで線を描く（元に戻すと1回で消える）
            ((RadioButton)paint.FindName("ShapeTool")).IsChecked = true;
            Assert.Equal("Shape", Field<object>(paint, "_tool").ToString());
            Assert.Equal(Visibility.Visible, ((FrameworkElement)paint.FindName("ShapePanel")).Visibility);
            Assert.Equal(Visibility.Visible, drawPanel.Visibility);
            Assert.Equal(Visibility.Visible, colorPanel.Visibility);
            Assert.Equal(Visibility.Collapsed, selectPanel.Visibility);
            Assert.False(((BrushItem)brushes.SelectedItem).Preset.IsEraser);
            ((RadioButton)paint.FindName("RectangleShape")).IsChecked = true;
            Assert.Equal(ShapeKind.Rectangle, paint.CurrentShapeKind);
            var shapePoints = Field<List<Point>>(paint, "_shapePoints");
            shapePoints.AddRange([new Point(100, 100), new Point(300, 200)]);
            Invoke(paint, "UpdateShapePreview");
            Assert.Equal(Visibility.Visible, ((FrameworkElement)paint.FindName("ShapePreview")).Visibility);
            ushort ShapeAlpha(int x, int y) => doc.ActiveLayer!.Surface.ReadRaw(new Int32Rect(x, y, 1, 1), fromBackup: false)[3];
            Assert.Equal(0, ShapeAlpha(200, 100));
            paint.CommitShape();
            Assert.False(paint.IsShaping);
            Assert.True(ShapeAlpha(200, 100) > 0);
            Assert.Equal(0, ShapeAlpha(200, 150));
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)paint.FindName("ShapePreview")).Visibility);
            Invoke(paint, "Undo_Click", null, null);
            Assert.Equal(0, ShapeAlpha(200, 100));
            // 折れ線は、途中で取り消すと何も描かない
            ((RadioButton)paint.FindName("PolylineShape")).IsChecked = true;
            shapePoints.AddRange([new Point(50, 50), new Point(80, 60)]);
            Assert.True(paint.IsShaping);
            paint.CancelShape();
            Assert.False(paint.IsShaping);
            Assert.Equal(0, ShapeAlpha(65, 55));
            ((RadioButton)paint.FindName("RectTool")).IsChecked = true;

            // 表示の回転・左右反転は見た目だけ（絵の大きさは変わらない）
            paint.RotateView(5);
            paint.RotateView(5);
            Assert.Equal(10, paint.ViewAngle);
            paint.ToggleViewFlip();
            Assert.True(paint.IsViewFlipped);
            Assert.True(((System.Windows.Media.ScaleTransform)paint.FindName("StageScale")).ScaleX < 0);
            Assert.Equal(Visibility.Visible, ((FrameworkElement)paint.FindName("Toast")).Visibility);
            paint.ToggleViewFlip();
            paint.RotateView(-10);
            Assert.Equal(0, paint.ViewAngle);

            doc.Select(new Int32Rect(100, 100, 300, 200));
            var ants = (Path)paint.FindName("SelectionAnts");
            Assert.Equal(Visibility.Visible, ants.Visibility);

            Assert.True(doc.LiftSelection());
            doc.MoveFloating(new Vector(50, 0));
            var image = (Image)paint.FindName("FloatImage");
            Assert.Equal(Visibility.Visible, image.Visibility);
            Assert.Equal(150, Canvas.GetLeft(image));
            Assert.Equal(Visibility.Visible, ((Rectangle)paint.FindName("Handle2")).Visibility);

            doc.CommitFloating();
            Assert.Equal(Visibility.Collapsed, image.Visibility);
            Assert.Equal(new Int32Rect(150, 100, 300, 200), doc.SelectionRect);

            Assert.True(((ButtonBase)paint.FindName("UndoButton")).IsEnabled);
            doc.Deselect();
            Assert.Equal(Visibility.Collapsed, ants.Visibility);

            // 画像を置くと新しいレイヤーで動かしている途中になる。回転のつまみも出る
            var layers = doc.Layers.Count;
            var bmp = System.Windows.Media.Imaging.BitmapSource.Create(40, 20, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null,
                Enumerable.Repeat((byte)255, 40 * 20 * 4).ToArray(), 40 * 4);
            var recentBefore = vm.RecentImages.Items.Count;
            Assert.True(paint.PlaceImage(bmp, "置いた画像"));
            Assert.Equal(layers + 1, doc.Layers.Count);
            // 読み込んだ画像は最近の画像に入り、右下の一覧に出る
            Assert.Equal(recentBefore + 1, vm.RecentImages.Items.Count);
            Assert.Equal("置いた画像", vm.RecentImages.Items[0].Name);
            Assert.Equal(vm.RecentImages.Items.Count, ((ListBox)paint.FindName("RecentList")).Items.Count);
            Assert.True(doc.IsFloating);
            Assert.Equal(Visibility.Visible, ((FrameworkElement)paint.FindName("RotateHandle")).Visibility);
            doc.SetFloatingTransform(doc.Floating!.Bounds, 30);
            Assert.IsType<System.Windows.Media.RotateTransform>(image.RenderTransform);
            doc.CommitFloating();
            // 最近の画像から置いたときは、覚え直さない
            Assert.True(paint.PlaceRecent(vm.RecentImages.Items[0]));
            Assert.Equal(recentBefore + 1, vm.RecentImages.Items.Count);
            Assert.Equal(layers + 2, doc.Layers.Count);
            doc.CommitFloating();

            // カスタム色: 最初は白。選び直すと覚えて、今の色にもなる
            Assert.Equal(System.Windows.Media.Colors.White, paint.CustomColor(0));
            paint.SetCustomColor(2, System.Windows.Media.Color.FromRgb(255, 210, 87));
            Assert.Equal("#FFD257", App.Settings.PaintCustomColors[2]);
            Assert.Equal(PaintWindow.CustomColorCount, App.Settings.PaintCustomColors.Count);
            Assert.Equal(PaintWindow.CustomColorCount, ((Panel)paint.FindName("CustomSwatches")).Children.Count);
            Assert.Equal("#FFD257", ((TextBox)paint.FindName("ColorText")).Text);

            // [ ] は 1px ずつ（端数は整数にそろえ、最小は 0.5px）
            Assert.Equal(4, PaintWindow.StepSize(3, +1));
            Assert.Equal(3, PaintWindow.StepSize(3.4, -1));
            Assert.Equal(4, PaintWindow.StepSize(3.4, +1));
            Assert.Equal(0.5, PaintWindow.StepSize(1, -1));
            Assert.Equal(200, PaintWindow.StepSize(200, +1));
            paint.Close();

            // 話者の色を変える（台本の右クリック「選択している話者の色を変更…」）
            vm.SelectedScript = script;
            main.UpdateLayout();
            list.SelectedItems.Clear();
            list.SelectedItem = vm.ScriptItems[0];
            var selectedSpeaker = main.GetType().GetMethod("SelectedSpeaker", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, null);
            Assert.Equal("めたん", selectedSpeaker);
            vm.SetSpeakerColor("めたん", "#123456");
            Assert.Equal("#123456", vm.Project.SpeakerColors["めたん"]);
            Assert.Equal(System.Windows.Media.Color.FromRgb(0x12, 0x34, 0x56), ((System.Windows.Media.SolidColorBrush)vm.ScriptItems[0].AccentBrush).Color);

            // スタート画面: 「新規作成」で閉じる。台本を選ぶなど絵コンテが変わったときも閉じる
            main.ShowStartScreen();
            main.UpdateLayout();
            Assert.True(main.IsStartScreenVisible);
            Invoke(main, "StartNew_Click", null, new RoutedEventArgs());
            Assert.False(main.IsStartScreenVisible);
            main.ShowStartScreen();
            vm.SelectedScript = vm.Project.Scripts[1];
            Assert.False(main.IsStartScreenVisible);
            // 「次回からこの画面を省略する」は設定に残る
            main.ShowStartScreen();
            ((CheckBox)main.FindName("SkipStartCheck")).IsChecked = true;
            Assert.False(App.Settings.ShowStartScreen);
            ((CheckBox)main.FindName("SkipStartCheck")).IsChecked = false;
            Assert.True(App.Settings.ShowStartScreen);
            main.HideStartScreen();
        }
        finally
        {
            vm.Close();
            main.Hide();
        }
    }
}
