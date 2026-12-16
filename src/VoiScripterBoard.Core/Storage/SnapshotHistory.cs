namespace VoiScripterBoard.Core.Storage;

/// <summary>
/// メイン画面の「元に戻す／やり直し」。プロジェクト全体の状態（JSON）を丸ごと覚えておく。
/// 絵の PNG は描き直すたびに別のファイルに保存して上書きしないので、JSON だけで絵も元に戻せる。
/// </summary>
public sealed class SnapshotHistory
{
    private readonly int _maxEntries;
    private readonly LinkedList<string> _undo = new();
    private readonly Stack<string> _redo = new();

    public SnapshotHistory(int maxEntries = 200) => _maxEntries = Math.Max(1, maxEntries);

    /// <summary>今の状態。</summary>
    public string? Current { get; private set; }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>履歴を消して、今の状態から始める（開いた・新規作成したとき）。</summary>
    public void Reset(string state)
    {
        _undo.Clear();
        _redo.Clear();
        Current = state;
    }

    /// <summary>変更後の状態を記録する。前と同じなら何もしない。記録したら true。</summary>
    public bool Record(string state)
    {
        if (state == Current) return false;
        if (Current is not null)
        {
            _undo.AddLast(Current);
            while (_undo.Count > _maxEntries) _undo.RemoveFirst();
        }
        _redo.Clear();
        Current = state;
        return true;
    }

    /// <summary>ひとつ前の状態を返す（なければ null）。</summary>
    public string? Undo()
    {
        if (_undo.Last is not { } node || Current is null) return null;
        _undo.RemoveLast();
        _redo.Push(Current);
        Current = node.Value;
        return Current;
    }

    /// <summary>やり直す状態を返す（なければ null）。</summary>
    public string? Redo()
    {
        if (_redo.Count == 0 || Current is null) return null;
        _undo.AddLast(Current);
        Current = _redo.Pop();
        return Current;
    }

    /// <summary>
    /// 今の状態の表し方だけを置き換える（戻したあとに読み直した JSON が、記録したものと
    /// 書式の細部で違っても、余計な履歴ができないように）。
    /// </summary>
    public void ReplaceCurrent(string state) => Current = state;
}
