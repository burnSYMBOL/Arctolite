namespace Arctolite.Core.Apps.Calculator;

/// <summary>Reverse Polish notation: numbers go on a stack, operations take them off its top. 3 Enter 4 + is 7. Every step can be undone.</summary>
public sealed class RpnStack
{
    readonly List<CalcValue> _s = []; readonly Stack<CalcValue[]> _undo = new(); string? _entry;
    /// <summary>The numbers, the top (x) last.</summary>
    public IReadOnlyList<CalcValue> Items => _s;
    public string? Entry => _entry; public bool Radians { get; set; } public string? Error { get; private set; } public bool CanUndo => _undo.Count > 0;
    public event Action<string, CalcValue>? Computed;

    public void Load(IEnumerable<CalcValue> items) { _s.Clear(); _s.AddRange(items); _entry = null; _undo.Clear(); Error = null; }
    void Keep() { _undo.Push([.. _s]); if (_undo.Count > 200) { var l = _undo.Take(100).Reverse().ToArray(); _undo.Clear(); foreach (var x in l) _undo.Push(x); } }
    public void Undo() { Error = null; if (_entry is not null) { _entry = null; return; } if (_undo.TryPop(out var was)) { _s.Clear(); _s.AddRange(was); } }
    public void Digit(int d) { Error = null; if ((_entry?.Count(char.IsAsciiDigit) ?? 0) < 16) _entry = _entry is null or "0" ? d.ToString() : _entry == "-0" ? "-" + d : _entry + d; }
    public void Point() { Error = null; _entry ??= "0"; if (!_entry.Contains('.')) _entry += "."; }
    public void Back() { Error = null; if (_entry is null) { Drop(); return; } _entry = _entry[..^1]; if (_entry is "" or "-") _entry = null; }
    void Settle() { if (_entry is null) return; _s.Add(CalcValue.TryParseInvariant(_entry.TrimEnd('.')) ?? 0); _entry = null; }
    /// <summary>Puts what's typed on the stack; with nothing typed it doubles the top.</summary>
    public void Enter() { Error = null; Keep(); if (_entry is not null) Settle(); else if (_s.Count > 0) _s.Add(_s[^1]); else _undo.Pop(); }
    public void Push(CalcValue v) { Error = null; Keep(); Settle(); _s.Add(v); }
    public void Drop() { Error = null; if (_entry is not null) { _entry = null; return; } if (_s.Count == 0) return; Keep(); _s.RemoveAt(_s.Count - 1); }
    public void Swap() { Error = null; Keep(); Settle(); if (_s.Count < 2) { _undo.Pop(); return; } (_s[^1], _s[^2]) = (_s[^2], _s[^1]); }
    /// <summary>The top goes to the bottom (down), or the bottom comes to the top.</summary>
    public void Roll(bool down) { Error = null; Keep(); Settle(); if (_s.Count < 2) return; if (down) { var x = _s[^1]; _s.RemoveAt(_s.Count - 1); _s.Insert(0, x); } else { var x = _s[0]; _s.RemoveAt(0); _s.Add(x); } }
    public void Clear() { Error = null; if (_s.Count == 0 && _entry is null) return; Keep(); _entry = null; _s.Clear(); }
    public void Sign() { Error = null; if (_entry is not null) { _entry = _entry.StartsWith('-') ? _entry[1..] : "-" + _entry; return; } if (_s.Count == 0) return; Keep(); _s[^1] = _s[^1].Negate(); }
    public void Remove(int at) { if (at < 0 || at >= _s.Count) return; Keep(); _s.RemoveAt(at); }

    static string T(CalcValue v) => CalcFormat.Format(v, 12);
    public void Binary(CalcOp op)
    {
        Error = null; int have = _s.Count + (_entry is null ? 0 : 1); if (have < 2) { Error = "Two numbers are needed for that"; return; }
        Keep(); Settle(); CalcValue b = _s[^1], a = _s[^2]; try { var r = CalcMath.Apply(op, a, b); _s.RemoveRange(_s.Count - 2, 2); _s.Add(r); Computed?.Invoke($"{T(a)} {CalcMath.Symbol(op)} {T(b)}", r); } catch (CalcException e) { Error = Say(e); }
    }
    /// <summary>x percent of y; y stays, so + adds it (200 Enter 10 % + is 220).</summary>
    public void Percent() { Error = null; int have = _s.Count + (_entry is null ? 0 : 1); if (have == 0) { Error = "A number is needed for that"; return; } Keep(); Settle(); _s[^1] = _s.Count > 1 ? _s[^2] * _s[^1] / 100 : _s[^1] / 100; }
    public void Apply(CalcFunc f)
    {
        Error = null; if (_s.Count == 0 && _entry is null) { Error = "A number is needed for that"; return; } Keep(); Settle(); var a = _s[^1]; try { _s[^1] = CalcMath.Apply(f, a, Radians); Computed?.Invoke(f is CalcFunc.Square or CalcFunc.Cube ? $"({T(a)})" + (f == CalcFunc.Square ? "²" : "³") : $"{Name(f)}({T(a)})", _s[^1]); } catch (CalcException e) { Error = Say(e); }
    }
    static string Name(CalcFunc f) => f switch { CalcFunc.Sqrt => "√", CalcFunc.Cbrt => "∛", CalcFunc.Log10 => "log", CalcFunc.Reciprocal => "1/", CalcFunc.Pow10 => "10^", CalcFunc.Pow2 => "2^", CalcFunc.Exp => "e^", CalcFunc.Factorial => "fact", _ => f.ToString().ToLowerInvariant() };
    static string Say(CalcException e) => e.Message switch { "Error" => "That has no answer", "Overflow" => "That is too big", _ => e.Message };
}
