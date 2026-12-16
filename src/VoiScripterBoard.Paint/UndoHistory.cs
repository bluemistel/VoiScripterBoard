using System.Windows;

namespace VoiScripterBoard.Paint;

/// <summary>
/// 1回分の変更（レイヤーの矩形範囲の、変更前と変更後の RGBA16）。
/// 複数のレイヤーを一度に変えたとき（全レイヤーのクリア）は、残りを Also に入れて1回で戻す。
/// </summary>
public sealed record UndoEntry(PaintLayer Layer, Int32Rect Rect, ushort[] Before, ushort[] After)
{
    public IReadOnlyList<UndoEntry> Also { get; init; } = [];

    public IEnumerable<UndoEntry> Parts => Also.Prepend(this);

    public long Bytes => Parts.Sum(p => (p.Before.LongLength + p.After.LongLength) * sizeof(ushort));

    public bool Touches(PaintLayer layer) => Parts.Any(p => p.Layer == layer);
}

/// <summary>ストローク単位のアンドゥ／リドゥ。メモリを使いすぎないよう、古いものから捨てる。</summary>
public sealed class UndoHistory
{
    public const int MaxEntries = 100;
    public const long MaxBytes = 768L * 1024 * 1024;

    private readonly LinkedList<UndoEntry> _undo = new();
    private readonly Stack<UndoEntry> _redo = new();
    private long _bytes;

    public event EventHandler? Changed;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Push(UndoEntry entry)
    {
        _undo.AddLast(entry);
        _bytes += entry.Bytes;
        foreach (var r in _redo) _bytes -= r.Bytes;
        _redo.Clear();
        while (_undo.Count > 1 && (_undo.Count > MaxEntries || _bytes > MaxBytes))
        {
            _bytes -= _undo.First!.Value.Bytes;
            _undo.RemoveFirst();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public UndoEntry? TakeUndo()
    {
        if (_undo.Last is not { } node) return null;
        _undo.RemoveLast();
        _redo.Push(node.Value);
        Changed?.Invoke(this, EventArgs.Empty);
        return node.Value;
    }

    public UndoEntry? TakeRedo()
    {
        if (_redo.Count == 0) return null;
        var e = _redo.Pop();
        _undo.AddLast(e);
        Changed?.Invoke(this, EventArgs.Empty);
        return e;
    }

    /// <summary>削除したレイヤーの履歴を捨てる。</summary>
    public void RemoveLayer(PaintLayer layer)
    {
        var node = _undo.First;
        while (node is not null)
        {
            var next = node.Next;
            if (node.Value.Touches(layer))
            {
                _bytes -= node.Value.Bytes;
                _undo.Remove(node);
            }
            node = next;
        }
        var keep = _redo.Where(e => !e.Touches(layer)).Reverse().ToList();
        foreach (var r in _redo.Where(e => e.Touches(layer))) _bytes -= r.Bytes;
        _redo.Clear();
        foreach (var e in keep) _redo.Push(e);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _bytes = 0;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
