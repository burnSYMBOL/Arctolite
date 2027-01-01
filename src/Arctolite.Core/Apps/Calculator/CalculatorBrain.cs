namespace Arctolite.Core.Apps.Calculator;

/// <summary>
/// The calculator itself, button by button, the way the iPhone Calculator behaves: operators keep their precedence
/// (2 + 3 × 4 = 14), functions such as sin and x² apply to the number on the display at once, pressing = again repeats
/// the last operation (2 + 3 = = gives 5, then 8), % means "percent of" after + and − (50 + 10% = 55), C clears the
/// number being typed and AC clears everything. It knows nothing about the screen: the window reads
/// <see cref="Display"/> and friends after each press.
/// </summary>
public sealed class CalculatorBrain
{
    readonly record struct Pending(CalcOp Op, bool Paren);

    readonly Stack<CalcValue> _values = new();
    readonly Stack<Pending> _ops = new();
    readonly List<string> _parts = new();
    string? _entry;
    CalcValue _current = CalcValue.Zero;
    string? _currentText;
    bool _operandInParts;
    bool _justEvaluated;
    CalcOp? _lastOp;
    CalcValue _lastOperand;
    string _lastExpression = "";
    string? _error;
    int _parenDepth;

    /// <summary>A finished calculation: what was typed ("2 + 3 × 4") and the answer.</summary>
    public event Action<string, CalcValue>? Computed;

    /// <summary>Angles in radians (true) or degrees (false).</summary>
    public bool Radians { get; set; }
    /// <summary>How many digits can be typed into one number.</summary>
    public int EntryLimit { get; set; } = 16;
    /// <summary>How many significant digits answers show.</summary>
    public int MaxDigits { get; set; } = 16;
    /// <summary>The memory (mc, m+, m−, mr), or null when it's empty.</summary>
    public CalcValue? Memory { get; set; }
    /// <summary>The operator just pressed (its button shows as selected until the next number).</summary>
    public CalcOp? HighlightedOp { get; private set; }
    /// <summary>True: the clear button reads "AC" (clear all). False: "C" (clear this number).</summary>
    public bool ShowsAllClear { get; private set; } = true;
    public bool IsError => _error is not null;
    public bool IsTyping => _entry is not null;
    /// <summary>How many brackets are open.</summary>
    public int OpenParens => _parenDepth;

    /// <summary>The value on the display (0 after an error).</summary>
    public CalcValue Value => _error is not null ? CalcValue.Zero : _entry is not null ? ParseEntry(_entry) : _current;

    /// <summary>The big number: what's being typed, the latest answer or an error message.</summary>
    public string Display => _error ?? (_entry is not null ? CalcFormat.FormatEntry(_entry) : CalcFormat.Format(_current, MaxDigits));

    /// <summary>The smaller line above the number: the expression so far, or the last one with "=".</summary>
    public string Expression
    {
        get
        {
            if (_justEvaluated) return _lastExpression.Length > 0 ? _lastExpression + " =" : "";
            var parts = new List<string>(_parts);
            if (HighlightedOp is null && (_entry is not null || _currentText is not null)) parts.Add(OperandText() ?? "");
            return string.Join(" ", parts);
        }
    }

    static CalcValue ParseEntry(string entry)
    {
        var e = entry.TrimEnd('.');
        if (e is "" or "-") return CalcValue.Zero;
        return CalcValue.TryParseInvariant(e) ?? CalcValue.Zero;
    }

    // ───────── typing ─────────

    /// <summary>Starts a new number unless one is being typed: drops the answer or bracket group it replaces.</summary>
    void BeginOperand()
    {
        if (_error is not null) ResetAll();
        if (_justEvaluated) { ClearExpression(); _justEvaluated = false; }
        if (_operandInParts) { RemoveOperandFromParts(); _operandInParts = false; }
        _currentText = null;
        HighlightedOp = null;
        ShowsAllClear = false;
    }

