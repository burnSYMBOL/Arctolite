using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Arctolite.Core.Apps.Calculator;

public enum BitOp { Or, Xor, Nor, And, ShiftLeft, ShiftRight, Add, Subtract, Multiply, Divide, Mod }

/// <summary>
/// The programmer's calculator: whole numbers of 8 to 64 bits, with or without a sign, typed in any of four bases. Operators
/// bind as in C (× before +, + before shifts, shifts before AND, then XOR, then OR); what doesn't fit wraps around, as in a processor.
/// </summary>
public sealed class ProgrammerBrain
{
    readonly Stack<ulong> _values = new(); readonly Stack<BitOp?> _ops = new(); // null: an open bracket
    readonly List<string> _parts = []; string? _entry; ulong _now; bool _done; BitOp? _lastOp; ulong _last;
    public int Bits { get; private set; } = 64; public bool Signed { get; private set; } = true; public int Radix { get; private set; } = 10;
    public string? Error { get; private set; } public BitOp? Waiting { get; private set; } public int OpenBrackets { get; private set; }
    /// <summary>A finished calculation: the sum as written and its answer in the current base.</summary>
    public event Action<string, string>? Computed;

    ulong Mask => Bits == 64 ? ulong.MaxValue : (1UL << Bits) - 1;
    public ulong Raw => _now & Mask;
    long AsSigned(ulong v) => Bits switch { 8 => (sbyte)v, 16 => (short)v, 32 => (int)v, _ => (long)v };

    public void SetBits(int bits) { Bits = bits is 8 or 16 or 32 or 64 ? bits : 64; _now &= Mask; if (_entry is not null) _entry = null; }
    public void SetSigned(bool on) { Signed = on; _entry = null; }
    public void SetRadix(int radix) { Radix = radix is 2 or 8 or 10 or 16 ? radix : 10; _entry = null; }

    /// <summary>A value written in a base, grouped so it can be read (FF FF, 1010 0101, 1,234).</summary>
    public string In(int radix, ulong value, bool grouped = true)
    {
        value &= Mask; if (radix == 10) { var d = Signed ? AsSigned(value).ToString(CultureInfo.InvariantCulture) : value.ToString(CultureInfo.InvariantCulture); return grouped ? Group(d, 3, ',') : d; }
        var s = new StringBuilder(); var v = value; do { s.Insert(0, "0123456789ABCDEF"[(int)(v % (ulong)radix)]); v /= (ulong)radix; } while (v != 0); return grouped ? Group(s.ToString(), radix == 8 ? 3 : 4, ' ') : s.ToString();
    }
    static string Group(string s, int n, char with) { bool minus = s.StartsWith('-'); if (minus) s = s[1..]; var b = new StringBuilder(); for (int i = 0; i < s.Length; i++) { if (i > 0 && (s.Length - i) % n == 0) b.Append(with); b.Append(s[i]); } return (minus ? "-" : "") + b; }
    public string Display => Error ?? In(Radix, _now);
    public string Expression => string.Join(" ", _parts);
    /// <summary>The character with this code, or "".</summary>
    public string Character => Raw is >= 32 and < 0x110000 and not (>= 0xD800 and < 0xE000) and not (>= 127 and < 160) ? char.ConvertFromUtf32((int)Raw) : "";

    void Start() { if (Error is not null) Clear(); if (_done) { _parts.Clear(); _done = false; } Waiting = null; }
    public bool Takes(int digit) => digit >= 0 && digit < Radix;
    public void Digit(int d)
    {
        if (!Takes(d)) return; Start(); var e = (_entry is null or "0" ? "" : _entry) + "0123456789ABCDEF"[d];
        System.Numerics.BigInteger v = 0; foreach (var c in e.TrimStart('-')) v = v * Radix + "0123456789ABCDEF".IndexOf(c); // (what doesn't fit isn't typed)
        if (v > (Radix == 10 && Signed ? Mask >> 1 : Mask)) return; _entry = e; _now = (ulong)v;
    }
    public bool Back() { if (_entry is null || Error is not null) return false; _entry = _entry.Length > 1 ? _entry[..^1] : "0"; ulong v = 0; foreach (var c in _entry) v = v * (ulong)Radix + (ulong)"0123456789ABCDEF".IndexOf(c); _now = v; return true; }
    public void Enter(ulong v) { Start(); _entry = null; _now = v & Mask; }
    public void ToggleBit(int bit) { if (bit < 0 || bit >= Bits) return; Start(); _entry = null; _now = Raw ^ 1UL << bit; }
    public bool Bit(int bit) => (Raw >> bit & 1) != 0;

    void Change(Func<ulong, ulong> f, string name) { if (Error is not null) return; if (_done) { _parts.Clear(); _done = false; } _entry = null; Waiting = null; _now = f(Raw) & Mask; }
    public void Not() => Change(v => ~v, "NOT");
    public void Negate() => Change(v => 0 - v, "−");
    public void Step(bool left) => Change(v => left ? v << 1 : Signed ? (ulong)(AsSigned(v) >> 1) : v >> 1, "");
    public void Rotate(bool left) => Change(v => left ? v << 1 | v >> Bits - 1 : v >> 1 | v << Bits - 1, "");
    /// <summary>The bytes the other way round.</summary>
    public void FlipBytes() => Change(v => BinaryPrimitives.ReverseEndianness(v) >> 64 - Bits, "");
    public void FlipBits() => Change(v => { ulong r = 0; for (int i = 0; i < Bits; i++) if ((v >> i & 1) != 0) r |= 1UL << Bits - 1 - i; return r; }, "");

