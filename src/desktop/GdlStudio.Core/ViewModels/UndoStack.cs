using GdlStudio.Core.Mvvm;

namespace GdlStudio.Core.ViewModels;

/// <summary>
/// Undo/Redo für Routing und Einstellungen (nie für Meter). Aufeinanderfolgende
/// Änderungen mit gleichem Schlüssel (z. B. ein Faderzug) werden zusammengefasst,
/// bis <see cref="Seal"/> aufgerufen wird (Maus losgelassen).
/// </summary>
public sealed class UndoStack : ObservableObject
{
    private sealed class Entry
    {
        public required string Description;
        public required Action Undo;
        public required Action Redo;
        public object? CoalesceKey;
        public bool Sealed;
    }

    private readonly List<Entry> _undo = [];
    private readonly List<Entry> _redo = [];
    private bool _applying;
    public int Capacity { get; init; } = 500;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoDescription => _undo.Count > 0 ? _undo[^1].Description : null;
    public string? RedoDescription => _redo.Count > 0 ? _redo[^1].Description : null;
    public bool IsApplying => _applying;

    public void Push(string description, Action undo, Action redo, object? coalesceKey = null)
    {
        if (_applying) return;
        _redo.Clear();
        if (coalesceKey is not null && _undo.Count > 0 && !_undo[^1].Sealed && Equals(_undo[^1].CoalesceKey, coalesceKey))
        {
            _undo[^1].Redo = redo;  // ursprüngliches Undo bleibt erhalten
        }
        else
        {
            _undo.Add(new Entry { Description = description, Undo = undo, Redo = redo, CoalesceKey = coalesceKey });
            if (_undo.Count > Capacity) _undo.RemoveAt(0);
        }
        Notify();
    }

    /// <summary>Verwirft den Verlauf (z. B. nach dem Laden eines anderen Profils).</summary>
    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        Notify();
    }

    public void Seal()
    {
        if (_undo.Count > 0) _undo[^1].Sealed = true;
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        var e = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Apply(e.Undo);
        e.Sealed = true;
        _redo.Add(e);
        Notify();
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        var e = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        Apply(e.Redo);
        _undo.Add(e);
        Notify();
    }

    private void Apply(Action a)
    {
        _applying = true;
        try { a(); }
        finally { _applying = false; }
    }

    private void Notify()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(UndoDescription));
        OnPropertyChanged(nameof(RedoDescription));
    }
}
