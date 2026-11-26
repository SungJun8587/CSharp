// EditHistory.cs : 실행 취소/다시 실행. 편집 하나(획 하나, 오브젝트 하나)를 되돌리는 동작과 다시 하는 동작 한 쌍으로 쌓는다.
using System;
using System.Collections.Generic;

namespace Game.MapEditor;

public sealed class EditHistory
{
    private sealed class Cmd { public Action Undo = () => { }; public Action Redo = () => { }; }

    private readonly List<Cmd> _cmds = new List<Cmd>();
    private int _pos;                                   // _cmds[0.._pos) 가 적용된 상태
    public const int Max = 500;

    public bool CanUndo { get { return _pos > 0; } }
    public bool CanRedo { get { return _pos < _cmds.Count; } }

    /// <summary>이미 적용한 편집을 기록한다. 되돌린 상태에서 새 편집을 하면 뒤쪽 기록은 버린다.</summary>
    public void Push(Action undo, Action redo)
    {
        if (_pos < _cmds.Count) _cmds.RemoveRange(_pos, _cmds.Count - _pos);
        _cmds.Add(new Cmd { Undo = undo, Redo = redo });
        if (_cmds.Count > Max) _cmds.RemoveAt(0);
        _pos = _cmds.Count;
    }

    public bool Undo() { if (!CanUndo) return false; _cmds[--_pos].Undo(); return true; }
    public bool Redo() { if (!CanRedo) return false; _cmds[_pos++].Redo(); return true; }
    public void Clear() { _cmds.Clear(); _pos = 0; }
}