    public void Digit(int d)
    {
        if (d is < 0 or > 9) return;
        if (_entry is null) { BeginOperand(); _entry = d.ToString(); return; }
        if (_entry is "0") { _entry = d.ToString(); return; }
        if (_entry is "-0") { _entry = "-" + d; return; }
        if (_entry.Count(char.IsAsciiDigit) >= EntryLimit) return;
        _entry += d;
    }

    /// <summary>Several digits at once ("00").</summary>
    public void Digits(string digits) { foreach (var c in digits) if (char.IsAsciiDigit(c)) Digit(c - '0'); }

    public void Point()
    {
        if (_entry is null) { BeginOperand(); _entry = "0."; return; }
        if (!_entry.Contains('.')) _entry += ".";
    }

    /// <summary>Deletes the last typed digit (Backspace, or a swipe on the display). False when there's nothing to delete.</summary>
    public bool Back()
    {
        if (_entry is null || _error is not null) return false;
        _entry = _entry[..^1];
        if (_entry is "" or "-") _entry = "0";
        return true;
    }

    public void ToggleSign()
    {
        if (_error is not null) return;
        if (_entry is not null) { _entry = _entry.StartsWith('-') ? _entry[1..] : "-" + _entry; return; }
        if (HighlightedOp is not null)
        {
            // iPhone: ± right after an operator starts typing "−0".
            BeginOperand();
            _entry = "-0";
            return;
        }
        var text = FoldOperandText();
        _current = _current.Negate();
        _currentText = text is null ? null : "−(" + text + ")";
        if (_justEvaluated) { _justEvaluated = false; _currentText = null; }
    }

    // ───────── operators ─────────

    public void Binary(CalcOp op)
    {
        if (_error is not null) return;
        if (HighlightedOp is not null && _ops.Count > 0 && !_ops.Peek().Paren)
        {
            // Changing your mind: 2 + × replaces + with ×.
            _ops.Pop();
            _parts[^1] = CalcMath.Symbol(op);
            _ops.Push(new Pending(op, false));
            HighlightedOp = op;
            return;
        }
        if (_justEvaluated) { ClearExpression(); _justEvaluated = false; }
        CommitOperand();
        if (!Reduce(CalcMath.Precedence(op), CalcMath.RightAssociative(op))) return;
        _ops.Push(new Pending(op, false));
        _parts.Add(CalcMath.Symbol(op));
        _current = _values.Peek();
        HighlightedOp = op;
    }

    public void OpenParen()
    {
        if (_error is not null) ResetAll();
        if (_justEvaluated) { ClearExpression(); _justEvaluated = false; }
        // "2 (" means 2 × (.
        if (_entry is not null || _currentText is not null || _operandInParts) Binary(CalcOp.Multiply);
        if (_error is not null) return;
        _ops.Push(new Pending(default, true));
        _parts.Add("(");
        _parenDepth++;
        _entry = null;
        _current = CalcValue.Zero;
        _currentText = null;
        HighlightedOp = null;
    }

    public void CloseParen()
    {
        if (_error is not null || _parenDepth == 0) return;
        CommitOperand();
        if (!ReduceToParen()) return;
        _ops.Pop();
        _parenDepth--;
        _current = _values.Pop();
        _parts.Add(")");
        _operandInParts = true;
        _currentText = null;
        HighlightedOp = null;
    }