    public static string Sign(BitOp o) => o switch { BitOp.Or => "OR", BitOp.Xor => "XOR", BitOp.Nor => "NOR", BitOp.And => "AND", BitOp.ShiftLeft => "<<", BitOp.ShiftRight => ">>", BitOp.Add => "+", BitOp.Subtract => "−", BitOp.Multiply => "×", BitOp.Divide => "÷", _ => "mod" };
    static int Rank(BitOp o) => o switch { BitOp.Or or BitOp.Nor => 1, BitOp.Xor => 2, BitOp.And => 3, BitOp.ShiftLeft or BitOp.ShiftRight => 4, BitOp.Add or BitOp.Subtract => 5, _ => 6 };
    ulong Do(BitOp o, ulong a, ulong b)
    {
        int by = (int)Math.Min(b & Mask, 64);
        return Mask & o switch
        {
            BitOp.Or => a | b, BitOp.Xor => a ^ b, BitOp.Nor => ~(a | b), BitOp.And => a & b, BitOp.ShiftLeft => by >= Bits ? 0 : a << by, BitOp.ShiftRight => Signed ? (ulong)(AsSigned(a) >> Math.Min(by, 63)) : by >= Bits ? 0 : a >> by,
            BitOp.Add => a + b, BitOp.Subtract => a - b, BitOp.Multiply => a * b,
            BitOp.Divide => b == 0 ? throw new CalcException("Can't divide by zero") : !Signed ? a / b : AsSigned(b) == -1 ? 0 - a : (ulong)(AsSigned(a) / AsSigned(b)),
            _ => b == 0 ? throw new CalcException("Can't divide by zero") : !Signed ? a % b : AsSigned(b) == -1 ? 0 : (ulong)(AsSigned(a) % AsSigned(b)),
        };
    }
    void Reduce(int rank) { while (_ops.Count > 0 && _ops.Peek() is { } o && Rank(o) >= rank) { _ops.Pop(); ulong b = _values.Pop(), a = _values.Pop(); _values.Push(Do(o, a, b)); } }
    void Try(Action a) { try { a(); } catch (CalcException e) { Clear(); Error = e.Message; } }

    public void Operator(BitOp o)
    {
        if (Error is not null) return; if (_done) { _parts.Clear(); _done = false; }
        if (Waiting is not null && _ops.Count > 0 && _ops.Peek() is not null) { _ops.Pop(); _parts[^1] = Sign(o); _ops.Push(o); Waiting = o; return; } // changed one's mind
        Try(() => { if (_parts.Count == 0 || _parts[^1] != ")") { _values.Push(Raw); _parts.Add(In(Radix, Raw)); } Reduce(Rank(o)); _ops.Push(o); _parts.Add(Sign(o)); _now = _values.Peek(); _entry = null; Waiting = o; });
    }
    public void Open() { if (Error is not null) Clear(); if (_done) { _parts.Clear(); _done = false; } if (_parts.Count > 0 && _parts[^1] == ")") return; _ops.Push(null); _parts.Add("("); OpenBrackets++; _entry = null; _now = 0; Waiting = null; }
    public void Close() { if (Error is not null || OpenBrackets == 0) return; Try(() => { if (_parts[^1] != ")") { _values.Push(Raw); _parts.Add(In(Radix, Raw)); } Reduce(0); _ops.Pop(); OpenBrackets--; _parts.Add(")"); _now = _values.Peek(); _entry = null; Waiting = null; }); }
    public void Equal()
    {
        if (Error is not null) return;
        Try(() =>
        {
            if (_done) { if (_lastOp is not { } l) return; var before = Raw; _now = Do(l, before, _last); _parts.Clear(); _parts.AddRange([In(Radix, before), Sign(l), In(Radix, _last)]); Computed?.Invoke(Expression, In(Radix, _now)); return; }
            if (_ops.Count == 0) return; if (_ops.Peek() is { } o) { _lastOp = o; _last = Raw; }
            if (_parts[^1] != ")") { _values.Push(Raw); _parts.Add(In(Radix, Raw)); } while (OpenBrackets > 0) { Reduce(0); _ops.Pop(); OpenBrackets--; _parts.Add(")"); }
            Reduce(0); _now = _values.Pop(); _values.Clear(); _ops.Clear(); _entry = null; Waiting = null; _done = true; Computed?.Invoke(Expression, In(Radix, _now));
        });
    }
    public void Clear() { _values.Clear(); _ops.Clear(); _parts.Clear(); _entry = null; _now = 0; _done = false; Error = null; Waiting = null; OpenBrackets = 0; }

    /// <summary>Reads a pasted number: "0xFF", "0b1010", "ff" in hex mode, "-5". False when it isn't one that fits.</summary>
    public bool Paste(string text)
    {
        var s = text.Trim().Replace(" ", "").Replace("_", "").Replace(",", "").ToUpperInvariant(); bool minus = s.StartsWith('-') || s.StartsWith('−'); if (minus) s = s[1..]; int radix = Radix;
        foreach (var (p, r) in new[] { ("0X", 16), ("0B", 2), ("0O", 8), ("#", 16) }) if (s.StartsWith(p) && !(p == "0B" && Radix == 16)) { s = s[p.Length..]; radix = r; break; }
        if (s.Length is 0 or > 70) return false; System.Numerics.BigInteger v = 0; foreach (var c in s) { int d = "0123456789ABCDEF".IndexOf(c); if (d < 0 || d >= radix) return false; v = v * radix + d; }
        if (v > Mask) return false; Enter(minus ? 0 - (ulong)v : (ulong)v); return true;
    }
}
