using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using VoiScripterBoard.App.Services;
using VoiScripterBoard.App.ViewModels;
using VoiScripterBoard.Core.Models;
using VoiScripterBoard.Core.Script;

namespace VoiScripterBoard.App.Views;

/// <summary>左の台本エリアの編集（セリフの追加・文を直す・話者・並べ替え・削除）と、台本の作成・書き出し。</summary>
public partial class MainWindow
{
    private List<ScriptLineItem> SelectedLineItems() =>
        ScriptList.SelectedItems.OfType<ScriptLineItem>().OrderBy(i => i.Index).ToList();

    private List<ScriptLine> SelectedLines() => SelectedLineItems().Select(i => i.Line).ToList();

    // ----- キー -----

    private void ScriptList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return; // 文を直している途中
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        switch (key)
        {
            case Key.Enter when mods == ModifierKeys.Control:
                AddLineWithLastSpeaker();
                break;
            case Key.Enter when mods == ModifierKeys.Shift:
                AppendSelectionToCut();
                break;
            case Key.Enter when mods == ModifierKeys.None:
                CreateCutFromSelection();
                break;
            case Key.F2 when mods == ModifierKeys.None:
                BeginEditLine();
                break;
            case Key.Delete when mods == ModifierKeys.None:
                DeleteSelectedLines();
                break;
            case Key.Up when mods == ModifierKeys.Alt:
                MoveSelectedLines(-1);
                break;
            case Key.Down when mods == ModifierKeys.Alt:
                MoveSelectedLines(+1);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void ScriptList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(ScriptList, d) is ListBoxItem { DataContext: ScriptLineItem item })
        {
            BeginEditLine(item);
            e.Handled = true;
        }
    }

    // ----- 右クリック -----

    private void ScriptList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var selected = SelectedLineItems();
        var hasSel = selected.Count > 0;
        EditLineMenu.IsEnabled = selected.Count == 1;
        SpeakerMenu.IsEnabled = LineUpMenu.IsEnabled = LineDownMenu.IsEnabled = DeleteLineMenu.IsEnabled = hasSel;
        AddLineMenu.Header = hasSel ? "セリフを追加（選んだ行の下）" : "セリフを追加（最後に）";
        FillSpeakerMenu(AddLineMenu, speaker => AddLine(speaker));
        var next = ViewModel.SpeakerForNewLine();
        AddSameSpeakerMenu.Header = next is null ? "話者を決めて行を足す…" : $"「{next}」の行を足す";
        FillSpeakerMenu(SpeakerMenu, speaker => ViewModel.SetSpeaker(SelectedLines(), speaker), current: selected.Count == 1 ? selected[0].Line : null);
    }

    /// <summary>話者の一覧（今の台本の話者・ほかの話者・ト書き・新しい話者…）をメニューに並べる。null はト書き。</summary>
    private void FillSpeakerMenu(MenuItem menu, Action<string?> pick, ScriptLine? current = null)
    {
        menu.Items.Clear();
        foreach (var name in ViewModel.SpeakerCandidates().Take(30))
        {
            var item = new MenuItem { Header = name, IsCheckable = false, IsChecked = current is { IsDirection: false } && current.Speaker == name };
            item.Click += (_, _) => pick(name);
            menu.Items.Add(item);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var direction = new MenuItem { Header = "ト書き", IsChecked = current?.IsDirection == true };
        direction.Click += (_, _) => pick(null);
        menu.Items.Add(direction);
        menu.Items.Add(new Separator());
        var other = new MenuItem { Header = "話者を追加…" };
        other.Click += (_, _) =>
        {
            if (AskSpeakerName() is { } name) pick(name);
        };
        menu.Items.Add(other);
        // 話者のバッジから開いたときはその行の話者、右クリックからは選んでいる行の話者
        var speaker = current is null ? SelectedSpeaker() : current.IsDirection ? null : current.Speaker;
        var color = new MenuItem { Header = "選択している話者の色を変更…", IsEnabled = speaker is not null };
        color.Click += (_, _) =>
        {
            if (speaker is not null) ChangeSpeakerColor(speaker);
        };
        menu.Items.Add(color);
    }

    /// <summary>選んでいる行の話者（1人にそろっているときだけ。ト書きは除く）。</summary>
    private string? SelectedSpeaker()
    {
        var speakers = SelectedLineItems().Where(i => !i.Line.IsDirection).Select(i => i.Line.Speaker).Distinct().ToList();
        return speakers.Count == 1 ? speakers[0] : null;
    }

    private void ChangeSpeakerColor(string speaker)
    {
        var current = SpeakerPalette.ColorFor(speaker, ViewModel.Project.SpeakerColors);
        if (ColorPickerDialog.Show(this, current, $"{speaker}の色") is { } c) ViewModel.SetSpeakerColor(speaker, ColorPickerDialog.Hex(c));
    }

    /// <summary>新しい話者の名前を聞く（やめたら null）。</summary>
    private string? AskSpeakerName()
    {
        var name = InputDialog.Show(this, "話者を追加", "話者の名前", "");
        return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
    }

    // ----- 行の追加・直す・話者・並べ替え・削除 -----

    /// <summary>選んだ行の下（なければ最後）に、その話者の行を足して、すぐ文を直せるようにする。</summary>
    private void AddLine(string? speaker, bool atEnd = false)
    {
        ViewModel.LastSpeaker = speaker ?? ScriptLine.DirectionSpeaker;
        var selected = atEnd ? [] : SelectedLineItems();
        var index = selected.Count > 0 ? selected[^1].Index + 1 : ViewModel.ScriptItems.Count;
        var line = ViewModel.InsertLine(index, speaker);
        if (ViewModel.ScriptItems.FirstOrDefault(i => i.Line == line) is { } item) BeginEditLine(item);
    }

    /// <summary>
    /// 最後に選んだ話者で行を足す（Ctrl+Enter は選んだ行の下、＋ボタンは最後）。
    /// 話者がまだ1人もいなければ名前を聞く。
    /// </summary>
    private void AddLineWithLastSpeaker(bool atEnd = false)
    {
        var speaker = ViewModel.SpeakerForNewLine() ?? AskSpeakerName();
        if (speaker is null) return;
        AddLine(speaker == ScriptLine.DirectionSpeaker ? null : speaker, atEnd);
    }

    private void AddSameSpeaker_Click(object sender, RoutedEventArgs e) => AddLineWithLastSpeaker();

    private void AddLineButton_Click(object sender, RoutedEventArgs e) => AddLineWithLastSpeaker(atEnd: true);

    private void AddLineButton_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
        var speaker = ViewModel.SpeakerForNewLine();
        ((FrameworkElement)sender).ToolTip = speaker is null
            ? "話者の名前を決めて、最後に台詞を足す"
            : $"「{speaker}」の行を最後に足す（Ctrl+Enter で選んだ行の下に足す）";
    }

    // ----- 話者のバッジ（クリックで話者を選ぶ） -----

    private void SpeakerBadge_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ScriptLineItem item } badge) return;
        e.Handled = true;
        var menu = new ContextMenu { PlacementTarget = badge, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var root = new MenuItem();
        FillSpeakerMenu(root, speaker => ViewModel.SetSpeaker([item.Line], speaker), current: item.Line);
        foreach (var child in root.Items.Cast<object>().ToList())
        {
            root.Items.Remove(child);
            menu.Items.Add(child);
        }
        menu.IsOpen = true;
    }

    private void EditLine_Click(object sender, RoutedEventArgs e) => BeginEditLine();

    private void BeginEditLine(ScriptLineItem? item = null)
    {
        item ??= SelectedLineItems().FirstOrDefault();
        if (item is null) return;
        foreach (var other in ViewModel.ScriptItems.Where(i => i.IsEditing && i != item)) CommitEdit(other);
        ScriptList.SelectedItems.Clear();
        ScriptList.SelectedItem = item;
        ScriptList.ScrollIntoView(item);
        item.EditText = item.Line.Text;
        item.IsEditing = true;
    }

    private void LineEditor_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBox box || !box.IsVisible) return;
        // 表示されたらすぐ打てるように、カーソルを文の最後に置く
        Dispatcher.BeginInvoke(() =>
        {
            box.Focus();
            box.CaretIndex = box.Text.Length;
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void LineEditor_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: ScriptLineItem item }) return;
        if (e.Key == Key.Escape)
        {
            item.IsEditing = false;
            FocusLine(item.Line);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            var line = item.Line;
            CommitEdit(item);
            FocusLine(line);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            // 確定して、すぐ下に次の行を足す（続けて書ける）
            var line = item.Line;
            CommitEdit(item);
            FocusLine(line);
            AddLineWithLastSpeaker();
            e.Handled = true;
        }
    }

    private void LineEditor_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox { DataContext: ScriptLineItem { IsEditing: true } item }) CommitEdit(item);
    }

    private void CommitEdit(ScriptLineItem item)
    {
        if (!item.IsEditing) return;
        item.IsEditing = false;
        ViewModel.EditLineText(item.Line, item.EditText);
    }

    /// <summary>（表示を作り直したあと）その行を選んで、キーボードで続けて操作できるようにする。</summary>
    private void FocusLine(ScriptLine line)
    {
        if (ViewModel.ScriptItems.FirstOrDefault(i => i.Line == line) is not { } item) return;
        ScriptList.SelectedItems.Clear();
        ScriptList.SelectedItem = item;
        ScriptList.ScrollIntoView(item);
        ScriptList.UpdateLayout();
        if (ScriptList.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem container) container.Focus();
    }

    private void SelectLines(IReadOnlyCollection<ScriptLine> lines)
    {
        ScriptList.SelectedItems.Clear();
        foreach (var item in ViewModel.ScriptItems.Where(i => lines.Contains(i.Line))) ScriptList.SelectedItems.Add(item);
        if (lines.Count > 0) FocusFirstSelected();
    }

    private void FocusFirstSelected()
    {
        if (ScriptList.SelectedItem is not ScriptLineItem item) return;
        ScriptList.ScrollIntoView(item);
        ScriptList.UpdateLayout();
        if (ScriptList.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem container) container.Focus();
    }

    private void LineUp_Click(object sender, RoutedEventArgs e) => MoveSelectedLines(-1);

    private void LineDown_Click(object sender, RoutedEventArgs e) => MoveSelectedLines(+1);

    private void MoveSelectedLines(int delta)
    {
        var lines = SelectedLines();
        if (ViewModel.MoveLines(lines, delta)) SelectLines(lines);
    }

    private void DeleteLines_Click(object sender, RoutedEventArgs e) => DeleteSelectedLines();

    private void DeleteSelectedLines()
    {
        var items = SelectedLineItems();
        if (items.Count == 0) return;
        var used = items.Count(i => i.IsUsed);
        var msg = used > 0
            ? $"{items.Count} 行を削除しますか？\nうち {used} 行はカットに使っています（カットの文はそのまま残ります）。"
            : $"{items.Count} 行を削除しますか？";
        if (MessageBox.Show(this, msg, "行を削除", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        var next = items[^1].Index + 1 < ViewModel.ScriptItems.Count ? ViewModel.ScriptItems[items[^1].Index + 1].Line : null;
        ViewModel.DeleteLines(items.Select(i => i.Line).ToList());
        if (next is not null) FocusLine(next);
    }

    // ----- 台本を作る -----

    private void ScriptAdd_Click(object sender, RoutedEventArgs e)
    {
        ScriptAddButton.ContextMenu.PlacementTarget = ScriptAddButton;
        ScriptAddButton.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        ScriptAddButton.ContextMenu.IsOpen = true;
    }

    private void NewScript_Click(object sender, RoutedEventArgs e)
    {
        var name = InputDialog.Show(this, "新しい台本", "台本の名前", ViewModel.NextScriptName());
        if (name is null) return;
        ViewModel.NewScript(name);
        ViewModel.StatusMessage = "新しい台本を作りました。台本の欄を右クリックして「セリフを追加」で書き始めます";
    }

    private void ScriptFromCuts_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedScene is not { Cuts.Count: > 0 } scene)
        {
            ViewModel.StatusMessage = "今のシーンにカットがありません";
            return;
        }
        var linked = scene.Cuts.Count(c => c.SourceLineIds.Count > 0);
        var note = linked > 0 ? $"\n\n{linked} カットはすでに別の台本の行とつながっています。作った台本の行につなぎ直します。" : "";
        var answer = MessageBox.Show(this,
            $"シーン「{scene.Name}」の {scene.Cuts.Count} カットの DIALOGUE から台本を作ります。\nACTION もト書きとして入れますか？{note}",
            "カットから台本を作る", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) return;
        ViewModel.CreateScriptFromCuts(includeAction: answer == MessageBoxResult.Yes);
    }

    // ----- 台本とカットのずれ -----

    private void SyncDialogue_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Cut cut) ViewModel.UpdateDialogueFromScript(cut);
        e.Handled = true;
    }

    private void SyncDialogueMenu_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedCut is not { } cut) return;
        if (!ViewModel.UpdateDialogueFromScript(cut))
            ViewModel.StatusMessage = $"カット {cut.Number} は台本の行とつながっていません";
    }

    // ----- 音声フォルダから割り当て -----

    private void AssignVoices_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Project.AllCuts().All(c => c.DialogueText.Trim().Length == 0))
        {
            ViewModel.StatusMessage = "DIALOGUE のあるカットがありません";
            return;
        }
        if (VoiceAssignWindow.PickFolder(this, App.Settings.LastVoiceFolder) is not { } folder) return;
        var window = new VoiceAssignWindow(ViewModel, folder) { Owner = this };
        window.ViewModel.IncludeSubfolders = App.Settings.VoiceIncludeSubfolders;
        var ok = window.ShowDialog() == true;
        App.Settings.LastVoiceFolder = window.ViewModel.Folder;
        App.Settings.VoiceIncludeSubfolders = window.ViewModel.IncludeSubfolders;
        if (!ok) return;
        var failed = ViewModel.ApplyVoiceAssignment(window.Plans);
        if (failed.Count > 0)
            MessageBox.Show(this, "読めなかった音声があります:\n" + string.Join("\n", failed.Take(10)), "音声フォルダから割り当て",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // ----- 台本のドロップ（台本がまだないときだけ） -----

    private static readonly string[] ScriptExtensions = [".csv", ".txt", ".json", Core.Exchange.StoryboardPackage.Extension];

    private string[] DroppedScriptFiles(DragEventArgs e)
    {
        if (ViewModel.ScriptItems.Count > 0) return [];
        try
        {
            return e.Data.GetData(DataFormats.FileDrop) is string[] files
                ? files.Where(f => ScriptExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())).ToArray()
                : [];
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return [];
        }
    }

    private void ScriptArea_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedScriptFiles(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void ScriptArea_Drop(object sender, DragEventArgs e)
    {
        var files = DroppedScriptFiles(e);
        if (files.Length == 0) return;
        e.Handled = true;
        ImportScriptFiles(files);
    }

    /// <summary>CSV / TXT は台本として、JSON は VoiScripter のプロジェクトとして読み込む。</summary>
    public void ImportScriptFiles(IReadOnlyList<string> files)
    {
        var scripts = files.Where(f => Path.GetExtension(f).ToLowerInvariant() is ".csv" or ".txt").ToList();
        if (scripts.Count > 0) Try(() => ViewModel.ImportScripts(scripts), "台本を読み込めませんでした");
        foreach (var json in files.Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
            Try(() => ViewModel.ImportVoiScripterProject(json), "読み込めませんでした");
        foreach (var package in files.Where(f => f.EndsWith(Core.Exchange.StoryboardPackage.Extension, StringComparison.OrdinalIgnoreCase)))
            ImportPackage(package);
    }

    // ----- 書き出し -----

    private void ExportScript_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedScript is not { } script || script.Lines.Count == 0)
        {
            ViewModel.StatusMessage = "書き出す台本がありません";
            return;
        }
        if (SaveScript(script.Lines.ToList(), script.Name, null) is { } saved)
            ViewModel.StatusMessage = $"台本を書き出しました（{script.Lines.Count} 行）: {saved}";
    }

    /// <summary>「話者,セリフ」形式で保存する（VoiScripter の CSV 読み込みでそのまま読める）。</summary>
    private string? SaveScript(IReadOnlyList<ScriptLine> lines, string name, string? initialDir)
    {
        var dlg = new SaveFileDialog
        {
            Title = "台本を書き出す（話者,セリフ）",
            Filter = "CSV（*.csv）|*.csv|テキスト（*.txt）|*.txt",
            FileName = SafeFileName($"{ViewModel.Project.Name}_{name}") + ".csv",
        };
        if (initialDir is not null) dlg.InitialDirectory = initialDir;
        else if (ViewModel.ProjectFile is { } file) dlg.InitialDirectory = Path.GetDirectoryName(file);
        if (dlg.ShowDialog(this) != true) return null;
        try
        {
            ScriptExporter.Write(dlg.FileName, lines);
            return dlg.FileName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "書き出せませんでした", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }
}