    public void Equals()
    {
        if (_error is not null) return;
        if (_justEvaluated)
        {
            if (_lastOp is not { } op) return;
            // Repeat the last operation: 2 + 3 = = → 8.
            var a = _current;
            var text = $"{CalcFormat.Format(a, MaxDigits)} {CalcMath.Symbol(op)} {CalcFormat.Format(_lastOperand, MaxDigits)}";
            try { _current = CalcMath.Apply(op, a, _lastOperand); }
            catch (CalcException ex) { Fail(ex.Message); return; }
            _lastExpression = text;
            Computed?.Invoke(text, _current);
            return;
        }
        bool hadWork = _ops.Count > 0 || _currentText is not null || _operandInParts;
        CommitOperand();
        while (_parenDepth > 0)
        {
            if (!ReduceToParen()) return;
            _ops.Pop();
            _parenDepth--;
            _parts.Add(")");
        }
        CalcOp? last = null;
        CalcValue lastOperand = default;
        if (_ops.Count > 0 && !_ops.Peek().Paren) { last = _ops.Peek().Op; lastOperand = _values.Peek(); }
        if (!Reduce(0, false)) return;
        var result = _values.Pop();
        var expression = string.Join(" ", _parts);
        ClearExpression();
        _current = result;
        _currentText = null;
        _operandInParts = false;
        _justEvaluated = true;
        ShowsAllClear = true;
        HighlightedOp = null;
        if (last is not null) { _lastOp = last; _lastOperand = lastOperand; }
        _lastExpression = hadWork ? expression : "";
        if (hadWork) Computed?.Invoke(expression, result);
    }

    /// <summary>
    /// %: after + or − it's a percentage of the number before (200 + 10% → 220); otherwise it divides by 100.
    /// </summary>
    public void Percent()
    {
        if (_error is not null) return;
        var v = Value;
        var text = FoldOperandText();
        try
        {
            if (_ops.Count > 0 && !_ops.Peek().Paren && _ops.Peek().Op is CalcOp.Add or CalcOp.Subtract && HighlightedOp is null && _values.Count > 0)
                _current = _values.Peek() * v / 100;
            else _current = v / 100;
        }
        catch (CalcException ex) { Fail(ex.Message); return; }
        _entry = null;
        HighlightedOp = null;
        _currentText = (text ?? CalcFormat.Format(v, MaxDigits)) + "%";
        if (_justEvaluated) { _justEvaluated = false; _currentText = null; }
    }

    /// <summary>A one-number function (sin, x², √, x! …) applied to the display straight away.</summary>
    public void Apply(CalcFunc f)
    {
        if (_error is not null) return;
        var v = Value;
        var text = FoldOperandText() ?? CalcFormat.Format(v, MaxDigits);
        try { _current = CalcMath.Apply(f, v, Radians); }
        catch (CalcException ex) { Fail(ex.Message); return; }
        _entry = null;
        HighlightedOp = null;
        ShowsAllClear = false;
        _currentText = FunctionText(f, text);
        if (_justEvaluated)
        {
            // An answer's function is a new calculation of its own: record it.
            _justEvaluated = false;
            Computed?.Invoke(_currentText, _current);
            _lastExpression = _currentText;
            _currentText = null;
            _justEvaluated = true;
            _lastOp = null;
        }
    }

    static string FunctionText(CalcFunc f, string x) => f switch
    {
        CalcFunc.Square => $"({x})²",
        CalcFunc.Cube => $"({x})³",
        CalcFunc.Exp => $"e^({x})",
        CalcFunc.Pow10 => $"10^({x})",
        CalcFunc.Pow2 => $"2^({x})",
        CalcFunc.Sqrt => $"√({x})",
        CalcFunc.Cbrt => $"∛({x})",
        CalcFunc.Reciprocal => $"1/({x})",
        CalcFunc.Factorial => $"({x})!",
        CalcFunc.Log10 => $"log({x})",
        _ => $"{f.ToString().ToLowerInvariant()}({x})",
    };

    /// <summary>Puts a number on the display as if it had been typed (π, e, Rand, memory, history, paste).</summary>
    public void Enter(CalcValue v, string? text = null)
    {
        BeginOperand();
        _entry = null;
        _current = v;
        _currentText = text;
    }

    /// <summary>A whole sum worked out elsewhere (written by hand, said, pasted), as if = had just been pressed after it.</summary>
    public void Finish(string expression, CalcValue v)
    {
        ResetAll();
        _current = v;
        _justEvaluated = true;
        _lastExpression = expression;
        ShowsAllClear = false;
        Computed?.Invoke(expression, v);
    }

    // ───────── clearing ─────────

    /// <summary>C clears the number being typed (the calculation goes on); AC clears everything.</summary>
    public void Clear()
    {
        if (!ShowsAllClear && _error is null)
        {
            _entry = null;
            _current = CalcValue.Zero;
            _currentText = null;
            if (_operandInParts) { RemoveOperandFromParts(); _operandInParts = false; }
            ShowsAllClear = true;
            // The operator waiting for this number lights up again.
            if (_ops.Count > 0 && !_ops.Peek().Paren && _parts.Count > 0 && _parts[^1] == CalcMath.Symbol(_ops.Peek().Op))
                HighlightedOp = _ops.Peek().Op;
            return;
        }
        ResetAll();
    }

    public void ResetAll()
    {
        ClearExpression();
        _entry = null;
        _current = CalcValue.Zero;
        _currentText = null;
        _operandInParts = false;
        _justEvaluated = false;
        _lastOp = null;
        _lastExpression = "";
        _error = null;
        HighlightedOp = null;
        ShowsAllClear = true;
    }

    void ClearExpression()
    {
        _values.Clear();
        _ops.Clear();
        _parts.Clear();
        _parenDepth = 0;
    }

    // ───────── memory ─────────

    public void MemoryClear() => Memory = null;
    public void MemoryAdd() { if (_error is null) { Memory = (Memory ?? CalcValue.Zero) + Value; Settle(); } }
    public void MemorySubtract() { if (_error is null) { Memory = (Memory ?? CalcValue.Zero) - Value; Settle(); } }
    public void MemoryRecall() { if (Memory is { } m) Enter(m); }

    /// <summary>Finishes the number being typed (so the next digit starts a new one).</summary>
    void Settle()
    {
        if (_entry is null) return;
        _current = ParseEntry(_entry);
        _currentText = CalcFormat.FormatEntry(_entry).TrimEnd('.');
        _entry = null;
    }

    // ───────── internals ─────────

    string? OperandText()
    {
        if (_entry is not null) return CalcFormat.FormatEntry(_entry).TrimEnd('.');
        if (_currentText is not null) return _currentText;
        if (_operandInParts) return null;
        return CalcFormat.Format(_current, MaxDigits);
    }

    /// <summary>The operand's text; a bracket group already in the expression is taken out of it (to be wrapped).</summary>
    string? FoldOperandText()
    {
        if (!_operandInParts) return OperandText();
        var text = string.Join(" ", RemoveOperandFromParts());
        _operandInParts = false;
        return text;
    }

    /// <summary>Removes the last bracket group "( … )" from the expression text and returns it.</summary>
    List<string> RemoveOperandFromParts()
    {
        int depth = 0;
        for (int i = _parts.Count - 1; i >= 0; i--)
        {
            if (_parts[i] == ")") depth++;
            else if (_parts[i] == "(") depth--;
            if (depth == 0)
            {
                var group = _parts.GetRange(i, _parts.Count - i);
                _parts.RemoveRange(i, _parts.Count - i);
                return group;
            }
        }
        var all = new List<string>(_parts);
        _parts.Clear();
        return all;
    }

    void CommitOperand()
    {
        var v = Value;
        var text = OperandText();
        _values.Push(v);
        if (text is not null) _parts.Add(text);
        _entry = null;
        _currentText = null;
        _operandInParts = false;
        HighlightedOp = null;
    }

    /// <summary>Works out waiting operations that bind at least as tightly as the next operator.</summary>
    bool Reduce(int precedence, bool rightAssociative)
    {
        try
        {
            while (_ops.Count > 0 && !_ops.Peek().Paren)
            {
                var top = _ops.Peek().Op;
                int p = CalcMath.Precedence(top);
                if (p < precedence || (p == precedence && rightAssociative)) break;
                _ops.Pop();
                var b = _values.Pop();
                var a = _values.Pop();
                _values.Push(CalcMath.Apply(top, a, b));
            }
            return true;
        }
        catch (CalcException ex) { Fail(ex.Message); return false; }
    }

    bool ReduceToParen() => Reduce(0, false) && _ops.Count > 0 && _ops.Peek().Paren;

    void Fail(string message)
    {
        ResetAll();
        _error = message;
    }
}
